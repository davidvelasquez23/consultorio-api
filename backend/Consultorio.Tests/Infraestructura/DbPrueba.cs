using Consultorio.Api.Infrastructure;
using Dapper;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Consultorio.Tests.Infraestructura;

/// <summary>
/// Conexión de las pruebas: ConnectionStrings:Consultorio de conexion.local.json (raíz del repo
/// backend, ignorado por Git). Si no existe, las pruebas con base se omiten y las demás corren.
/// </summary>
public static class ConexionPrueba
{
    private static readonly Lazy<string?> _cadena = new(() =>
    {
        var archivo = ConexionLocal.Buscar();
        if (archivo is null) return null;
        var cadena = new ConfigurationBuilder().AddJsonFile(archivo).Build().GetConnectionString("Consultorio");
        return string.IsNullOrWhiteSpace(cadena) ? null : CadenaConexion.Normalizar(cadena);
    });

    public static string? Cadena => _cadena.Value;

    public static void RequerirBase() =>
        Assert.SkipWhen(Cadena is null, "Sin conexion.local.json: prueba con base omitida.");
}

/// <summary>
/// <see cref="IDb"/> de prueba: una sola conexión con una transacción que se revierte al final.
/// Nada de lo que hace la prueba (ni la API dentro de ella) queda en la base.
/// Cada sentencia corre dentro de un SAVEPOINT, para que un error esperado (por ejemplo, un
/// 51xxx de la base) no invalide la transacción y la prueba pueda seguir.
/// </summary>
public sealed class DbPrueba : IDb, IAsyncDisposable
{
    private readonly NpgsqlConnection _cn;
    private readonly NpgsqlTransaction _tx;
    private readonly SemaphoreSlim _turno = new(1, 1);
    private int _savepoint;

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

    /// <summary>Crea un usuario de prueba con la contraseña dada (BCrypt factor 4, rápido) y devuelve su id.</summary>
    public async Task<int> CrearUsuarioAsync(string nombreUsuario, string contrasena, int? rolId = null,
        bool debeCambiarContrasena = true)
    {
        rolId ??= await ScalarAsync<int>("SELECT rol_id FROM seg.rol WHERE nombre = 'Recepción'");
        return await ScalarAsync<int>(
            """
            INSERT INTO seg.usuario (nombre_usuario, nombre_completo, contrasena_hash, rol_id, debe_cambiar_contrasena)
            VALUES (@nombreUsuario, '[PRUEBA] ' || @nombreUsuario, @hash, @rolId, @debeCambiarContrasena)
            RETURNING usuario_id
            """,
            new { nombreUsuario, hash = BCrypt.Net.BCrypt.HashPassword(contrasena, 4), rolId, debeCambiarContrasena });
    }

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
