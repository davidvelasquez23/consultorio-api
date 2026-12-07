namespace Consultorio.Api.Infrastructure;

/// <summary>
/// Hora de Honduras en el backend: <see cref="TimeProvider"/> con la zona IANA
/// America/Tegucigalpa, la misma de cfg.fn_ahora() en la base. Las fechas de negocio que se
/// guardan las pone la base; esto es para lo que la API necesite mostrar o comparar.
/// </summary>
public sealed class RelojHonduras(TimeProvider reloj)
{
    public const string ZonaIana = "America/Tegucigalpa";

    public static readonly TimeZoneInfo Zona = TimeZoneInfo.FindSystemTimeZoneById(ZonaIana);

    /// <summary>Fecha y hora local de Honduras, sin fracciones de segundo (como timestamp(0)).</summary>
    public DateTime Ahora()
    {
        var local = TimeZoneInfo.ConvertTime(reloj.GetUtcNow(), Zona).DateTime;
        return new DateTime(local.Ticks - local.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Unspecified);
    }

    public DateOnly Hoy() => DateOnly.FromDateTime(Ahora());
}
