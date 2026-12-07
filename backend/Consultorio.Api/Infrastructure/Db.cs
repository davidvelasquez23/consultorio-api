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

/// <summary>Implementación de producción: una conexión del pool por llamada, con autocommit.</summary>
public sealed class Db(ConexionDb conexion) : IDb
{
    public async Task<T?> QueryFirstOrDefaultAsync<T>(string sql, object? parametros = null)
    {
        await using var cn = await conexion.DataSource.OpenConnectionAsync();
        return await cn.QueryFirstOrDefaultAsync<T>(sql, parametros);
    }

    public async Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? parametros = null)
    {
        await using var cn = await conexion.DataSource.OpenConnectionAsync();
        return (await cn.QueryAsync<T>(sql, parametros)).AsList();
    }

    public async Task<int> ExecuteAsync(string sql, object? parametros = null)
    {
        await using var cn = await conexion.DataSource.OpenConnectionAsync();
        return await cn.ExecuteAsync(sql, parametros);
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
    /// </summary>
    public static string Resolver(IConfiguration configuration)
    {
        var cadena = configuration.GetConnectionString("Consultorio");
        if (!string.IsNullOrWhiteSpace(cadena)) return cadena;

        var url = configuration["DATABASE_URL"];
        if (!string.IsNullOrWhiteSpace(url)) return CadenaConexion.DesdeUrl(url);

        throw new InvalidOperationException(
            "No hay conexión a la base configurada: en local, cree conexion.local.json a partir de " +
            "conexion.local.example.json; en Render, defina DATABASE_URL.");
    }

    public async ValueTask DisposeAsync()
    {
        if (_dataSource.IsValueCreated) await _dataSource.Value.DisposeAsync();
    }
}

/// <summary>Convierte postgresql://usuario:clave@host:puerto/base?sslmode=... al formato de Npgsql.</summary>
public static class CadenaConexion
{
    public static string DesdeUrl(string url)
    {
        var uri = new Uri(url);
        var credenciales = uri.UserInfo.Split(':', 2);
        var b = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort || uri.Port <= 0 ? 5432 : uri.Port,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(credenciales[0]),
            Password = credenciales.Length > 1 ? Uri.UnescapeDataString(credenciales[1]) : null,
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
