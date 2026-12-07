using Amazon.S3.Model;
using Consultorio.Api.Infrastructure;
using Microsoft.Extensions.Configuration;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Prueba contra el bucket <b>real</b> de Cloudflare R2, con las credenciales de Almacen:R2 de
/// conexion.local.json (las lee este proceso; nunca se imprimen). Solo corre con
/// CONSULTORIO_PRUEBAS_R2_REAL=1 como variable del proceso de pruebas. Sube un archivo pequeño con
/// una clave nueva, lo lee, lo compara y lo borra en un finally, aunque falle. No toca la base.
/// </summary>
public sealed class R2RealTests
{
    public const string Variable = "CONSULTORIO_PRUEBAS_R2_REAL";

    [Fact]
    public async Task Sube_lee_compara_y_borra_en_el_bucket_real_sin_dejar_nada()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable(Variable) == "1", $"Prueba contra R2 real omitida: requiere {Variable}=1.");
        var archivo = ConexionLocal.Buscar();
        Assert.SkipWhen(archivo is null, "No hay conexion.local.json.");
        var opciones = new ConfigurationBuilder().AddJsonFile(archivo!).Build()
            .GetSection(OpcionesR2.Seccion).Get<OpcionesR2>() ?? new OpcionesR2();
        Assert.False(opciones.Vacias, "conexion.local.json no tiene Almacen:R2.");
        Assert.Empty(opciones.Errores());

        using var almacen = AlmacenR2.Crear(opciones);
        using var s3 = AlmacenR2.ClienteS3(opciones);
        var clave = ClaveAlmacen.Nueva(DateOnly.FromDateTime(DateTime.UtcNow), "pdf");
        byte[] contenido = [.. "%PDF-1.4\n% prueba R2 "u8, .. Guid.NewGuid().ToByteArray()];
        try
        {
            await almacen.GuardarAsync(clave, contenido);
            await Assert.ThrowsAsync<IOException>(() => almacen.GuardarAsync(clave, [1])); // no se sobrescribe

            await using var leido = await almacen.AbrirAsync(clave);
            Assert.NotNull(leido);
            using var ms = new MemoryStream();
            await leido.CopyToAsync(ms);
            Assert.Equal(contenido, ms.ToArray());
        }
        finally
        {
            await almacen.DescartarAsync(clave);
        }

        Assert.Null(await almacen.AbrirAsync(clave));
        var lista = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = opciones.Bucket!.Trim(), Prefix = clave });
        Assert.Empty(lista.S3Objects ?? []);

        // Cuántos objetos hay en el bucket en total (para el informe; sin nombres)
        var todos = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = opciones.Bucket!.Trim() });
        TestContext.Current.SendDiagnosticMessage($"R2 real: objetos en el bucket al terminar = {(todos.S3Objects ?? []).Count}");
    }
}
