using Consultorio.Api.Infrastructure;

namespace Consultorio.Tests.Unitarias;

/// <summary>Almacén de adjuntos (carpeta local) y validación de archivos clínicos, sin base.</summary>
public sealed class AlmacenTests : IDisposable
{
    private readonly string _raiz = Path.Combine(Path.GetTempPath(), "consultorio-pruebas-almacen", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_raiz)) Directory.Delete(_raiz, recursive: true);
    }

    [Fact]
    public async Task Guarda_abre_y_descarta_sin_sobrescribir()
    {
        var almacen = new AlmacenLocal(_raiz);
        var clave = ClaveAlmacen.Nueva(new DateOnly(2026, 12, 7), "pdf");
        Assert.StartsWith("adjuntos/2026/12/", clave);

        await almacen.GuardarAsync(clave, [1, 2, 3]);
        await using (var s = await almacen.AbrirAsync(clave))
        {
            using var ms = new MemoryStream();
            await s!.CopyToAsync(ms);
            Assert.Equal([1, 2, 3], ms.ToArray());
        }

        await Assert.ThrowsAsync<IOException>(() => almacen.GuardarAsync(clave, [9]));
        await almacen.DescartarAsync(clave);
        Assert.Null(await almacen.AbrirAsync(clave));
    }

    [Fact]
    public async Task Los_comprobantes_de_gastos_van_en_su_carpeta_y_solo_hay_dos_carpetas()
    {
        var almacen = new AlmacenLocal(_raiz);
        var clave = ClaveAlmacen.Nueva(new DateOnly(2026, 12, 7), "png", ClaveAlmacen.Comprobantes);
        Assert.Matches("^comprobantes/2026/12/[0-9a-f]{32}\\.png$", clave);
        await almacen.GuardarAsync(clave, [7]);
        await using (var s = await almacen.AbrirAsync(clave))
            Assert.NotNull(s);

        Assert.Throws<ArgumentException>(() => ClaveAlmacen.Nueva(new DateOnly(2026, 12, 7), "pdf", "../otra"));
        Assert.Throws<ArgumentException>(() => ClaveAlmacen.Validar("facturas/2026/12/0123456789abcdef0123456789abcdef.pdf"));
    }

    [Theory]
    [InlineData("comprobantes/2026/12/../../secreto.pdf")]
    [InlineData("../conexion.local.json")]
    [InlineData("adjuntos/2026/12/../../../secreto.pdf")]
    [InlineData("adjuntos/2026/12/abc.pdf")]
    [InlineData("adjuntos/2026/12/0123456789abcdef0123456789abcdef.exe")]
    [InlineData("C:/Windows/win.ini")]
    public async Task Las_claves_que_no_genera_la_API_se_rechazan(string clave)
    {
        var almacen = new AlmacenLocal(_raiz);
        Assert.Throws<ArgumentException>(() => ClaveAlmacen.Validar(clave));
        await Assert.ThrowsAsync<ArgumentException>(() => almacen.AbrirAsync(clave));
    }

    [Fact]
    public void El_tipo_se_reconoce_por_el_contenido()
    {
        Assert.Equal("application/pdf", ArchivosClinicos.DetectarTipo("%PDF-1.7"u8));
        Assert.Equal("image/png", ArchivosClinicos.DetectarTipo([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0]));
        Assert.Equal("image/jpeg", ArchivosClinicos.DetectarTipo([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Null(ArchivosClinicos.DetectarTipo("GIF89a"u8));
        Assert.Null(ArchivosClinicos.DetectarTipo("<html>%PDF-"u8));
    }

    [Fact]
    public void Validar_rechaza_vacio_tipo_falso_y_mas_de_10_MB()
    {
        Assert.Equal(ArchivosClinicos.MsgVacio, Assert.Throws<ReglaNegocioException>(() => ArchivosClinicos.Validar([])).Message);
        Assert.Equal(ArchivosClinicos.MsgTipoInvalido,
            Assert.Throws<ReglaNegocioException>(() => ArchivosClinicos.Validar("hola"u8.ToArray())).Message);

        var limite = new byte[ArchivosClinicos.TamanoMaximo];
        "%PDF-"u8.CopyTo(limite);
        Assert.Equal("application/pdf", ArchivosClinicos.Validar(limite));
        var grande = new byte[ArchivosClinicos.TamanoMaximo + 1];
        "%PDF-"u8.CopyTo(grande);
        Assert.Equal(ArchivosClinicos.MsgDemasiadoGrande, Assert.Throws<ReglaNegocioException>(() => ArchivosClinicos.Validar(grande)).Message);
    }

    [Theory]
    [InlineData("../../laboratorio.pdf", "laboratorio.pdf")]
    [InlineData("C:\\Users\\x\\foto.png", "foto.png")]
    [InlineData("  ", "archivo")]
    [InlineData(null, "archivo")]
    public void El_nombre_del_archivo_se_limpia(string? nombre, string esperado) =>
        Assert.Equal(esperado, ArchivosClinicos.NombreLimpio(nombre));
}
