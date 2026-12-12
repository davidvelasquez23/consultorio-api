using System.Text.Json.Nodes;
using Consultorio.Api.Services;

namespace Consultorio.Tests.Unitarias;

/// <summary>DSH-01: el bloque del CAI usa la misma regla que CFG-02 y FAC-01 (<see cref="EstadoCai"/>).</summary>
public sealed class DashboardCaiTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 11);

    private static JsonNode Datos(int siguiente, int final, string fechaLimite) => JsonNode.Parse(
        $$$"""{"alertaDias": 30, "alertaNumeros": 50, "activo": {"caiId": 1, "numeroSiguiente": {{{siguiente}}}, "rangoFinal": {{{final}}}, "fechaLimite": "{{{fechaLimite}}}", "proximoNumero": "000-001-01-00000001"}}""")!;

    [Fact]
    public void Sin_permiso_el_bloque_es_null() => Assert.Null(DashboardService.Cai(null, Hoy));

    [Fact]
    public void Sin_CAI_activo_avisa_que_no_se_pueden_emitir_facturas()
    {
        var cai = DashboardService.Cai(JsonNode.Parse("""{"alertaDias": 30, "alertaNumeros": 50, "activo": null}"""), Hoy)!;
        Assert.False(cai["tieneCai"]!.GetValue<bool>());
        Assert.Contains("no tiene un CAI activo", cai["alertas"]![0]!.GetValue<string>());
    }

    [Theory]
    [InlineData(1, 1000, "2027-12-31", EstadoCai.Activo, 0)]
    [InlineData(1, 1000, "2026-12-20", EstadoCai.PorVencer, 1)]
    [InlineData(960, 1000, "2027-12-31", EstadoCai.PorAgotarse, 1)]
    [InlineData(960, 1000, "2026-12-20", EstadoCai.PorAgotarse, 2)]
    [InlineData(1001, 1000, "2027-12-31", EstadoCai.Agotado, 1)]
    [InlineData(1, 1000, "2026-12-10", EstadoCai.Vencido, 1)]
    public void El_estado_y_las_alertas_salen_de_EstadoCai(int siguiente, int final, string fechaLimite, string estado, int alertas)
    {
        var cai = DashboardService.Cai(Datos(siguiente, final, fechaLimite), Hoy)!;
        Assert.True(cai["tieneCai"]!.GetValue<bool>());
        Assert.Equal(estado, cai["estado"]!.GetValue<string>());
        Assert.Equal(alertas, cai["alertas"]!.AsArray().Count);
        Assert.Equal(fechaLimite, cai["fechaLimite"]!.GetValue<string>());
    }
}
