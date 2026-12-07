using Consultorio.Api.Services;

namespace Consultorio.Tests.Unitarias;

/// <summary>Estado del CAI con las alertas de CFG-04 (30 días, 50 números).</summary>
public sealed class EstadoCaiTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 6);

    private static EstadoCai.Resultado Calcular(int siguiente, int final, DateOnly limite, bool activo = true) =>
        EstadoCai.Calcular(activo, siguiente, final, limite, Hoy, alertaDias: 30, alertaNumeros: 50);

    [Fact]
    public void Con_rango_y_tiempo_de_sobra_esta_activo_sin_alertas()
    {
        var r = Calcular(1, 1000, Hoy.AddDays(90));
        Assert.Equal(EstadoCai.Activo, r.Estado);
        Assert.Equal(1000, r.NumerosRestantes);
        Assert.Equal(90, r.DiasRestantes);
        Assert.Empty(r.Alertas);
    }

    [Fact]
    public void A_30_dias_o_menos_avisa_que_vence()
    {
        var r = Calcular(1, 1000, Hoy.AddDays(30));
        Assert.Equal(EstadoCai.PorVencer, r.Estado);
        Assert.Equal(["El CAI vence en 30 días."], r.Alertas);
        Assert.Equal(["El CAI vence hoy."], Calcular(1, 1000, Hoy).Alertas);
    }

    [Fact]
    public void Con_50_numeros_o_menos_avisa_que_se_agota_y_tiene_prioridad()
    {
        var r = Calcular(951, 1000, Hoy.AddDays(10));
        Assert.Equal(EstadoCai.PorAgotarse, r.Estado);
        Assert.Equal(50, r.NumerosRestantes);
        Assert.Equal(2, r.Alertas.Count);
        Assert.Equal(EstadoCai.Activo, Calcular(950, 1000, Hoy.AddDays(90)).Estado); // 51 restantes
    }

    [Fact]
    public void Vencido_y_agotado()
    {
        Assert.Equal(EstadoCai.Vencido, Calcular(1, 1000, Hoy.AddDays(-1)).Estado);
        var agotado = Calcular(1001, 1000, Hoy.AddDays(90));
        Assert.Equal(EstadoCai.Agotado, agotado.Estado);
        Assert.Equal(0, agotado.NumerosRestantes);
    }

    [Fact]
    public void Un_CAI_inactivo_no_lleva_alertas()
    {
        var r = Calcular(1, 10, Hoy.AddDays(-5), activo: false);
        Assert.Equal(EstadoCai.Inactivo, r.Estado);
        Assert.Empty(r.Alertas);
    }
}
