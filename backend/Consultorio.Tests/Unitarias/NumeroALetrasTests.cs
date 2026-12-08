using Consultorio.Api.Services;

namespace Consultorio.Tests.Unitarias;

/// <summary>Total en letras de la hoja matricial (FAC-02, decisión 8 del usuario).</summary>
public sealed class NumeroALetrasTests
{
    [Theory]
    [InlineData("1234.50", "UN MIL DOSCIENTOS TREINTA Y CUATRO LEMPIRAS CON 50/100")]
    [InlineData("0", "CERO LEMPIRAS CON 00/100")]
    [InlineData("0.99", "CERO LEMPIRAS CON 99/100")]
    [InlineData("1", "UN LEMPIRA CON 00/100")]
    [InlineData("15", "QUINCE LEMPIRAS CON 00/100")]
    [InlineData("16.05", "DIECISÉIS LEMPIRAS CON 05/100")]
    [InlineData("21", "VEINTIÚN LEMPIRAS CON 00/100")]
    [InlineData("31", "TREINTA Y UN LEMPIRAS CON 00/100")]
    [InlineData("100", "CIEN LEMPIRAS CON 00/100")]
    [InlineData("101", "CIENTO UN LEMPIRAS CON 00/100")]
    [InlineData("484.12", "CUATROCIENTOS OCHENTA Y CUATRO LEMPIRAS CON 12/100")]
    [InlineData("500", "QUINIENTOS LEMPIRAS CON 00/100")]
    [InlineData("1000", "UN MIL LEMPIRAS CON 00/100")]
    [InlineData("21000", "VEINTIÚN MIL LEMPIRAS CON 00/100")]
    [InlineData("100000", "CIEN MIL LEMPIRAS CON 00/100")]
    [InlineData("999999.99", "NOVECIENTOS NOVENTA Y NUEVE MIL NOVECIENTOS NOVENTA Y NUEVE LEMPIRAS CON 99/100")]
    [InlineData("1000000", "UN MILLÓN DE LEMPIRAS CON 00/100")]
    [InlineData("2001001", "DOS MILLONES UN MIL UN LEMPIRAS CON 00/100")]
    [InlineData("99999999.99", "NOVENTA Y NUEVE MILLONES NOVECIENTOS NOVENTA Y NUEVE MIL NOVECIENTOS NOVENTA Y NUEVE LEMPIRAS CON 99/100")]
    public void Convierte_el_total_a_letras(string monto, string esperado) =>
        Assert.Equal(esperado, NumeroALetras.Lempiras(decimal.Parse(monto, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("-0.01")]
    [InlineData("100000000")]
    public void Fuera_de_rango_lanza(string monto) =>
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            NumeroALetras.Lempiras(decimal.Parse(monto, System.Globalization.CultureInfo.InvariantCulture)));
}
