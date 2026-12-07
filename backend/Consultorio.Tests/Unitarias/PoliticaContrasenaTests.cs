using Consultorio.Api.Auth;

namespace Consultorio.Tests.Unitarias;

/// <summary>Regla: 8 o más caracteres, con mayúscula, minúscula y número.</summary>
public sealed class PoliticaContrasenaTests
{
    [Theory]
    [InlineData("Abcdefg1")]
    [InlineData("Contraseña2026")]
    [InlineData("ÁrbolVerde9")]
    public void Cumple_la_politica(string contrasena) => Assert.Empty(PoliticaContrasena.Validar(contrasena));

    [Theory]
    [InlineData("Abcde1", "al menos 8")]
    [InlineData("abcdefg1", "mayúscula")]
    [InlineData("ABCDEFG1", "minúscula")]
    [InlineData("Abcdefgh", "número")]
    [InlineData("", "al menos 8")]
    [InlineData(null, "al menos 8")]
    public void No_cumple_y_dice_por_que(string? contrasena, string motivo) =>
        Assert.Contains(PoliticaContrasena.Validar(contrasena), e => e.Contains(motivo));

    [Fact]
    public void La_contrasena_temporal_generada_siempre_cumple_y_no_se_repite()
    {
        var generadas = Enumerable.Range(0, 300).Select(_ => GeneradorContrasena.Generar()).ToList();

        Assert.All(generadas, c => Assert.Empty(PoliticaContrasena.Validar(c)));
        Assert.All(generadas, c => Assert.Equal(12, c.Length));
        Assert.Equal(generadas.Count, generadas.Distinct().Count());
    }
}
