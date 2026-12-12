using System.Net;
using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Consultorio.Tests.Integracion;

namespace Consultorio.Tests.Http;

/// <summary>FAC-03, FAC-04 y CLI-05 con facturas por HTTP (Fase 6B), con la API dentro de la transacción de la prueba.</summary>
public sealed class FacturacionConsultaHttpTests
{
    private const string Contrasena = "Correcta123";

    /// <summary>Usuario con esos permisos, asignado solo a <paramref name="sucursal"/> (el login entra en ella).</summary>
    private static async Task<(HttpClient Cliente, string Token, int Rol)> EntrarAsync(DbPrueba db, ApiFactory api, int sucursal,
        params (string Pantalla, string Accion)[] permisos)
    {
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, permisos);
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, Contrasena, rol, debeCambiarContrasena: false, sucursal);
        var cliente = api.CreateClient();
        return (cliente, await cliente.TokenAsync(usuario, Contrasena), rol);
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage r)
    {
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return (await r.JsonAsync()).GetProperty("data");
    }

    [Fact]
    public async Task FAC_03_lista_la_sucursal_activa_muestra_el_detalle_y_reimprime_como_copia_con_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        var s = await Fac.ServicioAsync(db, 1500m);
        var id = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)), 1500m);
        await Fac.EmitirAsync(db, otra, "RECIBO", Fac.Json(Fac.S(s)), 1500m);
        var numero = await db.ScalarAsync<string>("SELECT numero_documento FROM fac.documento WHERE documento_id = @id", new { id });
        var (cliente, token, _) = await EntrarAsync(db, api, suc, ("FAC-03", "VER"), ("FAC-03", "IMPRIMIR"));

        var lista = await DataAsync(await cliente.GetConTokenAsync($"/api/fac/documentos?numero={Uri.EscapeDataString(numero)}", token));
        var item = Assert.Single(lista.GetProperty("items").EnumerateArray());
        Assert.Equal((id, "FACTURA", "VIGENTE", 1500m), (item.GetProperty("documentoId").GetInt32(), item.GetProperty("tipo").GetString(),
            item.GetProperty("estado").GetString(), item.GetProperty("total").GetDecimal()));
        Assert.Equal(200, lista.GetProperty("limite").GetInt32());

        // Solo la sucursal activa: el recibo de la otra no aparece y su detalle no existe aquí
        var idOtra = await db.ScalarAsync<int>("SELECT max(documento_id) FROM fac.documento WHERE sucursal_id = @otra", new { otra });
        var recibos = (await DataAsync(await cliente.GetConTokenAsync("/api/fac/documentos?tipo=recibo", token)))
            .GetProperty("items").EnumerateArray().ToList();
        Assert.All(recibos, x => Assert.Equal("RECIBO", x.GetProperty("tipo").GetString()));
        Assert.DoesNotContain(recibos, x => x.GetProperty("documentoId").GetInt32() == idOtra);
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetConTokenAsync($"/api/fac/documentos/{idOtra}", token)).StatusCode);

        // Filtros no válidos
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetConTokenAsync("/api/fac/documentos?estado=PAGADO", token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetConTokenAsync("/api/fac/documentos?tipo=NOTA", token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await cliente.GetConTokenAsync("/api/fac/documentos?desde=2026-02-01&hasta=2026-01-01", token)).StatusCode);

        var detalle = await DataAsync(await cliente.GetConTokenAsync($"/api/fac/documentos/{id}", token));
        Assert.Equal(1500m, detalle.GetProperty("efectivo").GetDecimal());

        var hoja = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/fac/documentos/{id}/reimpresion", token,
            new { formato = "CARTA" }));
        Assert.Equal("CARTA", hoja.GetProperty("formato").GetString());
        Assert.Equal("UN MIL QUINIENTOS LEMPIRAS CON 00/100", hoja.GetProperty("totales").GetProperty("totalEnLetras").GetString());
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'FAC-03' AND accion = 'IMPRIMIR' AND entidad_id = @id", new { id }));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cliente.EnviarAsync(HttpMethod.Post,
            $"/api/fac/documentos/{id}/reimpresion", token, new { formato = "PDF" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.EnviarAsync(HttpMethod.Post,
            $"/api/fac/documentos/{id}/reimpresion", token, new { })).StatusCode);

        // Solo VER: consulta, pero no reimprime ni anula
        var (soloVer, tokenVer, _) = await EntrarAsync(db, api, suc, ("FAC-03", "VER"));
        Assert.Equal(HttpStatusCode.OK, (await soloVer.GetConTokenAsync($"/api/fac/documentos/{id}", tokenVer)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.EnviarAsync(HttpMethod.Post, $"/api/fac/documentos/{id}/reimpresion",
            tokenVer, new { formato = "MATRICIAL" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.EnviarAsync(HttpMethod.Post, $"/api/fac/documentos/{id}/anular",
            tokenVer, new { motivo = "x" })).StatusCode);

        // Sin FAC-03 ni FAC-04: nada
        var (sinFac, tokenSin, _) = await EntrarAsync(db, api, suc, ("INV-01", "VER"));
        Assert.Equal(HttpStatusCode.Forbidden, (await sinFac.GetConTokenAsync("/api/fac/documentos", tokenSin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinFac.GetConTokenAsync($"/api/fac/documentos/{id}", tokenSin)).StatusCode);
    }

    [Fact]
    public async Task FAC_04_anula_con_motivo_y_ANULAR_se_valida_sin_cache()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var suc = await db.CrearSucursalAsync();
        var s = await Fac.ServicioAsync(db, 50m);
        var a = await Fac.ArticuloAsync(db, precio: 10m, impuesto: "EXENTO", costo: 3m);
        await Fac.AjusteAsync(db, suc, a, 4);
        var id = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(s), Fac.A(a, 2)), 70m);
        var otro = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(s)), 50m);
        var (cliente, token, rol) = await EntrarAsync(db, api, suc, ("FAC-04", "VER"), ("FAC-04", "ANULAR"));

        // FAC-04 · VER también consulta (buscar el documento por número)
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/fac/documentos", token)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.EnviarAsync(HttpMethod.Post, $"/api/fac/documentos/{id}/anular", token,
            new { motivo = "" })).StatusCode);

        var r = await cliente.EnviarAsync(HttpMethod.Post, $"/api/fac/documentos/{id}/anular", token, new { motivo = "Cobro duplicado" });
        var d = await DataAsync(r);
        Assert.Equal("ANULADO", d.GetProperty("estado").GetString());
        var numero = d.GetProperty("numeroDocumento").GetString();
        // Sin caja (CAJA_OBLIGATORIA=NO): el mensaje dice que el efectivo no salió de ninguna caja (Fase 9B)
        Assert.Equal($"Recibo {numero} anulado. El efectivo (L 70.00) no se registró como salida de ninguna caja.",
            (await r.JsonAsync()).GetProperty("message").GetString());
        Assert.Equal(4, await Fac.ExistenciaAsync(db, suc, a));

        r = await cliente.EnviarAsync(HttpMethod.Post, $"/api/fac/documentos/{id}/anular", token, new { motivo = "Otra vez" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("El documento ya está anulado.", (await r.JsonAsync()).GetProperty("message").GetString());

        // Se le quita ANULAR al rol: la siguiente anulación ya da 403 (sin esperar la caché)
        await db.DarPermisosAsync(rol, ("FAC-04", "VER"));
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.EnviarAsync(HttpMethod.Post, $"/api/fac/documentos/{otro}/anular", token,
            new { motivo = "Sin permiso" })).StatusCode);
        Assert.Equal("VIGENTE", await db.ScalarAsync<string>("SELECT estado FROM fac.documento WHERE documento_id = @otro", new { otro }));
    }

    [Fact]
    public async Task CLI_05_muestra_facturas_y_pagos_solo_con_FAC_03_VER()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var suc = await db.CrearSucursalAsync();
        var s = await Fac.ServicioAsync(db, 80m);
        var paciente = await db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES ('[PRUEBA] Pagos', 'Historial', DATE '1990-01-01', 'M') RETURNING paciente_id");
        var id = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(s)), 80m, paciente: paciente);

        var (sinFac, tokenSin, _) = await EntrarAsync(db, api, suc, ("CLI-05", "VER"));
        var h = await DataAsync(await sinFac.GetConTokenAsync($"/api/cli/historial?pacienteId={paciente}", tokenSin));
        Assert.DoesNotContain(h.GetProperty("eventos").GetProperty("items").EnumerateArray(), e => e.GetProperty("tipo").GetString() == "RECIBO");

        var (conFac, tokenCon, _) = await EntrarAsync(db, api, suc, ("CLI-05", "VER"), ("FAC-03", "VER"));
        h = await DataAsync(await conFac.GetConTokenAsync($"/api/cli/historial?pacienteId={paciente}", tokenCon));
        var e = Assert.Single(h.GetProperty("eventos").GetProperty("items").EnumerateArray(), x => x.GetProperty("tipo").GetString() == "RECIBO");
        Assert.Equal((id, 80m, "Efectivo L 80.00"), (e.GetProperty("referenciaId").GetInt32(), e.GetProperty("monto").GetDecimal(),
            e.GetProperty("detalle").GetString()));
    }
}
