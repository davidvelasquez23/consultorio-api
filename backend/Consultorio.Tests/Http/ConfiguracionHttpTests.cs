using System.Net;
using System.Net.Http.Headers;
using Consultorio.Api.Auth;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Services;
using Consultorio.Tests.Infraestructura;
using Consultorio.Tests.Integracion;
using Consultorio.Tests.Unitarias;

namespace Consultorio.Tests.Http;

/// <summary>CFG-01 a CFG-04 por HTTP, con la API dentro de la transacción de la prueba.</summary>
public sealed class ConfiguracionHttpTests
{
    private const string Contrasena = "Correcta123";

    private static async Task<(HttpClient Cliente, string Token)> AdminAsync(DbPrueba db, ApiFactory api)
    {
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, Contrasena, await db.RolAdministradorAsync(), debeCambiarContrasena: false);
        var cliente = api.CreateClient();
        return (cliente, await cliente.TokenAsync(usuario, Contrasena));
    }

    private static Task<HttpResponseMessage> SubirLogoAsync(HttpClient cliente, string token, string tipo, byte[] bytes,
        string nombre = "logo.png", string contentType = "image/png")
    {
        var contenido = new MultipartFormDataContent();
        var archivo = new ByteArrayContent(bytes);
        archivo.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        contenido.Add(archivo, "archivo", nombre);
        var m = new HttpRequestMessage(HttpMethod.Put, $"/api/cfg/consultorio/logos/{tipo}") { Content = contenido };
        m.Headers.Authorization = new("Bearer", token);
        return cliente.SendAsync(m);
    }

    private static async Task<string?> MensajeAsync(HttpResponseMessage r) =>
        (await r.JsonAsync()).GetProperty("message").GetString();

    // ---------- CFG-01: logos ----------

    [Fact]
    public async Task Logo_PNG_se_guarda_y_el_de_login_sale_en_consultorio_publico()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await AdminAsync(db, api);

        var r = await SubirLogoAsync(cliente, token, "login", ImagenesTests.Png);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.StartsWith("data:image/png;base64,",
            (await r.JsonAsync()).GetProperty("data").GetProperty("logoLogin").GetString());
        var publico = (await (await cliente.GetAsync("/api/sistema/consultorio-publico")).JsonAsync()).GetProperty("data");
        Assert.StartsWith("data:image/png;base64,", publico.GetProperty("logo").GetString());
    }

    [Fact]
    public async Task Logo_JPEG_de_factura_se_reconoce_aunque_venga_con_otra_extension()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await AdminAsync(db, api);

        var r = await SubirLogoAsync(cliente, token, "factura", ImagenesTests.Jpeg, "logo.png", "image/png");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("image/jpeg", await db.ScalarAsync<string>("SELECT logo_factura_tipo_mime FROM cfg.consultorio"));
    }

    [Fact]
    public async Task Un_archivo_que_no_es_PNG_ni_JPEG_se_rechaza_aunque_diga_png()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await AdminAsync(db, api);

        var r = await SubirLogoAsync(cliente, token, "login", "<svg onload=alert(1)>"u8.ToArray());

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal(Imagenes.MsgTipoInvalido, await MensajeAsync(r));
    }

    [Fact]
    public async Task Un_logo_de_mas_de_512_KB_se_rechaza()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await AdminAsync(db, api);
        var grande = new byte[Imagenes.TamanoMaximo + 1];
        ImagenesTests.Png.CopyTo(grande, 0);

        var r = await SubirLogoAsync(cliente, token, "login", grande);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal(Imagenes.MsgDemasiadoGrande, await MensajeAsync(r));
    }

    [Fact]
    public async Task Quitar_el_logo_lo_deja_vacio()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await AdminAsync(db, api);
        await SubirLogoAsync(cliente, token, "factura", ImagenesTests.Png);

        var r = await cliente.EnviarAsync(HttpMethod.Delete, "/api/cfg/consultorio/logos/factura", token);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.True(await db.ScalarAsync<bool>("SELECT logo_factura IS NULL AND logo_factura_tipo_mime IS NULL FROM cfg.consultorio"));
    }

    // ---------- CFG-01: colores ----------

    [Fact]
    public async Task Colores_se_guardan_en_mayusculas_se_restauran_y_salen_en_el_login()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await AdminAsync(db, api);
        const string ContarColores =
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'CFG-01' AND detalle->>'cambio' = 'COLORES'";
        var antes = await db.ScalarAsync<long>(ContarColores); // la bitácora real ya puede tener cambios de colores

        var guardar = await cliente.EnviarAsync(HttpMethod.Put, "/api/cfg/consultorio/colores", token,
            new { colorPrimario = "#123abc", colorSecundario = "#fedcba" });
        Assert.Equal(HttpStatusCode.OK, guardar.StatusCode);
        var publico = (await (await cliente.GetAsync("/api/sistema/consultorio-publico")).JsonAsync()).GetProperty("data");
        Assert.Equal("#123ABC", publico.GetProperty("colorPrimario").GetString());
        Assert.Equal("#FEDCBA", publico.GetProperty("colorSecundario").GetString());

        var restaurar = await cliente.EnviarAsync(HttpMethod.Post, "/api/cfg/consultorio/colores/restaurar", token);
        var data = (await restaurar.JsonAsync()).GetProperty("data");
        Assert.Equal(ConsultorioService.ColorPrimarioPredeterminado, data.GetProperty("colorPrimario").GetString());
        Assert.Equal(ConsultorioService.ColorSecundarioPredeterminado, data.GetProperty("colorSecundario").GetString());
        Assert.Equal(antes + 2, await db.ScalarAsync<long>(ContarColores));
    }

    [Fact]
    public async Task Color_mal_formado_da_400_con_el_mensaje()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await AdminAsync(db, api);

        var r = await cliente.EnviarAsync(HttpMethod.Put, "/api/cfg/consultorio/colores", token,
            new { colorPrimario = "azul", colorSecundario = "#2A9D8F" });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("El color primario debe tener el formato #RRGGBB.",
            (await r.JsonAsync()).GetProperty("errors").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Con_solo_VER_en_CFG_01_se_consulta_pero_no_se_cambian_colores_ni_logos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, ("CFG-01", "VER"));
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, Contrasena, rol, debeCambiarContrasena: false);
        await using var api = new ApiFactory(db);
        var cliente = api.CreateClient();
        var token = await cliente.TokenAsync(usuario, Contrasena);

        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/cfg/consultorio", token)).StatusCode);
        var colores = await cliente.EnviarAsync(HttpMethod.Put, "/api/cfg/consultorio/colores", token,
            new { colorPrimario = "#000000", colorSecundario = "#FFFFFF" });
        Assert.Equal(HttpStatusCode.Forbidden, colores.StatusCode);
        Assert.Equal(Seguridad.MsgSinPermiso, await MensajeAsync(colores));
        Assert.Equal(HttpStatusCode.Forbidden, (await SubirLogoAsync(cliente, token, "login", ImagenesTests.Png)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetConTokenAsync("/api/cfg/cai", token)).StatusCode);
    }

    [Fact]
    public async Task Datos_del_consultorio_se_editan_y_el_RTN_se_valida()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await AdminAsync(db, api);

        var malo = await cliente.EnviarAsync(HttpMethod.Put, "/api/cfg/consultorio", token,
            new { nombre = "Clínica", rtn = "0801-1990-123456" });
        Assert.Equal(HttpStatusCode.BadRequest, malo.StatusCode);

        var r = await cliente.EnviarAsync(HttpMethod.Put, "/api/cfg/consultorio", token, new
        {
            nombre = "Clínica San José", direccion = "Col. Centro", telefonos = "2222-0000 / 9999-0000",
            correo = "clinica@ejemplo.test", rtn = "08011990123456", leyendaFactura = "Gracias", leyendaRecibo = (string?)null
        });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var data = (await r.JsonAsync()).GetProperty("data");
        Assert.Equal("Clínica San José", data.GetProperty("nombre").GetString());
        Assert.Equal("08011990123456", data.GetProperty("rtn").GetString());
    }

    // ---------- CFG-02 ----------

    /// <summary>
    /// El CAI se registra en la sucursal de la sesión y lleva su establecimiento: el administrador entra en una
    /// sucursal de prueba (solo existe en la transacción), para no tocar Principal ni chocar con datos reales.
    /// Devuelve el token de esa sesión y el establecimiento.
    /// </summary>
    private static async Task<(string Token, string Est)> SesionEnSucursalDePruebaAsync(DbPrueba db, HttpClient cliente)
    {
        var est = ConfiguracionBaseTests.EstablecimientoPrueba();
        var sucursal = await db.SucursalConEstablecimientoAsync(est);
        var admin = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(admin, Contrasena, await db.RolAdministradorAsync(), debeCambiarContrasena: false);
        var token = await cliente.TokenAsync(admin, Contrasena, sucursal);
        var datos = (await (await cliente.GetConTokenAsync("/api/cfg/cai/sucursal", token)).JsonAsync()).GetProperty("data");
        Assert.Equal(est, datos.GetProperty("establecimiento").GetString());
        Assert.Equal(sucursal, datos.GetProperty("sucursalId").GetInt32());
        return (token, est);
    }

    [Fact]
    public async Task Registrar_un_CAI_devuelve_su_estado_con_las_alertas_de_los_parametros()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var cliente = api.CreateClient();
        var (token, est) = await SesionEnSucursalDePruebaAsync(db, cliente);
        var hoy = DateOnly.FromDateTime(await db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()"));

        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/cfg/cai", token, new
        {
            cai = ConfiguracionBaseTests.CaiAleatorio(), establecimiento = est, puntoEmision = "001", tipo = "01",
            rangoInicial = 1, rangoFinal = 40, fechaLimite = hoy.AddDays(10).ToString("yyyy-MM-dd")
        });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var cai = (await r.JsonAsync()).GetProperty("data");
        Assert.Equal(EstadoCai.PorAgotarse, cai.GetProperty("estado").GetString()); // 40 ≤ 50
        Assert.Equal(40, cai.GetProperty("numerosRestantes").GetInt32());
        Assert.Equal(10, cai.GetProperty("diasRestantes").GetInt32());
        Assert.Equal(2, cai.GetProperty("alertas").GetArrayLength());
        Assert.Equal($"{est}-001-01-00000001", cai.GetProperty("numeroDesde").GetString());
        Assert.True(cai.GetProperty("sePuedeCorregir").GetBoolean());
    }

    [Fact]
    public async Task Un_rango_que_se_cruza_da_422_con_el_mensaje_de_la_base()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var cliente = api.CreateClient();
        var (token, est) = await SesionEnSucursalDePruebaAsync(db, cliente);
        object Cuerpo(int inicial, int final) => new
        {
            cai = ConfiguracionBaseTests.CaiAleatorio(), establecimiento = est, puntoEmision = "001", tipo = "01",
            rangoInicial = inicial, rangoFinal = final, fechaLimite = "2099-12-31"
        };
        await cliente.EnviarAsync(HttpMethod.Post, "/api/cfg/cai", token, Cuerpo(1, 100));

        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/cfg/cai", token, Cuerpo(50, 150));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.StartsWith("El rango se cruza con el del CAI", await MensajeAsync(r));
    }

    // ---------- CFG-03 ----------

    [Fact]
    public async Task Tipos_de_documento_muestran_el_proximo_numero_y_el_recibo_no_baja()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await AdminAsync(db, api);

        var tipos = (await (await cliente.GetConTokenAsync("/api/cfg/tipos-documento", token)).JsonAsync()).GetProperty("data");
        var recibo = tipos.EnumerateArray().Single(t => t.GetProperty("codigo").GetString() == "RECIBO");
        var id = recibo.GetProperty("tipoDocumentoId").GetInt32();
        var siguiente = recibo.GetProperty("numeroSiguiente").GetInt32();
        Assert.Equal($"RI-{siguiente:000000}", recibo.GetProperty("proximoNumero").GetString());

        var sube = await cliente.EnviarAsync(HttpMethod.Put, $"/api/cfg/tipos-documento/{id}", token,
            new { nombre = "Recibo interno", numeroSiguiente = siguiente + 1 });
        Assert.Equal(HttpStatusCode.OK, sube.StatusCode);
        Assert.Equal($"RI-{siguiente + 1:000000}", (await sube.JsonAsync()).GetProperty("data").GetProperty("proximoNumero").GetString());

        var baja = await cliente.EnviarAsync(HttpMethod.Put, $"/api/cfg/tipos-documento/{id}", token,
            new { nombre = "Recibo interno", numeroSiguiente = siguiente });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, baja.StatusCode);
        Assert.StartsWith("El correlativo del recibo solo puede subir", await MensajeAsync(baja));
    }

    // ---------- CFG-04 ----------

    [Fact]
    public async Task Parametros_se_listan_por_grupo_y_un_valor_invalido_da_422()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await AdminAsync(db, api);

        var lista = (await (await cliente.GetConTokenAsync("/api/cfg/parametros", token)).JsonAsync()).GetProperty("data");
        Assert.Equal(11, lista.GetArrayLength()); // 9 de la Fase 2 + AGENDA_DIAS (V017) + FORMATO_FACTURA (V037)
        var formato = lista.EnumerateArray().Single(p => p.GetProperty("codigo").GetString() == "FORMATO_FACTURA");
        Assert.Equal(new[] { "MATRICIAL", "CARTA" }, formato.GetProperty("opciones").EnumerateArray().Select(o => o.GetString()));
        var dias = lista.EnumerateArray().Single(p => p.GetProperty("codigo").GetString() == "AGENDA_DIAS");
        Assert.True(dias.GetProperty("multiple").GetBoolean());
        var sinStock = lista.EnumerateArray().Single(p => p.GetProperty("codigo").GetString() == "FACTURAR_SIN_STOCK");
        Assert.Equal(["ADVERTIR", "BLOQUEAR"], sinStock.GetProperty("opciones").EnumerateArray().Select(o => o.GetString()));

        var malo = await cliente.EnviarAsync(HttpMethod.Put, "/api/cfg/parametros", token,
            new { parametros = new[] { new { codigo = "CITA_DURACION_MINUTOS", valor = "500" } } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, malo.StatusCode);
        Assert.Contains("entre 5 y 240", await MensajeAsync(malo));

        var bueno = await cliente.EnviarAsync(HttpMethod.Put, "/api/cfg/parametros", token,
            new { parametros = new[] { new { codigo = "CITA_DURACION_MINUTOS", valor = "45" } } });
        Assert.Equal(HttpStatusCode.OK, bueno.StatusCode);
        Assert.Equal("45", await db.ScalarAsync<string>("SELECT cfg.fn_parametro_valor('CITA_DURACION_MINUTOS')"));
    }
}
