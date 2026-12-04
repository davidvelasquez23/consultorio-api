using System.Reflection;
using Dapper;
using Npgsql;

namespace Consultorio.Api.Infrastructure;

/// <summary>
/// Ejecuta funciones de PostgreSQL con Dapper (equivalentes a los procedimientos de SQL Server
/// del proyecto original). Los repositorios solo usan esta interfaz.
/// Las propiedades de <c>parametros</c> se pasan con notación nombrada: Propiedad → p_Propiedad.
/// </summary>
public interface ISqlExecutor
{
    Task<T?> QueryFirstOrDefaultAsync<T>(string funcion, object? parametros = null);
    Task<IReadOnlyList<T>> QueryAsync<T>(string funcion, object? parametros = null);
    Task ExecuteAsync(string funcion, object? parametros = null);
}

/// <summary>Implementación de producción: una conexión del pool por llamada.</summary>
public sealed class SqlExecutor : ISqlExecutor
{
    private readonly NpgsqlDataSource _dataSource;

    public SqlExecutor(IConfiguration configuration)
    {
        var cadena = configuration.GetConnectionString("Consultorio");
        if (string.IsNullOrWhiteSpace(cadena))
            cadena = CadenaConexion.DesdeUrl(configuration["DATABASE_URL"]
                ?? throw new InvalidOperationException(
                    "Falta la conexión: defina DATABASE_URL en el .env o 'ConnectionStrings:Consultorio'."));

        _dataSource = NpgsqlDataSource.Create(cadena);
    }

    public async Task<T?> QueryFirstOrDefaultAsync<T>(string funcion, object? parametros = null)
    {
        await using var cn = await _dataSource.OpenConnectionAsync();
        return await cn.QueryFirstOrDefaultAsync<T>(Sql(funcion, parametros), parametros);
    }

    public async Task<IReadOnlyList<T>> QueryAsync<T>(string funcion, object? parametros = null)
    {
        await using var cn = await _dataSource.OpenConnectionAsync();
        var filas = await cn.QueryAsync<T>(Sql(funcion, parametros), parametros);
        return filas.AsList();
    }

    public async Task ExecuteAsync(string funcion, object? parametros = null)
    {
        await using var cn = await _dataSource.OpenConnectionAsync();
        await cn.ExecuteAsync(Sql(funcion, parametros), parametros);
    }

    /// <summary>SELECT * FROM esquema.funcion(p_A => @A, p_B => @B).</summary>
    private static string Sql(string funcion, object? parametros)
    {
        var args = parametros?.GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => $"p_{p.Name} => @{p.Name}") ?? [];
        return $"SELECT * FROM {funcion}({string.Join(", ", args)})";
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
