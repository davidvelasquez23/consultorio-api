using Consultorio.Api.Infrastructure;

namespace Consultorio.Tests.Unitarias;

public sealed class ImagenesTests
{
    public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
    public static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46];

    [Fact]
    public void Reconoce_PNG_y_JPEG_por_la_firma_de_los_bytes()
    {
        Assert.Equal(Imagenes.Png, Imagenes.DetectarTipo(Png));
        Assert.Equal(Imagenes.Jpeg, Imagenes.DetectarTipo(Jpeg));
    }

    [Theory]
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 })] // GIF
    [InlineData(new byte[] { 0x3C, 0x73, 0x76, 0x67 })]             // <svg
    [InlineData(new byte[] { 0x89, 0x50, 0x4E })]                   // PNG cortado
    [InlineData(new byte[] { })]
    public void Rechaza_lo_que_no_es_PNG_ni_JPEG(byte[] bytes)
    {
        Assert.Null(Imagenes.DetectarTipo(bytes));
    }

    [Fact]
    public void Valida_tamano_maximo_de_512_KB()
    {
        var justo = new byte[Imagenes.TamanoMaximo];
        Png.CopyTo(justo, 0);
        var grande = new byte[Imagenes.TamanoMaximo + 1];
        Png.CopyTo(grande, 0);

        Assert.Equal(Imagenes.Png, Imagenes.Validar(justo));
        Assert.Equal(Imagenes.MsgDemasiadoGrande, Assert.Throws<ReglaNegocioException>(() => Imagenes.Validar(grande)).Message);
        Assert.Equal(Imagenes.MsgVacia, Assert.Throws<ReglaNegocioException>(() => Imagenes.Validar([])).Message);
        Assert.Equal(Imagenes.MsgTipoInvalido,
            Assert.Throws<ReglaNegocioException>(() => Imagenes.Validar("no soy imagen"u8.ToArray())).Message);
    }

    [Fact]
    public void Arma_el_data_url()
    {
        Assert.StartsWith("data:image/png;base64,", Imagenes.DataUrl(Png, Imagenes.Png));
        Assert.Null(Imagenes.DataUrl(null, Imagenes.Png));
    }
}
