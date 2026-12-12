using System.Net;
using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Consultorio.Tests.Integracion;

namespace Consultorio.Tests.Http;

/// <summary>FAC-05 Caja por HTTP (Fase 9B), con la API dentro de la transacción de la prueba.</summary>
public sealed class CajaHttpTests
{
    private const string Contrasena = "Correcta123";

    /// <summary>Usuario con esos permisos, asignado solo a <paramref name="sucursal"/> (el login entra en ella).</summary>
    private static async Task<(HttpClient Cliente, string Token, int Usuario)> EntrarAsync(DbPrueba db, ApiFactory api,
        int sucursal, params (string Pantalla, string Accion)[] permisos)
    {
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, permisos);
        var nombre = DbPrueba.NombreUnico();
        var usuario = await db.CrearUsuarioAsync(nombre, Contrasena, rol, debeCambiarContrasena: false, sucursal);
        var cliente = api.CreateClient();
        return (cliente, await cliente.TokenAsync(nombre, Contrasena), usuario);
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage r)
    {
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return (await r.JsonAsync()).GetProperty("data");
    }

    private static readonly (string, string)[] Todos =
    [
        ("FAC-05", "VER"), ("FAC-05", "CREAR"), ("FAC-05", "EDITAR"), ("FAC-05", "ANULAR"), ("FAC-05", "IMPRIMIR")
    ];

    [Fact]
    public async Task FAC_05_abre_registra_salida_la_anula_imprime_el_corte_parcial_y_cierra()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        await Fac.FijarParametroAsync(db, "CAJA_OBLIGATORIA", "NO");
        var (suc, serv) = await Caja.SucursalAsync(db);
        var (cliente, token, usuario) = await EntrarAsync(db, api, suc, Todos);

        Assert.Equal(JsonValueKind.Null, (await DataAsync(await cliente.GetConTokenAsync("/api/fac/caja/actual", token))).ValueKind);
        var opciones = await DataAsync(await cliente.GetConTokenAsync("/api/fac/caja/opciones", token));
        Assert.All(opciones.GetProperty("categorias").EnumerateArray(), c => Assert.False(c.GetProperty("esSistema").GetBoolean()));

        // Abrir: 422 si el fondo no es válido
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cliente.EnviarAsync(HttpMethod.Post, "/api/fac/caja", token,
            new { montoApertura = -1m })).StatusCode);
        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/fac/caja", token, new { montoApertura = 100m });
        var caja = await DataAsync(r);
        Assert.Equal("Caja abierta.", (await r.JsonAsync()).GetProperty("message").GetString());
        var id = caja.GetProperty("cajaSesionId").GetInt32();
        Assert.Equal("ABIERTA", caja.GetProperty("estado").GetString());
        Assert.Equal(id, (await DataAsync(await cliente.GetConTokenAsync("/api/fac/caja/actual", token)))
            .GetProperty("cajaSesionId").GetInt32());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cliente.EnviarAsync(HttpMethod.Post, "/api/fac/caja", token,
            new { montoApertura = 0m })).StatusCode);

        await Caja.EmitirAsync(db, suc, serv, usuario, efectivo: 50m);

        // Salida: concepto obligatorio (400), no deja el esperado en negativo (422)
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.EnviarAsync(HttpMethod.Post, "/api/fac/caja/salidas", token,
            new { monto = 10m, concepto = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cliente.EnviarAsync(HttpMethod.Post, "/api/fac/caja/salidas", token,
            new { monto = 151m, concepto = "Pago de agua" })).StatusCode);
        var d = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/fac/caja/salidas", token,
            new { monto = 30m, concepto = "Pago de agua" }));
        Assert.Equal(120m, d.GetProperty("efectivo").GetProperty("esperado").GetDecimal());
        var salida = d.GetProperty("salidas")[0].GetProperty("cajaSalidaId").GetInt32();

        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.EnviarAsync(HttpMethod.Post,
            $"/api/fac/caja/salidas/{salida}/anular", token, new { motivo = "" })).StatusCode);
        d = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/fac/caja/salidas/{salida}/anular", token,
            new { motivo = "Se registró dos veces" }));
        Assert.Equal(150m, d.GetProperty("efectivo").GetProperty("esperado").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.EnviarAsync(HttpMethod.Post,
            "/api/fac/caja/salidas/2147483647/anular", token, new { motivo = "x" })).StatusCode);

        // Corte parcial (abierta)
        var hoja = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/fac/caja/{id}/impresion", token, new { }));
        Assert.True(hoja.GetProperty("corteParcial").GetBoolean());

        // Historial y detalle; filtros no válidos
        var lista = await DataAsync(await cliente.GetConTokenAsync("/api/fac/caja?estado=ABIERTA", token));
        Assert.Contains(lista.GetProperty("items").EnumerateArray(), x => x.GetProperty("cajaSesionId").GetInt32() == id);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetConTokenAsync("/api/fac/caja?estado=OTRA", token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await cliente.GetConTokenAsync("/api/fac/caja?desde=2026-02-01&hasta=2026-01-01", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetConTokenAsync("/api/fac/caja/2147483647", token)).StatusCode);

        // Cerrar: con diferencia exige observación
        var efectivo = await Caja.FormaAsync(db, true);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cliente.EnviarAsync(HttpMethod.Post, $"/api/fac/caja/{id}/cerrar",
            token, new { contado = new[] { new { formaPagoId = efectivo, monto = 140m } } })).StatusCode);
        r = await cliente.EnviarAsync(HttpMethod.Post, $"/api/fac/caja/{id}/cerrar", token,
            new { contado = new[] { new { formaPagoId = efectivo, monto = 140m } }, observacion = "Faltan 10" });
        d = await DataAsync(r);
        Assert.Equal("Caja cerrada.", (await r.JsonAsync()).GetProperty("message").GetString());
        Assert.Equal("CERRADA", d.GetProperty("estado").GetString());
        Assert.Equal(-10m, d.GetProperty("formas")[0].GetProperty("diferencia").GetDecimal());
        hoja = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/fac/caja/{id}/impresion", token, new { }));
        Assert.False(hoja.GetProperty("corteParcial").GetBoolean());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cliente.EnviarAsync(HttpMethod.Post, $"/api/fac/caja/{id}/cerrar",
            token, new { contado = new[] { new { formaPagoId = efectivo, monto = 150m } } })).StatusCode);
    }

    [Fact]
    public async Task FAC_05_cada_accion_pide_su_permiso_y_la_caja_ajena_no_se_ve()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (suc, _) = await Caja.SucursalAsync(db);
        var (_, _, dueno) = await EntrarAsync(db, api, suc, Todos);
        var id = await Caja.AbrirAsync(db, suc, dueno);
        var salida = await Caja.SalidaAsync(db, suc, dueno, 10m);

        // Solo VER: consulta lo suyo, no opera
        var (ver, tokenVer, _) = await EntrarAsync(db, api, suc, ("FAC-05", "VER"));
        Assert.Equal(HttpStatusCode.OK, (await ver.GetConTokenAsync("/api/fac/caja", tokenVer)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ver.GetConTokenAsync("/api/fac/caja/actual", tokenVer)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ver.EnviarAsync(HttpMethod.Post, "/api/fac/caja", tokenVer,
            new { montoApertura = 0m })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ver.EnviarAsync(HttpMethod.Post, "/api/fac/caja/salidas", tokenVer,
            new { monto = 1m, concepto = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ver.EnviarAsync(HttpMethod.Post, $"/api/fac/caja/salidas/{salida}/anular",
            tokenVer, new { motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ver.EnviarAsync(HttpMethod.Post, $"/api/fac/caja/{id}/cerrar", tokenVer,
            new { contado = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ver.EnviarAsync(HttpMethod.Post, $"/api/fac/caja/{id}/impresion", tokenVer,
            new { })).StatusCode);
        // La caja de otro (no administrador): 403
        Assert.Equal(HttpStatusCode.Forbidden, (await ver.GetConTokenAsync($"/api/fac/caja/{id}", tokenVer)).StatusCode);
        Assert.DoesNotContain((await DataAsync(await ver.GetConTokenAsync("/api/fac/caja", tokenVer))).GetProperty("items")
            .EnumerateArray(), x => x.GetProperty("cajaSesionId").GetInt32() == id);

        // Otro usuario con todos los permisos: no anula ni cierra la caja ajena (403); sin caja propia, no registra salidas (422)
        var (otro, tokenOtro, _) = await EntrarAsync(db, api, suc, Todos);
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.EnviarAsync(HttpMethod.Post, $"/api/fac/caja/salidas/{salida}/anular",
            tokenOtro, new { motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.EnviarAsync(HttpMethod.Post, $"/api/fac/caja/{id}/cerrar", tokenOtro,
            new { contado = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await otro.EnviarAsync(HttpMethod.Post, "/api/fac/caja/salidas",
            tokenOtro, new { monto = 1m, concepto = "x" })).StatusCode);

        // Sin FAC-05: nada
        var (sin, tokenSin, _) = await EntrarAsync(db, api, suc, ("FAC-03", "VER"));
        Assert.Equal(HttpStatusCode.Forbidden, (await sin.GetConTokenAsync("/api/fac/caja", tokenSin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sin.GetConTokenAsync("/api/fac/caja/actual", tokenSin)).StatusCode);
    }

    [Fact]
    public async Task FAC_04_avisa_la_devolucion_antes_y_el_mensaje_de_la_anulacion_dice_que_paso_con_el_efectivo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (suc, serv) = await Caja.SucursalAsync(db);
        var (cliente, token, usuario) = await EntrarAsync(db, api, suc, ("FAC-04", "VER"), ("FAC-04", "ANULAR"));
        await Caja.AbrirAsync(db, suc, usuario, 0m);
        var doc = await Caja.EmitirAsync(db, suc, serv, usuario, efectivo: 25m);

        var detalle = await DataAsync(await cliente.GetConTokenAsync($"/api/fac/documentos/{doc}", token));
        Assert.Equal("CAJA_ABIERTA", detalle.GetProperty("devolucion").GetProperty("modo").GetString());

        var r = await cliente.EnviarAsync(HttpMethod.Post, $"/api/fac/documentos/{doc}/anular", token, new { motivo = "Error" });
        await DataAsync(r);
        Assert.EndsWith(" El efectivo (L 25.00) se descontó de la caja abierta del documento.",
            (await r.JsonAsync()).GetProperty("message").GetString());
    }
}
