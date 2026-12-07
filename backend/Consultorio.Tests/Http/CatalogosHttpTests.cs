using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Consultorio.Api.Infrastructure;
using Consultorio.Tests.Infraestructura;
using Consultorio.Tests.Unitarias;

namespace Consultorio.Tests.Http;

/// <summary>MNT-01 a MNT-08 y el médico ligado en SEG-02, por HTTP, con la API dentro de la transacción de la prueba.</summary>
public sealed class CatalogosHttpTests
{
    private const string Contrasena = "Correcta123";

    private static async Task<(HttpClient Cliente, string Token)> EntrarAsync(DbPrueba db, ApiFactory api, int rolId)
    {
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, Contrasena, rolId, debeCambiarContrasena: false);
        var cliente = api.CreateClient();
        return (cliente, await cliente.TokenAsync(usuario, Contrasena));
    }

    private static async Task<(HttpClient Cliente, string Token)> AdminAsync(DbPrueba db, ApiFactory api) =>
        await EntrarAsync(db, api, await db.RolAdministradorAsync());

    private static async Task<(HttpClient Cliente, string Token)> ConPermisosAsync(DbPrueba db, ApiFactory api,
        params (string, string)[] permisos)
    {
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, permisos);
        return await EntrarAsync(db, api, rol);
    }

    private static string Nombre(string prefijo) => "[PRUEBA] " + DbPrueba.NombreUnico(prefijo);

    private static async Task<JsonElement> DataAsync(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.JsonAsync()).GetProperty("data");
    }

    // ---------- Permisos ----------

    [Fact]
    public async Task Desactivar_exige_EDITAR_y_con_solo_VER_no_se_crea()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (admin, tokenAdmin) = await AdminAsync(db, api);
        var proveedor = await DataAsync(await admin.EnviarAsync(HttpMethod.Post, "/api/cat/proveedores", tokenAdmin,
            new { nombre = Nombre("prov") }));
        var id = proveedor.GetProperty("proveedorId").GetInt32();

        var (cliente, token) = await ConPermisosAsync(db, api, ("MNT-08", "VER"), ("MNT-08", "CREAR"));
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/cat/proveedores", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await cliente.EnviarAsync(HttpMethod.Put, $"/api/cat/proveedores/{id}/estado", token, new { activo = false })).StatusCode);

        var (soloVer, tokenVer) = await ConPermisosAsync(db, api, ("MNT-08", "VER"));
        Assert.Equal(HttpStatusCode.Forbidden,
            (await soloVer.EnviarAsync(HttpMethod.Post, "/api/cat/proveedores", tokenVer, new { nombre = Nombre("prov") })).StatusCode);

        var (editor, tokenEditor) = await ConPermisosAsync(db, api, ("MNT-08", "VER"), ("MNT-08", "EDITAR"));
        var desactivado = await DataAsync(await editor.EnviarAsync(HttpMethod.Put, $"/api/cat/proveedores/{id}/estado", tokenEditor,
            new { activo = false }));
        Assert.False(desactivado.GetProperty("activo").GetBoolean());
    }

    [Fact]
    public async Task Los_formularios_de_servicios_y_articulos_traen_sus_opciones_sin_exigir_otros_mantenimientos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await ConPermisosAsync(db, api, ("MNT-02", "VER"), ("MNT-03", "VER"));

        var servicios = await DataAsync(await cliente.GetConTokenAsync("/api/cat/servicios/opciones", token));
        Assert.Equal(3, servicios.GetProperty("impuestos").GetArrayLength());
        var articulos = await DataAsync(await cliente.GetConTokenAsync("/api/cat/articulos/opciones", token));
        Assert.Equal(3, articulos.GetProperty("impuestos").GetArrayLength());
        Assert.Equal(JsonValueKind.Array, articulos.GetProperty("categorias").ValueKind);

        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetConTokenAsync("/api/cat/impuestos", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetConTokenAsync("/api/cat/categorias-articulo", token)).StatusCode);
    }

    // ---------- Listados con tope ----------

    [Fact]
    public async Task El_listado_tiene_tope_de_200_y_avisa_que_esta_truncado()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var prefijo = "[PRUEBA] tope " + Guid.NewGuid().ToString("N")[..8];
        await db.ExecuteAsync(
            "INSERT INTO cat.proveedor (nombre) SELECT @prefijo || ' ' || g FROM generate_series(1, 201) g", new { prefijo });
        await using var api = new ApiFactory(db);
        var (cliente, token) = await AdminAsync(db, api);

        var listado = await DataAsync(await cliente.GetConTokenAsync(
            $"/api/cat/proveedores?texto={Uri.EscapeDataString(prefijo)}", token));

        Assert.Equal(200, listado.GetProperty("items").GetArrayLength());
        Assert.Equal(201, listado.GetProperty("totalFilas").GetInt64());
        Assert.Equal(200, listado.GetProperty("limite").GetInt32());
        Assert.True(listado.GetProperty("truncado").GetBoolean());
        Assert.False(listado.GetProperty("items")[0].TryGetProperty("totalFilas", out _));
    }

    // ---------- Flujo completo de un catálogo ----------

    [Fact]
    public async Task Articulo_se_crea_edita_busca_por_codigo_y_su_categoria_no_se_desactiva_mientras_este_activo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await AdminAsync(db, api);

        var categoria = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/cat/categorias-articulo", token,
            new { nombre = Nombre("cat") }));
        var categoriaId = categoria.GetProperty("categoriaArticuloId").GetInt32();
        var impuestoId = (await DataAsync(await cliente.GetConTokenAsync("/api/cat/impuestos", token)))[1].GetProperty("impuestoId").GetInt32();
        var codigo = "X" + Guid.NewGuid().ToString("N")[..9];

        var articulo = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/cat/articulos", token, new
        {
            codigo, nombre = Nombre("art"), presentacion = "Frasco 120 ml", categoriaArticuloId = categoriaId, impuestoId,
            precio = 85.50m, costoPromedio = 40.25m, controlaInventario = true, existenciaMinima = 3
        }));
        var id = articulo.GetProperty("articuloId").GetInt32();
        Assert.Equal("Frasco 120 ml", articulo.GetProperty("presentacion").GetString());
        Assert.Equal(85.50m, articulo.GetProperty("precio").GetDecimal());
        Assert.False(articulo.GetProperty("tieneMovimientos").GetBoolean());

        var busqueda = await DataAsync(await cliente.GetConTokenAsync($"/api/cat/articulos?texto={codigo.ToLowerInvariant()}", token));
        Assert.Equal(id, busqueda.GetProperty("items")[0].GetProperty("articuloId").GetInt32());

        var r = await cliente.EnviarAsync(HttpMethod.Put, $"/api/cat/categorias-articulo/{categoriaId}/estado", token, new { activo = false });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("51207", (await r.JsonAsync()).GetProperty("data").GetProperty("codigo").GetString());
    }

    [Fact]
    public async Task Validaciones_de_formato_responden_400_con_los_errores()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await AdminAsync(db, api);

        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/cat/proveedores", token, new { nombre = "", rtn = "0801-1990" });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var errores = (await r.JsonAsync()).GetProperty("errors").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("El nombre es obligatorio.", errores);
        Assert.Contains("El RTN debe tener 14 dígitos, sin guiones.", errores);
    }

    [Fact]
    public async Task Impuesto_se_edita_con_mensaje_de_documentos_nuevos_y_el_exento_rechaza_porcentaje()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await AdminAsync(db, api);
        var impuestos = await DataAsync(await cliente.GetConTokenAsync("/api/cat/impuestos", token));
        var exento = impuestos[0];
        Assert.Equal("EXENTO", exento.GetProperty("codigo").GetString());

        var r = await cliente.EnviarAsync(HttpMethod.Put, $"/api/cat/impuestos/{exento.GetProperty("impuestoId").GetInt32()}", token,
            new { nombre = "Exento", porcentaje = 15 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);

        var isv = impuestos[1];
        var ok = await cliente.EnviarAsync(HttpMethod.Put, $"/api/cat/impuestos/{isv.GetProperty("impuestoId").GetInt32()}", token,
            new { nombre = "ISV 15 %", porcentaje = 15 });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Contains("documentos nuevos", (await ok.JsonAsync()).GetProperty("message").GetString());
    }

    // ---------- MNT-01: firma y sello ----------

    private static Task<HttpResponseMessage> SubirImagenAsync(HttpClient cliente, string token, int medicoId, string tipo,
        byte[] bytes, string contentType = "image/png")
    {
        var contenido = new MultipartFormDataContent();
        var archivo = new ByteArrayContent(bytes);
        archivo.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        contenido.Add(archivo, "archivo", "imagen.png");
        var m = new HttpRequestMessage(HttpMethod.Put, $"/api/cat/medicos/{medicoId}/imagenes/{tipo}") { Content = contenido };
        m.Headers.Authorization = new("Bearer", token);
        return cliente.SendAsync(m);
    }

    [Fact]
    public async Task Firma_y_sello_se_validan_por_sus_bytes_y_salen_en_el_detalle()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await AdminAsync(db, api);
        var medico = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/cat/medicos", token,
            new { titulo = "Dr.", nombre = Nombre("med"), especialidad = "Medicina general" }));
        var id = medico.GetProperty("medicoId").GetInt32();
        Assert.StartsWith("Dr. ", medico.GetProperty("nombreMostrar").GetString());

        var falsa = await SubirImagenAsync(cliente, token, id, "firma", "<svg onload=alert(1)>"u8.ToArray());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, falsa.StatusCode);
        Assert.Equal(Imagenes.MsgTipoInvalido, (await falsa.JsonAsync()).GetProperty("message").GetString());

        var grande = new byte[Imagenes.TamanoMaximo + 1];
        ImagenesTests.Png.CopyTo(grande, 0);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await SubirImagenAsync(cliente, token, id, "sello", grande)).StatusCode);

        var conFirma = await DataAsync(await SubirImagenAsync(cliente, token, id, "firma", ImagenesTests.Jpeg));
        Assert.StartsWith("data:image/jpeg;base64,", conFirma.GetProperty("firma").GetString());
        Assert.True(conFirma.GetProperty("tieneFirma").GetBoolean());

        // El listado no trae las imágenes
        var listado = await DataAsync(await cliente.GetConTokenAsync($"/api/cat/medicos?texto={Uri.EscapeDataString(medico.GetProperty("nombre").GetString()!)}", token));
        Assert.Equal(JsonValueKind.Null, listado.GetProperty("items")[0].GetProperty("firma").ValueKind);

        var sinFirma = await DataAsync(await cliente.EnviarAsync(HttpMethod.Delete, $"/api/cat/medicos/{id}/imagenes/firma", token));
        Assert.False(sinFirma.GetProperty("tieneFirma").GetBoolean());
    }

    // ---------- SEG-02: ligar a un médico ----------

    [Fact]
    public async Task Usuario_se_crea_ligado_a_un_medico_y_si_el_medico_esta_inactivo_no_se_crea_nada()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await AdminAsync(db, api);
        var rol = await db.ScalarAsync<int>("SELECT rol_id FROM seg.rol WHERE nombre = 'Médico'");
        var activo = await db.ScalarAsync<int>("SELECT cat.fn_medico_crear(NULL, @n, NULL, NULL, NULL, NULL, NULL)", new { n = Nombre("med") });
        var inactivo = await db.ScalarAsync<int>("SELECT cat.fn_medico_crear(NULL, @n, NULL, NULL, NULL, NULL, NULL)", new { n = Nombre("med") });
        await db.ExecuteAsync("SELECT cat.fn_medico_cambiar_estado(@inactivo, false, NULL, NULL)", new { inactivo });

        var ligables = await DataAsync(await cliente.GetConTokenAsync("/api/seg/usuarios/medicos-ligables", token));
        var ids = ligables.EnumerateArray().Select(m => m.GetProperty("medicoId").GetInt32()).ToList();
        Assert.Contains(activo, ids);
        Assert.DoesNotContain(inactivo, ids);

        var fallido = DbPrueba.NombreUnico();
        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/seg/usuarios", token,
            new { nombreUsuario = fallido, nombreCompleto = "Prueba", rolId = rol, medicoId = inactivo, sucursalIds = new[] { await db.SucursalPrincipalAsync() } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("51011", (await r.JsonAsync()).GetProperty("data").GetProperty("codigo").GetString());
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM seg.usuario WHERE nombre_usuario = @fallido", new { fallido }));

        var creado = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/seg/usuarios", token,
            new { nombreUsuario = DbPrueba.NombreUnico(), nombreCompleto = "Prueba", rolId = rol, medicoId = activo, sucursalIds = new[] { await db.SucursalPrincipalAsync() } }));
        var usuarioId = creado.GetProperty("usuarioId").GetInt32();
        var usuario = await DataAsync(await cliente.GetConTokenAsync($"/api/seg/usuarios/{usuarioId}", token));
        Assert.Equal(activo, usuario.GetProperty("medicoId").GetInt32());

        // Editar sin médico lo desliga
        var editado = await DataAsync(await cliente.EnviarAsync(HttpMethod.Put, $"/api/seg/usuarios/{usuarioId}", token,
            new { nombreCompleto = "Prueba", rolId = rol, medicoId = (int?)null, sucursalIds = new[] { await db.SucursalPrincipalAsync() } }));
        Assert.Equal(JsonValueKind.Null, editado.GetProperty("medicoId").ValueKind);
    }
}
