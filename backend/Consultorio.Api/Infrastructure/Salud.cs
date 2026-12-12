using Amazon.S3;
using Dapper;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace Consultorio.Api.Infrastructure;

/// <summary>Algo externo que la API necesita para trabajar. Lanza si no está bien configurado o no responde.</summary>
public interface IComprobacionSalud
{
    string Nombre { get; }
    Task ComprobarAsync(CancellationToken ct);
}

/// <summary>
/// La base: ingreso, base correcta y permisos del rol. Llama una función del sistema y no un <c>SELECT 1</c>,
/// que también respondería bien en otra base o sin permisos.
/// </summary>
public sealed class SaludBase(ConexionDb conexion) : IComprobacionSalud
{
    public string Nombre => "base de datos";

    public async Task ComprobarAsync(CancellationToken ct)
    {
        await using var cn = await conexion.DataSource.OpenConnectionAsync(ct);
        await cn.ExecuteScalarAsync(new CommandDefinition("SELECT cfg.fn_ahora()", cancellationToken: ct));
    }
}

/// <summary>Los adjuntos: en R2, que la cuenta, el bucket y el token sirvan para leer. Fuera de desarrollo, la carpeta
/// local no vale: en Render el disco es efímero.</summary>
public sealed class SaludAlmacen(IAlmacenArchivos almacen, IHostEnvironment entorno) : IComprobacionSalud
{
    public string Nombre => "almacén de adjuntos";

    public Task ComprobarAsync(CancellationToken ct) => almacen switch
    {
        AlmacenR2 r2 => r2.ComprobarAsync(ct),
        _ when entorno.IsDevelopment() => Task.CompletedTask,
        _ => throw new InvalidOperationException("Falta configurar Cloudflare R2.")
    };
}

/// <summary>
/// <c>/health</c> (Fase 10): no responde bien hasta que la base y R2 hayan respondido una vez desde el arranque, para
/// que Render no publique una versión con una conexión mal configurada y siga atendiendo la anterior.
/// Después ya no los consulta: Render usa la misma ruta con la API en marcha, y una falla pasajera de R2 sacaría de
/// servicio a todo el sistema. La respuesta no dice qué falló; el log sí, sin datos de la conexión.
/// </summary>
public sealed class SaludArranque(IEnumerable<IComprobacionSalud> comprobaciones, ILogger<SaludArranque> logger)
    : IHealthCheck, IDisposable
{
    /// <summary>Render espera la respuesta 5 segundos.</summary>
    public static readonly TimeSpan Limite = TimeSpan.FromSeconds(4);

    private readonly List<IComprobacionSalud> _pendientes = comprobaciones.ToList();
    private readonly SemaphoreSlim _turno = new(1, 1); // la ruta es pública: una comprobación a la vez
    private volatile bool _listo;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        if (_listo) return HealthCheckResult.Healthy();
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(Limite);
        try
        {
            await _turno.WaitAsync(limite.Token);
        }
        catch (OperationCanceledException)
        {
            return HealthCheckResult.Unhealthy();
        }
        try
        {
            var bien = await Task.WhenAll(_pendientes.Select(c => RespondeAsync(c, limite.Token)));
            for (var i = bien.Length - 1; i >= 0; i--)
                if (bien[i]) _pendientes.RemoveAt(i);
            _listo = _pendientes.Count == 0;
            return _listo ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
        }
        finally
        {
            _turno.Release();
        }
    }

    private async Task<bool> RespondeAsync(IComprobacionSalud c, CancellationToken ct)
    {
        try
        {
            await c.ComprobarAsync(ct);
            return true;
        }
        catch (Exception e)
        {
            logger.LogError("La API no está lista: falla {Comprobacion} ({Motivo}).", c.Nombre, Motivo(e));
            return false;
        }
    }

    // Solo el tipo y el código: el mensaje de la excepción puede traer el usuario, el servidor o el bucket.
    private static string Motivo(Exception e) => e switch
    {
        PostgresException p => $"PostgreSQL {p.SqlState}",
        AmazonS3Exception s => $"R2 {(int)s.StatusCode} {s.ErrorCode}",
        OperationCanceledException => "sin respuesta a tiempo",
        _ => e.GetType().Name
    };

    public void Dispose() => _turno.Dispose();
}
