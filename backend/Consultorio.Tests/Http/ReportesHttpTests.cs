using System.Net;
using System.Text.Json;
using ClosedXML.Excel;
using Consultorio.Tests.Infraestructura;
using Consultorio.Tests.Integracion;

namespace Consultorio.Tests.Http;

/// <summary>REP-01 a REP-06 por HTTP (Fase 8A): permisos, filtro de sucursal, impresión con encabezado, Excel y bitácora.</summary>
public sealed class ReportesHttpTests
{
    private const string Contrasena = "Correcta123";

    /// <summary>Usuario con esos permisos, asignado solo a una sucursal de prueba (el login entra en ella).</summary>
    private static async Task<(HttpClient Cliente, string Token, int Sucursal, int Usuario)> EntrarAsync(DbPrueba db, ApiFactory api,
        params (string, string)[] permisos)
    {
        var sucursal = await db.CrearSucursalAsync();
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, permisos);
        var nombre = DbPrueba.NombreUnico();
        var usuario = await db.CrearUsuarioAsync(nombre, Contrasena, rol, debeCambiarContrasena: false, sucursal);
        var cliente = api.CreateClient();
        return (cliente, await cliente.TokenAsync(nombre, Contrasena), sucursal, usuario);
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage r)
    {
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return (await r.JsonAsync()).GetProperty("data");
    }

    private static Task<DateTime> HoyAsync(DbPrueba db) => db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()::date");

    private static string Dia(DateTime d) => d.ToString("yyyy-MM-dd");

    [Fact]
    public async Task Cada_reporte_exige_su_permiso_ver_y_la_impresion_exige_imprimir()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var hoy = Dia(await HoyAsync(db));
        var (cliente, token, _, _) = await EntrarAsync(db, api, ("REP-01", "VER"));

        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync($"/api/rep/ingresos?desde={hoy}&hasta={hoy}&agrupar=DIA", token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/rep/opciones", token)).StatusCode);
        foreach (var url in new[]
                 {
                     $"/api/rep/ingresos/impresion?desde={hoy}&hasta={hoy}", $"/api/rep/egresos?desde={hoy}&hasta={hoy}",
                     $"/api/rep/utilidad?desde={hoy}&hasta={hoy}", "/api/rep/contador?anio=2026&mes=1",
                     "/api/rep/contador/excel?anio=2026&mes=1", "/api/rep/recibos?anio=2026&mes=1", "/api/rep/pacientes?texto=ana"
                 })
            Assert.True((await cliente.GetConTokenAsync(url, token)).StatusCode == HttpStatusCode.Forbidden, url);

        // Sin ningún permiso de reportes, ni las opciones
        var (otro, tokenOtro, _, _) = await EntrarAsync(db, api, ("EGR-01", "VER"));
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetConTokenAsync("/api/rep/opciones", tokenOtro)).StatusCode);
    }

    [Fact]
    public async Task El_filtro_de_sucursal_usa_la_activa_y_rechaza_otra_sucursal_y_todas_sin_tenerlas()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var hoy = await HoyAsync(db);
        var (cliente, token, sucursal, _) = await EntrarAsync(db, api, ("REP-01", "VER"), ("REP-01", "IMPRIMIR"));
        var otra = await db.CrearSucursalAsync();
        var servicio = await Fac.ServicioAsync(db, 100m);
        await Fac.EmitirAsync(db, sucursal, "RECIBO", Fac.Json(Fac.S(servicio)), 100m);
        await Fac.EmitirAsync(db, otra, "RECIBO", Fac.Json(Fac.S(servicio, 2)), 200m);

        var opciones = await DataAsync(await cliente.GetConTokenAsync("/api/rep/opciones", token));
        Assert.Equal(sucursal, opciones.GetProperty("sucursalActivaId").GetInt32());
        Assert.False(opciones.GetProperty("todas").GetBoolean());
        Assert.False(opciones.GetProperty("mostrarFiltro").GetBoolean());

        var rango = $"desde={Dia(hoy)}&hasta={Dia(hoy)}&agrupar=DIA";
        var r = await DataAsync(await cliente.GetConTokenAsync($"/api/rep/ingresos?{rango}", token));
        Assert.Equal(100m, r.GetProperty("resumen").GetProperty("ingresos").GetDecimal());

        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetConTokenAsync($"/api/rep/ingresos?{rango}&sucursalId={otra}", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetConTokenAsync($"/api/rep/ingresos?{rango}&todas=true", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetConTokenAsync($"/api/rep/ingresos/impresion?{rango}&todas=true", token)).StatusCode);

        // Validación: rango invertido → 422
        var invertido = await cliente.GetConTokenAsync($"/api/rep/ingresos?desde={Dia(hoy)}&hasta={Dia(hoy.AddDays(-1))}&agrupar=DIA", token);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invertido.StatusCode);

        // La impresión trae el encabezado del consultorio y el filtro aplicado
        var imp = await DataAsync(await cliente.GetConTokenAsync($"/api/rep/ingresos/impresion?{rango}", token));
        Assert.True(imp.GetProperty("encabezado").TryGetProperty("nombre", out _));
        Assert.Equal(100m, imp.GetProperty("reporte").GetProperty("resumen").GetProperty("ingresos").GetDecimal());
    }

    [Fact]
    public async Task El_administrador_puede_pedir_todas_las_sucursales()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var hoy = await HoyAsync(db);
        var sucursal = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var nombre = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(nombre, Contrasena, await db.RolAdministradorAsync(), debeCambiarContrasena: false, sucursal);
        var cliente = api.CreateClient();
        var token = await cliente.TokenAsync(nombre, Contrasena, sucursal);
        var servicio = await Fac.ServicioAsync(db, 100m);
        await Fac.EmitirAsync(db, sucursal, "RECIBO", Fac.Json(Fac.S(servicio)), 100m);
        await Fac.EmitirAsync(db, otra, "RECIBO", Fac.Json(Fac.S(servicio, 2)), 200m);
        var rango = $"desde={Dia(hoy)}&hasta={Dia(hoy)}&agrupar=DIA";

        var opciones = await DataAsync(await cliente.GetConTokenAsync("/api/rep/opciones", token));
        Assert.True(opciones.GetProperty("todas").GetBoolean());
        Assert.True(opciones.GetProperty("mostrarFiltro").GetBoolean());

        var activa = await DataAsync(await cliente.GetConTokenAsync($"/api/rep/ingresos?{rango}", token));
        var deOtra = await DataAsync(await cliente.GetConTokenAsync($"/api/rep/ingresos?{rango}&sucursalId={otra}", token));
        var todas = await DataAsync(await cliente.GetConTokenAsync($"/api/rep/ingresos?{rango}&todas=true", token));
        Assert.Equal(100m, activa.GetProperty("resumen").GetProperty("ingresos").GetDecimal());
        Assert.Equal(200m, deOtra.GetProperty("resumen").GetProperty("ingresos").GetDecimal());
        Assert.True(todas.GetProperty("resumen").GetProperty("ingresos").GetDecimal() >= 300m);
    }

    [Fact]
    public async Task El_Excel_del_contador_tiene_resumen_facturas_y_saltos_con_los_totales()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var hoy = await HoyAsync(db);
        var (cliente, token, sucursal, _) = await EntrarAsync(db, api, ("REP-04", "VER"), ("REP-04", "IMPRIMIR"));
        var cai = await Fac.CaiAsync(db, sucursal, inicial: 1, final: 100);
        var servicio = await Fac.ServicioAsync(db, 100m, "ISV15");
        await Fac.EmitirAsync(db, sucursal, "FACTURA", Fac.Json(Fac.S(servicio)), 115m);
        await db.ExecuteAsync("UPDATE cfg.cai SET numero_siguiente = 4 WHERE cai_id = @cai", new { cai }); // salto 2–3
        await Fac.EmitirAsync(db, sucursal, "FACTURA", Fac.Json(Fac.S(servicio, 2)), 230m);

        var r = await cliente.GetConTokenAsync($"/api/rep/contador/excel?anio={hoy.Year}&mes={hoy.Month}", token);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", r.Content.Headers.ContentType?.MediaType);
        Assert.True(r.Headers.CacheControl?.NoStore);

        using var libro = new XLWorkbook(new MemoryStream(await r.Content.ReadAsByteArrayAsync()));
        Assert.Equal(["Resumen", "Facturas", "Saltos"], libro.Worksheets.Select(h => h.Name));

        var resumen = libro.Worksheet("Resumen");
        var total = resumen.RowsUsed().Last(f => f.Cell(1).GetString() == "Total");
        Assert.Equal(2, total.Cell(8).GetValue<int>());     // emitidas
        Assert.Equal(345m, total.Cell(16).GetValue<decimal>()); // total

        var facturas = libro.Worksheet("Facturas");
        Assert.Equal(345m, facturas.RowsUsed().Last(f => f.Cell(1).GetString() == "Total").Cell(11).GetValue<decimal>());

        var saltos = libro.Worksheet("Saltos");
        Assert.Contains(saltos.RowsUsed(), f => f.Cell(4).GetString() == "2" && f.Cell(2).GetString().EndsWith("00000002"));

        // Sin IMPRIMIR no hay Excel
        var (otro, tokenOtro, _, _) = await EntrarAsync(db, api, ("REP-04", "VER"));
        Assert.Equal(HttpStatusCode.Forbidden,
            (await otro.GetConTokenAsync($"/api/rep/contador/excel?anio={hoy.Year}&mes={hoy.Month}", tokenOtro)).StatusCode);
    }

    [Fact]
    public async Task La_consulta_del_historial_no_deja_bitacora_y_su_impresion_si()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, sucursal, usuario) = await EntrarAsync(db, api, ("REP-06", "VER"), ("REP-06", "IMPRIMIR"));
        var paciente = await db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES (@n, 'Prueba', DATE '1990-05-10', 'F') RETURNING paciente_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico("pac") });
        var servicio = await Fac.ServicioAsync(db, 100m);
        await db.ScalarAsync<int>(Fac.Emitir, await Fac.ParametrosAsync(db, sucursal, "RECIBO", Fac.Json(Fac.S(servicio)),
            Fac.Pagos((await Fac.EfectivoAsync(db), 100m)), paciente: paciente));

        var hoy = Dia(await HoyAsync(db));
        var rango = $"desde={hoy}&hasta={hoy}";

        Task<long> BitacoraAsync() => db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'REP-06' AND usuario_id = @usuario", new { usuario });

        var h = await DataAsync(await cliente.GetConTokenAsync($"/api/rep/historial/{paciente}?{rango}", token));
        Assert.Equal(1, h.GetProperty("documentos").GetProperty("items").GetArrayLength());
        Assert.Equal(0, await BitacoraAsync());

        var imp = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/rep/historial/{paciente}/impresion?{rango}", token));
        Assert.Equal(100m, imp.GetProperty("reporte").GetProperty("totales").GetProperty("total").GetDecimal());
        Assert.Equal(1, await BitacoraAsync());

        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetConTokenAsync($"/api/rep/historial/2147483000?{rango}", token)).StatusCode);

        var (otro, tokenOtro, _, _) = await EntrarAsync(db, api, ("REP-06", "VER"));
        Assert.Equal(HttpStatusCode.Forbidden,
            (await otro.EnviarAsync(HttpMethod.Post, $"/api/rep/historial/{paciente}/impresion?{rango}", tokenOtro)).StatusCode);
    }

    [Fact]
    public async Task El_detalle_de_egresos_respeta_el_tope()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, sucursal, _) = await EntrarAsync(db, api, ("REP-02", "VER"));
        var cat = await EgresosBaseTests.CategoriaAsync(db);
        var admin = await InventarioBaseTests.UsuarioAdminAsync(db);
        await db.ExecuteAsync(
            """
            INSERT INTO egr.egreso (sucursal_id, origen, categoria_gasto_id, fecha, descripcion, monto, usuario_creacion_id)
            SELECT @sucursal, 'MANUAL', @cat, cfg.fn_ahora()::date, 'Tope ' || g, 1, @admin FROM generate_series(1, 201) g
            """, new { sucursal, cat, admin });
        var hoy = Dia(await HoyAsync(db));

        var r = await DataAsync(await cliente.GetConTokenAsync($"/api/rep/egresos?desde={hoy}&hasta={hoy}&agrupar=FECHA", token));
        var detalle = r.GetProperty("detalle");
        Assert.Equal(200, detalle.GetProperty("limite").GetInt32());
        Assert.Equal(200, detalle.GetProperty("items").GetArrayLength());
        Assert.Equal(201, detalle.GetProperty("totalFilas").GetInt64());
        Assert.True(detalle.GetProperty("truncado").GetBoolean());
        Assert.Equal(201m, r.GetProperty("resumen").GetProperty("total").GetDecimal());
    }
}
