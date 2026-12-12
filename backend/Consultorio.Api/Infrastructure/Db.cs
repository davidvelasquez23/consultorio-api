using System.Runtime.CompilerServices;
using Dapper;
using Npgsql;

namespace Consultorio.Api.Infrastructure;

/// <summary>
/// Acceso a PostgreSQL con Dapper. Los repositorios solo usan esta interfaz y escriben
/// SQL parametrizado (normalmente la llamada a una función: <c>SELECT * FROM seg.fn_x(p_a => @A)</c>).
/// Las pruebas la reemplazan por una conexión con transacción que se revierte al final.
/// </summary>
public interface IDb
{
    Task<T?> QueryFirstOrDefaultAsync<T>(string sql, object? parametros = null);
    Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? parametros = null);
    Task<int> ExecuteAsync(string sql, object? parametros = null);
}

/// <summary>
/// Implementación de producción: una conexión del pool por llamada, con autocommit.
/// Con sesión, la sucursal va en la misma llamada: <see cref="GucSucursal.Fijar"/> y la sentencia se mandan
/// juntas (un solo viaje), y Npgsql las corre en una transacción implícita, así que el GUC local vale
/// para la sentencia y muere con ella.
/// </summary>
public sealed class Db(ConexionDb conexion, ISucursalSesion sesion) : IDb
{
    public async Task<T?> QueryFirstOrDefaultAsync<T>(string sql, object? parametros = null)
    {
        await using var cn = await conexion.DataSource.OpenConnectionAsync();
        if (sesion.SucursalId is not int sucursal) return await cn.QueryFirstOrDefaultAsync<T>(sql, parametros);
        await using var lector = await cn.QueryMultipleAsync(ConSucursal(sql), Parametros(parametros, sucursal));
        await lector.ReadAsync();
        return await lector.ReadFirstOrDefaultAsync<T>();
    }

    public async Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? parametros = null)
    {
        await using var cn = await conexion.DataSource.OpenConnectionAsync();
        if (sesion.SucursalId is not int sucursal) return (await cn.QueryAsync<T>(sql, parametros)).AsList();
        await using var lector = await cn.QueryMultipleAsync(ConSucursal(sql), Parametros(parametros, sucursal));
        await lector.ReadAsync();
        return (await lector.ReadAsync<T>()).AsList();
    }

    public async Task<int> ExecuteAsync(string sql, object? parametros = null)
    {
        await using var cn = await conexion.DataSource.OpenConnectionAsync();
        if (sesion.SucursalId is not int sucursal) return await cn.ExecuteAsync(sql, parametros);
        return await cn.ExecuteAsync(ConSucursal(sql), Parametros(parametros, sucursal));
    }

    private static string ConSucursal(string sql) => GucSucursal.Fijar + ";" + Environment.NewLine + sql;

    internal static DynamicParameters Parametros(object? parametros, int sucursal)
    {
        var p = parametros is null ? new DynamicParameters() : new DynamicParameters(parametros);
        p.Add(GucSucursal.Parametro, sucursal.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return p;
    }
}

/// <summary>
/// Pool de conexiones, creado la primera vez que se usa. Así la API arranca aunque no haya
/// conexión configurada (las pruebas que no usan la base corren igual) y falla con un
/// mensaje claro, sin datos de la conexión, en la primera consulta.
/// </summary>
public sealed class ConexionDb(IConfiguration configuration) : IAsyncDisposable
{
    private readonly Lazy<NpgsqlDataSource> _dataSource = new(() => NpgsqlDataSource.Create(Resolver(configuration)));

    public NpgsqlDataSource DataSource => _dataSource.Value;

