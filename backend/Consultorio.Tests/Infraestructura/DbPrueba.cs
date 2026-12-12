using Consultorio.Api.Infrastructure;
using Dapper;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Consultorio.Tests.Infraestructura;

/// <summary>
/// Conexión de las pruebas: ConnectionStrings:Pruebas de conexion.local.json (raíz del repo
/// backend, ignorado por Git). Si no está o no pasa el candado (<see cref="CandadoPruebas"/>), las pruebas
/// con base se omiten y las demás corren.
/// </summary>
public static class ConexionPrueba
{
    private static readonly Lazy<string?> _configurada = new(() =>
        ConexionLocal.Buscar() is { } archivo
            ? new ConfigurationBuilder().AddJsonFile(archivo).Build().GetConnectionString(CandadoPruebas.Cadena)
            : null);

    private static readonly Lazy<string?> _cadena = new(() =>
    {
        var cadena = _configurada.Value;
        if (CandadoPruebas.Motivo(cadena) is not null) return null;
        // Las pruebas corren en paralelo sobre la misma base y algunas esperan legítimamente a las transacciones de
        // otras (TRUNCATE de la bitácora, editar el impuesto Exento, desactivar las demás sucursales). Con el tope
        // por omisión (30 s) esas esperas rompían la conexión; los deadlocks reales los sigue detectando PostgreSQL.
        // Pool acotado para no tumbar la base (Fase 8A: con el pool por omisión, 100, y todas las pruebas en paralelo,
        // la base entró en recuperación). Con 4 pruebas en paralelo (ParalelismoPruebas) y hasta 4 conexiones por prueba
        // de concurrencia (dos lados, el monitor y la limpieza), el pico es 16: 20 deja margen sin que una prueba se
        // quede esperando un lugar en el pool mientras otra tiene el bloqueo que necesita. Timeout: espera de un lugar.
        return new NpgsqlConnectionStringBuilder(CadenaConexion.Normalizar(cadena!))
        {
            CommandTimeout = 120,
            MaxPoolSize = MaxPool,
            Timeout = 60,
            ConnectionIdleLifetime = 30,
            ApplicationName = "Consultorio.Tests",
        }.ConnectionString;
    });

    /// <summary>Tope del pool de la conexión de pruebas (también el de la API dentro de las pruebas).</summary>
    public const int MaxPool = 20;

    public static string? Cadena => _cadena.Value;

    public static void RequerirBase() =>
        Assert.SkipWhen(Cadena is null, $"Prueba con base omitida: {CandadoPruebas.Motivo(_configurada.Value)}.");
}

/// <summary>
/// <see cref="IDb"/> de prueba: una sola conexión con una transacción que se revierte al final.
/// Nada de lo que hace la prueba (ni la API dentro de ella) queda en la base.
/// Cada sentencia corre dentro de un SAVEPOINT, para que un error esperado (por ejemplo, un
/// 51xxx de la base) no invalide la transacción y la prueba pueda seguir.
/// Como <see cref="Db"/>, con sesión fija la sucursal de la sesión (GUC consultorio.sucursal_id) antes de cada
/// sentencia: <see cref="SucursalDeSesion"/> la da la API de prueba (de la petición en curso).
/// </summary>
public sealed class DbPrueba : IDb, IAsyncDisposable
{
    private readonly NpgsqlConnection _cn;
    private readonly NpgsqlTransaction _tx;
    private readonly SemaphoreSlim _turno = new(1, 1);
    private int _savepoint;

    /// <summary>Sucursal de la sesión de la petición en curso (la pone <see cref="ApiFactory"/>).</summary>
    public Func<int?>? SucursalDeSesion { get; set; }

    private DbPrueba(NpgsqlConnection cn, NpgsqlTransaction tx)
    {
        _cn = cn;
        _tx = tx;
    }

    public static async Task<DbPrueba> AbrirAsync()
    {
        ConexionPrueba.RequerirBase();
        var cn = new NpgsqlConnection(ConexionPrueba.Cadena);
        await cn.OpenAsync();
        var tx = await cn.BeginTransactionAsync();
        return new DbPrueba(cn, tx);
    }

    public Task<T?> QueryFirstOrDefaultAsync<T>(string sql, object? parametros = null) =>
        EnSavepointAsync(() => _cn.QueryFirstOrDefaultAsync<T>(sql, parametros, _tx));

