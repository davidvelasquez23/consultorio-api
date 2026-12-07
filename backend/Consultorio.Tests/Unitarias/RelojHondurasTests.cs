using Consultorio.Api.Infrastructure;

namespace Consultorio.Tests.Unitarias;

/// <summary>Regla: una sola hora, la de Honduras (America/Tegucigalpa, UTC−6 todo el año).</summary>
public sealed class RelojHondurasTests
{
    private sealed class RelojFijo(DateTimeOffset utc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utc;
    }

    [Fact]
    public void Ahora_es_UTC_menos_6_y_hoy_cambia_a_medianoche_de_Honduras()
    {
        var reloj = new RelojHonduras(new RelojFijo(new DateTimeOffset(2026, 12, 7, 0, 30, 15, 700, TimeSpan.Zero)));

        Assert.Equal(new DateTime(2026, 12, 6, 18, 30, 15), reloj.Ahora());
        Assert.Equal(new DateOnly(2026, 12, 6), reloj.Hoy());
    }

    [Fact]
    public void Sin_horario_de_verano()
    {
        var julio = new RelojHonduras(new RelojFijo(new DateTimeOffset(2026, 7, 1, 12, 0, 0, TimeSpan.Zero)));
        Assert.Equal(new DateTime(2026, 7, 1, 6, 0, 0), julio.Ahora());
    }
}