    /// <summary>
    /// 1. <c>ConnectionStrings:Consultorio</c> (en local, de conexion.local.json);
    /// 2. <c>DATABASE_URL</c> (en Render, variable de entorno del servicio).
    /// Cualquiera de las dos puede venir como URL postgres:// o en formato Npgsql.
    /// </summary>
    public static string Resolver(IConfiguration configuration)
    {
        var cadena = configuration.GetConnectionString("Consultorio");
        if (!string.IsNullOrWhiteSpace(cadena)) return CadenaConexion.Normalizar(cadena);

        var url = configuration["DATABASE_URL"];
        if (!string.IsNullOrWhiteSpace(url))
            return CadenaConexion.ConMaximo(CadenaConexion.Normalizar(url),
                configuration.GetValue("BaseDatos:MaximoConexiones", CadenaConexion.MaximoPorOmision));

        throw new InvalidOperationException(
            "No hay conexión a la base configurada: en local, cree conexion.local.json a partir de " +
            "conexion.local.example.json; en Render, defina DATABASE_URL.");
    }

    public async ValueTask DisposeAsync()
    {
        if (_dataSource.IsValueCreated) await _dataSource.Value.DisposeAsync();
    }
}

/// <summary>
/// Cadena de conexión en cualquiera de los dos formatos:
/// - URL de Render: <c>postgres://usuario:clave@host[:puerto]/base[?sslmode=...]</c>, que se convierte;
/// - formato Npgsql: <c>Host=...;Database=...;...</c>, que se usa tal cual.
/// Los errores nunca incluyen la cadena ni sus partes.
/// </summary>
public static class CadenaConexion
{
    /// <summary>Tope del pool de la API en Render, si no está BaseDatos:MaximoConexiones (el de Npgsql es 100,
    /// que es el total del servidor: sin tope, la API podría dejar sin conexiones a las migraciones).</summary>
    public const int MaximoPorOmision = 20;

    public static string ConMaximo(string cadena, int maximo) =>
        new NpgsqlConnectionStringBuilder(cadena) { MaxPoolSize = maximo }.ConnectionString;

    public static bool EsUrl(string cadena) =>
        cadena.TrimStart().StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) ||
        cadena.TrimStart().StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase);

    /// <summary>Si es una URL, la convierte a formato Npgsql; si no, la devuelve igual.</summary>
    public static string Normalizar(string cadena) => EsUrl(cadena) ? DesdeUrl(cadena.Trim()) : cadena;

    /// <summary>URL → formato Npgsql. Puerto 5432 si no viene; SSL Mode=Require salvo que la URL diga otro sslmode.</summary>
    public static string DesdeUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
            throw new InvalidOperationException("La URL de conexión a la base no tiene un formato válido.");

        var credenciales = uri.UserInfo.Split(':', 2);
        var b = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(credenciales[0]),
            Password = credenciales.Length > 1 ? Uri.UnescapeDataString(credenciales[1]) : null,
            SslMode = SslMode.Require,
            // Sin Kerberos: Npgsql 10 lo intenta por omisión y la imagen de Render no trae libgssapi (aviso al
            // arrancar). La conexión va cifrada por SSL.
            GssEncryptionMode = GssEncryptionMode.Disable,
            ApplicationName = "Consultorio.Api"
        };

        foreach (var par in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = par.Split('=', 2);
            if (kv.Length == 2 && kv[0].Equals("sslmode", StringComparison.OrdinalIgnoreCase))
                b.SslMode = kv[1].ToLowerInvariant() switch
                {
                    "disable" => SslMode.Disable,
                    "allow" => SslMode.Allow,
                    "prefer" => SslMode.Prefer,
                    "require" => SslMode.Require,
                    "verify-ca" => SslMode.VerifyCA,
                    "verify-full" => SslMode.VerifyFull,
                    _ => b.SslMode
                };
        }

        return b.ConnectionString;
    }
}

internal static class ConfiguracionDapper
{
    /// <summary>Columnas snake_case de PostgreSQL → propiedades PascalCase (usuario_id → UsuarioId).</summary>
    [ModuleInitializer]
    internal static void Inicializar() => DefaultTypeMap.MatchNamesWithUnderscores = true;
}
