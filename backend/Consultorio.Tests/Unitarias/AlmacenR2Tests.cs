using Consultorio.Api.Infrastructure;
using Consultorio.Tests.Infraestructura;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Consultorio.Tests.Unitarias;

/// <summary>Almacén en Cloudflare R2 contra un R2 simulado (sin red), y la elección del almacén.</summary>
public sealed class AlmacenR2Tests
{
    private static string Clave() => ClaveAlmacen.Nueva(new DateOnly(2026, 12, 7), "pdf");

    [Fact]
    public async Task Guarda_abre_y_descarta_sin_sobrescribir_como_el_almacen_local()
    {
        var r2 = new R2Simulado();
        using var almacen = r2.Almacen();
        var clave = Clave();

        await almacen.GuardarAsync(clave, [1, 2, 3]);
        Assert.Equal([1, 2, 3], r2.Objetos[$"{R2Simulado.BucketPrueba}/{clave}"]);
        await using (var s = await almacen.AbrirAsync(clave))
        {
            using var ms = new MemoryStream();
            await s!.CopyToAsync(ms);
            Assert.Equal([1, 2, 3], ms.ToArray());
        }

        // Una clave nunca se sobrescribe (If-None-Match: *)
        await Assert.ThrowsAsync<IOException>(() => almacen.GuardarAsync(clave, [9]));
        Assert.Equal([1, 2, 3], r2.Objetos[$"{R2Simulado.BucketPrueba}/{clave}"]);

        await almacen.DescartarAsync(clave);
        Assert.Empty(r2.Objetos);
        Assert.Null(await almacen.AbrirAsync(clave));
        await almacen.DescartarAsync(clave); // descartar lo que ya no está no falla
    }