    public Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? parametros = null) =>
        EnSavepointAsync(async () => (IReadOnlyList<T>)(await _cn.QueryAsync<T>(sql, parametros, _tx)).AsList());

    public Task<int> ExecuteAsync(string sql, object? parametros = null) =>
        EnSavepointAsync(() => _cn.ExecuteAsync(sql, parametros, _tx));

    public async Task<T> ScalarAsync<T>(string sql, object? parametros = null) =>
        (await QueryFirstOrDefaultAsync<T>(sql, parametros))!;

    private async Task<T> EnSavepointAsync<T>(Func<Task<T>> accion)
    {
        await _turno.WaitAsync();
        try
        {
            var nombre = $"sp{++_savepoint}";
            await _tx.SaveAsync(nombre);
            try
            {
                if (SucursalDeSesion?.Invoke() is int sucursal)
                    await _cn.ExecuteAsync(GucSucursal.Fijar,
                        new Dictionary<string, object> { [GucSucursal.Parametro] = sucursal.ToString() }, _tx);
                var resultado = await accion();
                await _tx.ReleaseAsync(nombre);
                return resultado;
            }
            catch
            {
                await _tx.RollbackAsync(nombre);
                throw;
            }
        }
        finally
        {
            _turno.Release();
        }
    }

    // ---------- Datos de prueba (dentro de la transacción) ----------

    public static string NombreUnico(string prefijo = "prueba") => $"{prefijo}_{Guid.NewGuid():N}"[..20];

    /// <summary>Crea un rol de prueba y devuelve su id.</summary>
    public Task<int> CrearRolAsync() =>
        ScalarAsync<int>("INSERT INTO seg.rol (nombre) VALUES (@nombre) RETURNING rol_id",
            new { nombre = "[PRUEBA] " + NombreUnico("rol") });

    /// <summary>
    /// Crea un usuario de prueba con la contraseña dada (BCrypt factor 4, rápido) y devuelve su id.
    /// Queda asignado a la sucursal Principal (o a las que se indiquen).
    /// </summary>
    public async Task<int> CrearUsuarioAsync(string nombreUsuario, string contrasena, int? rolId = null,
        bool debeCambiarContrasena = true, params int[] sucursales)
    {
        rolId ??= await ScalarAsync<int>("SELECT rol_id FROM seg.rol WHERE nombre = 'Recepción'");
        var id = await ScalarAsync<int>(
            """
            INSERT INTO seg.usuario (nombre_usuario, nombre_completo, contrasena_hash, rol_id, debe_cambiar_contrasena)
            VALUES (@nombreUsuario, '[PRUEBA] ' || @nombreUsuario, @hash, @rolId, @debeCambiarContrasena)
            RETURNING usuario_id
            """,
            new { nombreUsuario, hash = BCrypt.Net.BCrypt.HashPassword(contrasena, 4), rolId, debeCambiarContrasena });
        if (sucursales.Length == 0) sucursales = [await SucursalPrincipalAsync()];
        await ExecuteAsync("INSERT INTO seg.usuario_sucursal (usuario_id, sucursal_id) SELECT @id, unnest(@sucursales)",
            new { id, sucursales });
        return id;
    }

    // ---------- Sucursales (Fase 4C) ----------

    public Task<int> SucursalPrincipalAsync() =>
        ScalarAsync<int>("SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'");

    /// <summary>Sucursal de prueba activa; el establecimiento, uno libre que empieza con 8 si no se indica.</summary>
    public Task<int> CrearSucursalAsync(string? establecimiento = null) =>
        ScalarAsync<int>(
            """
            INSERT INTO cfg.sucursal (codigo, nombre, establecimiento)
            SELECT @codigo, '[PRUEBA] ' || @codigo,
                   coalesce(@establecimiento,
                            (SELECT e FROM (SELECT '8' || lpad(n::text, 2, '0') AS e FROM generate_series(0, 99) n) x
                             WHERE NOT EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.establecimiento = x.e)
                             ORDER BY random() LIMIT 1))
            RETURNING sucursal_id
            """,
            new { codigo = "T" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), establecimiento });

    /// <summary>La sucursal con ese establecimiento; si no hay, una de prueba con él.</summary>
    public async Task<int> SucursalConEstablecimientoAsync(string establecimiento) =>
        await QueryFirstOrDefaultAsync<int?>("SELECT sucursal_id FROM cfg.sucursal WHERE establecimiento = @establecimiento",
            new { establecimiento })
        ?? await CrearSucursalAsync(establecimiento);

    /// <summary>Fija la sucursal de la "sesión" para lo que siga en la transacción (como la API en cada consulta).</summary>
    public Task FijarSucursalAsync(int sucursalId) =>
        ExecuteAsync(GucSucursal.Fijar, new Dictionary<string, object> { [GucSucursal.Parametro] = sucursalId.ToString() });

    public Task<int> RolAdministradorAsync() =>
        ScalarAsync<int>("SELECT rol_id FROM seg.rol WHERE es_sistema ORDER BY rol_id LIMIT 1");

    /// <summary>Guarda la matriz completa del rol con seg.fn_permisos_guardar (pantalla, acción).</summary>
    public Task DarPermisosAsync(int rolId, params (string Pantalla, string Accion)[] permisos) =>
        ExecuteAsync("SELECT seg.fn_permisos_guardar(@rolId, @json::jsonb, NULL, NULL)", new
        {
            rolId,
            json = System.Text.Json.JsonSerializer.Serialize(permisos.Select(p => new { pantalla = p.Pantalla, accion = p.Accion }))
        });

    /// <summary>Deja como único administrador activo a <paramref name="usuarioId"/> (dentro de la transacción).</summary>
    public Task DejarUnicoAdministradorAsync(int usuarioId) =>
        ExecuteAsync(
            """
            UPDATE seg.usuario SET activo = false
            WHERE usuario_id <> @usuarioId AND rol_id IN (SELECT rol_id FROM seg.rol WHERE es_sistema)
            """, new { usuarioId });

    public async ValueTask DisposeAsync()
    {
        try
        {
            await _tx.RollbackAsync();
        }
        finally
        {
            await _tx.DisposeAsync();
            await _cn.DisposeAsync();
            _turno.Dispose();
        }
    }
}
