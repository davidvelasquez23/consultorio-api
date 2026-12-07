using System.Xml.Linq;
using Npgsql;

namespace Consultorio.Tests.Infraestructura;

/// <summary>
/// Pruebas de concurrencia: dos (o más) conexiones reales que compiten por las mismas filas.
/// Como una conexión no ve lo que otra no ha confirmado, la prueba confirma sus propios datos,
/// marcados con <see cref="Marca"/>, y los borra al final en un finally, aunque falle.
/// Solo corren con CONSULTORIO_PRUEBAS_CONCURRENCIA=1: como variable del proceso de pruebas o,
/// si no está, en pruebas.local.runsettings (raíz del backend, ignorado por Git; plantilla en
/// pruebas.local.example.runsettings). xUnit v3 sobre Microsoft.Testing.Platform no acepta
/// --settings, así que el archivo se lee aquí, buscándolo igual que conexion.local.json.
/// </summary>
public static class Concurrencia
{
    public const string Variable = "CONSULTORIO_PRUEBAS_CONCURRENCIA";
    public const string ArchivoLocal = "pruebas.local.runsettings";

    private static readonly Lazy<bool> _activas = new(() =>
        (Environment.GetEnvironmentVariable(Variable) ?? DelArchivoLocal()) == "1");

    private static string? DelArchivoLocal()
    {
        foreach (var inicio in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (var dir = new DirectoryInfo(inicio); dir is not null; dir = dir.Parent)
            {
                var ruta = Path.Combine(dir.FullName, ArchivoLocal);
                if (File.Exists(ruta))
                    return XDocument.Load(ruta)
                        .Descendants("EnvironmentVariables").Elements(Variable).FirstOrDefault()?.Value.Trim();
            }

        return null;
    }

    public static void Requerir()
    {
        Assert.SkipUnless(_activas.Value, $"Prueba de concurrencia omitida: requiere {Variable}=1.");
        ConexionPrueba.RequerirBase();
    }

    /// <summary>Marca única de los datos de una ejecución: "[CONCURRENCIA] " + guid.</summary>
    public static string Marca() => "[CONCURRENCIA] " + Guid.NewGuid().ToString("N");

    public static async Task<NpgsqlConnection> AbrirAsync()
    {
        var cn = new NpgsqlConnection(ConexionPrueba.Cadena);
        await cn.OpenAsync();
        return cn;
    }

    /// <summary>Espera hasta que la conexión <paramref name="bloqueada"/> esté esperando un bloqueo de otra.</summary>
    public static async Task EsperarBloqueoAsync(NpgsqlConnection bloqueada, Task operacion, int segundos = 15)
    {
        await using var monitor = await AbrirAsync();
        var limite = DateTime.UtcNow.AddSeconds(segundos);
        while (DateTime.UtcNow < limite)
        {
            if (operacion.IsCompleted)
                Assert.Fail("La operación terminó sin esperar el bloqueo de la otra conexión.");
            await using var cmd = new NpgsqlCommand("SELECT cardinality(pg_blocking_pids(@pid)) > 0", monitor);
            cmd.Parameters.AddWithValue("pid", bloqueada.ProcessID);
            if ((bool)(await cmd.ExecuteScalarAsync())!) return;
            await Task.Delay(100);
        }

        Assert.Fail("La conexión no llegó a esperar el bloqueo.");
    }

    public static async Task<int> EjecutarAsync(NpgsqlConnection cn, NpgsqlTransaction? tx, string sql, params (string, object)[] p)
    {
        await using var cmd = new NpgsqlCommand(sql, cn, tx);
        foreach (var (nombre, valor) in p) cmd.Parameters.AddWithValue(nombre, valor);
        return await cmd.ExecuteNonQueryAsync();
    }

    public static async Task<T> EscalarAsync<T>(NpgsqlConnection cn, NpgsqlTransaction? tx, string sql, params (string, object)[] p)
    {
        await using var cmd = new NpgsqlCommand(sql, cn, tx);
        foreach (var (nombre, valor) in p) cmd.Parameters.AddWithValue(nombre, valor);
        return (T)(await cmd.ExecuteScalarAsync())!;
    }
}