    [Fact]
    public async Task Va_al_bucket_privado_de_la_cuenta_firmado_y_sin_mostrar_el_secreto()
    {
        var r2 = new R2Simulado();
        using var almacen = r2.Almacen();
        var clave = Clave();
        await almacen.GuardarAsync(clave, [1]);
        await almacen.AbrirAsync(clave);

        Assert.Equal(2, r2.Peticiones.Count);
        foreach (var p in r2.Peticiones)
        {
            Assert.Equal($"https://{R2Simulado.Cuenta}.r2.cloudflarestorage.com/{R2Simulado.BucketPrueba}/{clave}",
                Uri.UnescapeDataString(p.Url.GetLeftPart(UriPartial.Path)));
            // Firmado en el encabezado, nunca en la URL (no hay enlaces prefirmados)
            Assert.DoesNotContain("X-Amz-Signature", p.Url.Query, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("X-Amz-Credential", p.Url.Query, StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith($"AWS4-HMAC-SHA256 Credential={R2Simulado.AccessKey}/", p.Autorizacion);
            Assert.Contains("/auto/s3/aws4_request", p.Autorizacion);
            Assert.DoesNotContain(R2Simulado.SecretKey, p.Texto);
        }
        // Un archivo nunca se sube público
        var put = r2.Peticiones.First();
        Assert.Equal(HttpMethod.Put, put.Metodo);
        Assert.False(put.Encabezados.ContainsKey("x-amz-acl"));
        // Formato que acepta R2: cuerpo entero (sin aws-chunked) y sin suma de verificación extra
        Assert.Equal("UNSIGNED-PAYLOAD", put.Encabezados["x-amz-content-sha256"]);
        Assert.False(put.Encabezados.TryGetValue("Content-Encoding", out var codificacion) && codificacion.Contains("aws-chunked"));
        Assert.DoesNotContain(put.Encabezados.Keys, k => k.StartsWith("x-amz-checksum-", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("*", put.Encabezados["If-None-Match"]);
    }

    [Theory]
    [InlineData("../conexion.local.json")]
    [InlineData("adjuntos/2026/12/../../../secreto.pdf")]
    [InlineData("otro-bucket/adjuntos/2026/12/0123456789abcdef0123456789abcdef.pdf")]
    public async Task Las_claves_que_no_genera_la_API_se_rechazan_sin_llamar_a_R2(string clave)
    {
        var r2 = new R2Simulado();
        using var almacen = r2.Almacen();
        await Assert.ThrowsAsync<ArgumentException>(() => almacen.AbrirAsync(clave));
        await Assert.ThrowsAsync<ArgumentException>(() => almacen.GuardarAsync(clave, [1]));
        await Assert.ThrowsAsync<ArgumentException>(() => almacen.DescartarAsync(clave));
        Assert.Empty(r2.Peticiones);
    }

    [Fact]
    public async Task Las_pruebas_nunca_usan_el_R2_real_de_la_configuracion_local()
    {
        // Aunque conexion.local.json tenga Almacen:R2, la API de pruebas usa su carpeta temporal
        await using var api = new ApiFactory();
        Assert.IsType<AlmacenLocal>(api.Services.GetService(typeof(IAlmacenArchivos)));
    }

    // ---------- Elección del almacén ----------

    private static IConfiguration Configuracion(Dictionary<string, string?> valores) =>
        new ConfigurationBuilder().AddInMemoryCollection(valores).Build();

    private static Dictionary<string, string?> VariablesR2() => new()
    {
        ["Almacen:R2:CuentaId"] = R2Simulado.Cuenta,
        ["Almacen:R2:Bucket"] = R2Simulado.BucketPrueba,
        ["Almacen:R2:AccessKeyId"] = R2Simulado.AccessKey,
        ["Almacen:R2:SecretAccessKey"] = R2Simulado.SecretKey,
    };

    [Fact]
    public void Sin_variables_de_R2_usa_la_carpeta_local()
    {
        var log = new LogEnMemoria();
        var almacen = Almacenes.Crear(Configuracion(new() { ["Almacen:Ruta"] = "almacen" }), new Entorno("Development"), log);
        Assert.IsType<AlmacenLocal>(almacen);
        Assert.Empty(log.Mensajes);

        // Fuera de desarrollo avisa: el disco de Render es efímero
        Almacenes.Crear(Configuracion(new()), new Entorno("Production"), log);
        Assert.Contains(log.Mensajes, m => m.Contains("R2"));
    }

    [Fact]
    public void Con_las_variables_de_R2_usa_R2_y_el_log_no_muestra_las_credenciales()
    {
        var log = new LogEnMemoria();
        var almacen = Almacenes.Crear(Configuracion(VariablesR2()), new Entorno("Production"), log, new R2Simulado().Fabrica());
        Assert.IsType<AlmacenR2>(almacen);
        var texto = string.Join("\n", log.Mensajes);
        Assert.Contains(R2Simulado.BucketPrueba, texto);
        Assert.DoesNotContain(R2Simulado.SecretKey, texto);
        Assert.DoesNotContain(R2Simulado.AccessKey, texto);
    }

    [Fact]
    public void Con_variables_de_R2_incompletas_o_invalidas_no_arranca_y_dice_cuales_sin_sus_valores()
    {
        var incompletas = VariablesR2();
        incompletas.Remove("Almacen:R2:SecretAccessKey");
        incompletas["Almacen:R2:Bucket"] = "";
        var e = Assert.Throws<InvalidOperationException>(() =>
            Almacenes.Crear(Configuracion(incompletas), new Entorno("Production"), new LogEnMemoria()));
        Assert.Contains("Almacen__R2__SecretAccessKey", e.Message);
        Assert.Contains("Almacen__R2__Bucket", e.Message);
        Assert.DoesNotContain(R2Simulado.AccessKey, e.Message);
        Assert.DoesNotContain(R2Simulado.Cuenta, e.Message);

        var cuentaMala = VariablesR2();
        cuentaMala["Almacen:R2:CuentaId"] = "evil.example.com/x";
        e = Assert.Throws<InvalidOperationException>(() =>
            Almacenes.Crear(Configuracion(cuentaMala), new Entorno("Production"), new LogEnMemoria()));
        Assert.Contains("Almacen__R2__CuentaId", e.Message);
        Assert.Contains("parece una URL", e.Message);
        Assert.DoesNotContain("evil", e.Message);
        Assert.DoesNotContain(R2Simulado.SecretKey, e.Message);

        cuentaMala["Almacen:R2:CuentaId"] = R2Simulado.Cuenta[..31];
        e = Assert.Throws<InvalidOperationException>(() =>
            Almacenes.Crear(Configuracion(cuentaMala), new Entorno("Production"), new LogEnMemoria()));
        Assert.Contains("tiene 31 caracteres", e.Message);
        Assert.DoesNotContain(R2Simulado.Cuenta[..31], e.Message);
    }

    [Fact]
    public async Task La_cuenta_en_mayusculas_o_con_espacios_alrededor_se_acepta()
    {
        var r2 = new R2Simulado();
        var o = R2Simulado.Opciones();
        o.CuentaId = $"  {R2Simulado.Cuenta.ToUpperInvariant()} ";
        Assert.Empty(o.Errores());
        using var almacen = AlmacenR2.Crear(o, r2.Fabrica());
        await almacen.GuardarAsync(Clave(), [1]);
        Assert.StartsWith($"https://{R2Simulado.Cuenta}.r2.cloudflarestorage.com/", r2.Peticiones.Single().Url.ToString());
    }

    private sealed class Entorno(string nombre) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = nombre;
        public string ApplicationName { get; set; } = "Consultorio.Api";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class LogEnMemoria : ILogger
    {
        public List<string> Mensajes { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Mensajes.Add(formatter(state, exception));
    }
}
