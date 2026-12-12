using System.Net;
using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Consultorio.Tests.Integracion;

namespace Consultorio.Tests.Http;

/// <summary>REP-07 a REP-10 y DSH-01 por HTTP (Fase 8B): permisos, impresión con encabezado y bloques del dashboard por rol.</summary>
public sealed class ReportesInventarioHttpTests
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

    private static Task<string> HoyAsync(DbPrueba db) => db.ScalarAsync<string>("SELECT to_char(cfg.fn_ahora(), 'YYYY-MM-DD')");

    private static bool EsNull(JsonElement e, string propiedad) => e.GetProperty(propiedad).ValueKind == JsonValueKind.Null;

    [Fact]
    public async Task Cada_reporte_de_inventario_exige_su_permiso_ver_y_la_impresion_exige_imprimir()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var hoy = await HoyAsync(db);
        var rango = $"desde={hoy}&hasta={hoy}";
        var reportes = new (string Pantalla, string Url)[]
        {
            ("REP-07", "/api/rep/existencias"),
            ("REP-08", $"/api/rep/movimientos?{rango}"),
            ("REP-09", $"/api/rep/consumo?{rango}&agrupar=ARTICULO"),
            ("REP-10", $"/api/rep/mas-movidos?{rango}")
        };

        foreach (var (pantalla, url) in reportes)
        {
            var (cliente, token, _, _) = await EntrarAsync(db, api, (pantalla, "VER"));
            Assert.True((await cliente.GetConTokenAsync(url, token)).StatusCode == HttpStatusCode.OK, url);
            Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/rep/opciones", token)).StatusCode);
            var impresion = url.Contains('?') ? url.Replace("?", "/impresion?") : url + "/impresion";
            Assert.True((await cliente.GetConTokenAsync(impresion, token)).StatusCode == HttpStatusCode.Forbidden, impresion);
            foreach (var (otra, otraUrl) in reportes.Where(r => r.Pantalla != pantalla))
                Assert.True((await cliente.GetConTokenAsync(otraUrl, token)).StatusCode == HttpStatusCode.Forbidden, $"{pantalla} → {otraUrl}");

            var (conImprimir, tokenImprimir, _, _) = await EntrarAsync(db, api, (pantalla, "VER"), (pantalla, "IMPRIMIR"));
            var imp = await DataAsync(await conImprimir.GetConTokenAsync(impresion, tokenImprimir));
            Assert.True(imp.GetProperty("encabezado").TryGetProperty("nombre", out _), impresion);
            Assert.True(imp.TryGetProperty("reporte", out _), impresion);
        }

        // Los filtros de REP-07 y REP-08 siguen su pantalla
        var (solo07, token07, _, _) = await EntrarAsync(db, api, ("REP-07", "VER"));
        Assert.Equal(HttpStatusCode.OK, (await solo07.GetConTokenAsync("/api/rep/existencias/opciones", token07)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await solo07.GetConTokenAsync("/api/rep/articulos?texto=a", token07)).StatusCode);
    }

    [Fact]
    public async Task Los_reportes_de_inventario_usan_la_sucursal_de_la_sesion_y_rechazan_todas_sin_tenerlas()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, sucursal, _) = await EntrarAsync(db, api, ("REP-07", "VER"), ("REP-10", "VER"));
        var otra = await db.CrearSucursalAsync();
        var articulo = await Fac.ArticuloAsync(db, impuesto: "EXENTO", costo: 4m);
        await Fac.AjusteAsync(db, sucursal, articulo, 10);
        await Fac.AjusteAsync(db, otra, articulo, 99);
        var hoy = await HoyAsync(db);

        var r = await DataAsync(await cliente.GetConTokenAsync("/api/rep/existencias", token));
        Assert.Equal(40m, r.GetProperty("resumen").GetProperty("valor").GetDecimal());
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetConTokenAsync("/api/rep/existencias?todas=true", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetConTokenAsync($"/api/rep/existencias?sucursalId={otra}", token)).StatusCode);

        // REP-10: 20 por omisión; un ranking que no es 10, 20 ni 50 → 422
        var m = await DataAsync(await cliente.GetConTokenAsync($"/api/rep/mas-movidos?desde={hoy}&hasta={hoy}", token));
        Assert.Equal(20, m.GetProperty("top").GetInt32());
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await cliente.GetConTokenAsync($"/api/rep/mas-movidos?desde={hoy}&hasta={hoy}&top=15", token)).StatusCode);
    }

    [Fact]
    public async Task El_articulo_inexistente_en_REP_08_responde_404_y_el_tipo_invalido_422()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, _, _) = await EntrarAsync(db, api, ("REP-08", "VER"));
        var hoy = await HoyAsync(db);
        Assert.Equal(HttpStatusCode.NotFound,
            (await cliente.GetConTokenAsync($"/api/rep/movimientos?desde={hoy}&hasta={hoy}&articuloId=2147483000", token)).StatusCode);
        var invalido = await cliente.GetConTokenAsync($"/api/rep/movimientos?desde={hoy}&hasta={hoy}&tipo=TRASPASO", token);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalido.StatusCode);
        Assert.DoesNotContain("rep.", await invalido.Content.ReadAsStringAsync());
    }

    // ---------- DSH-01 ----------

    [Fact]
    public async Task El_dashboard_muestra_cada_bloque_solo_con_su_permiso()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);

        var casos = new (string Nombre, (string, string)[] Permisos, string[] Bloques)[]
        {
            ("citas", [("PAC-02", "VER")], ["citas"]),
            ("existencias", [("INV-05", "VER")], ["existencias"]),
            ("cai por FAC-01", [("FAC-01", "VER")], ["cai"]),
            ("cai por CFG-02", [("CFG-02", "VER")], ["cai"]),
            ("solo DSH-01", [("DSH-01", "VER")], []),
            ("todos", [("REP-01", "VER"), ("PAC-02", "VER"), ("INV-05", "VER"), ("CFG-02", "VER")],
                ["citas", "existencias", "cai"])
        };

        foreach (var (nombre, permisos, bloques) in casos)
        {
            var (cliente, token, _, _) = await EntrarAsync(db, api, permisos);
            var d = await DataAsync(await cliente.GetConTokenAsync("/api/dsh", token));
            foreach (var bloque in new[] { "ingresos", "citas", "existencias", "cai" })
                Assert.True(bloques.Contains(bloque) != EsNull(d, bloque), $"{nombre}: {bloque}");
        }

        // Sin DSH-01 ni el permiso de ningún bloque: 403
        var (sinNada, tokenSinNada, _, _) = await EntrarAsync(db, api, ("EGR-01", "VER"));
        Assert.Equal(HttpStatusCode.Forbidden, (await sinNada.GetConTokenAsync("/api/dsh", tokenSinNada)).StatusCode);
    }

    [Fact]
    public async Task Los_indicadores_y_cada_grafica_exigen_su_permiso_y_la_sucursal_se_valida()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        string[] graficas = ["pacientes", "ingresos", "utilidad"];
        var casos = new (string Pantalla, string[] Indicadores, string Grafica)[]
        {
            ("PAC-01", ["pacientes"], "pacientes"),
            ("CLI-05", ["pacientes"], "pacientes"),
            ("REP-01", ["ingresos"], "ingresos"),
            ("REP-03", ["gastos", "utilidad"], "utilidad")
        };
        foreach (var (pantalla, indicadores, grafica) in casos)
        {
            var (cliente, token, _, _) = await EntrarAsync(db, api, (pantalla, "VER"));
            var dia = (await DataAsync(await cliente.GetConTokenAsync("/api/dsh/indicadores", token)))
                .GetProperty("periodos").GetProperty("dia");
            foreach (var i in new[] { "pacientes", "ingresos", "gastos", "utilidad" })
                Assert.True(indicadores.Contains(i) != EsNull(dia, i), $"{pantalla}: {i}");
            foreach (var g in graficas)
                Assert.True((await cliente.GetConTokenAsync($"/api/dsh/graficas/{g}", token)).StatusCode
                    == (g == grafica ? HttpStatusCode.OK : HttpStatusCode.Forbidden), $"{pantalla} → {g}");
            Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/dsh/opciones", token)).StatusCode);

            var otra = await db.CrearSucursalAsync();
            Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetConTokenAsync("/api/dsh/indicadores?todas=true", token)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetConTokenAsync($"/api/dsh/graficas/{grafica}?sucursalId={otra}", token)).StatusCode);
            Assert.Equal(HttpStatusCode.UnprocessableEntity,
                (await cliente.GetConTokenAsync($"/api/dsh/graficas/{grafica}?periodo=ANIO", token)).StatusCode);
        }

        var (sin, tokenSin, _, _) = await EntrarAsync(db, api, ("DSH-01", "VER"));
        Assert.Equal(HttpStatusCode.Forbidden, (await sin.GetConTokenAsync("/api/dsh/indicadores", tokenSin)).StatusCode);
    }

    [Fact]
    public async Task El_bloque_del_CAI_trae_su_estado_y_alertas_o_el_aviso_sin_CAI()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        await Fac.FijarParametroAsync(db, "CAI_ALERTA_DIAS", "30");
        await Fac.FijarParametroAsync(db, "CAI_ALERTA_NUMEROS", "50");
        var (cliente, token, sucursal, _) = await EntrarAsync(db, api, ("FAC-01", "VER"));

        var sinCai = (await DataAsync(await cliente.GetConTokenAsync("/api/dsh", token))).GetProperty("cai");
        Assert.False(sinCai.GetProperty("tieneCai").GetBoolean());
        Assert.Single(sinCai.GetProperty("alertas").EnumerateArray());

        await Fac.CaiAsync(db, sucursal, inicial: 1, final: 100, siguiente: 1, diasParaVencer: 10);
        var cai = (await DataAsync(await cliente.GetConTokenAsync("/api/dsh", token))).GetProperty("cai");
        Assert.True(cai.GetProperty("tieneCai").GetBoolean());
        Assert.Equal("POR_VENCER", cai.GetProperty("estado").GetString());
        Assert.Equal(10, cai.GetProperty("diasRestantes").GetInt32());
        Assert.Equal(100, cai.GetProperty("numerosRestantes").GetInt32());
        Assert.Equal("El CAI vence en 10 días.", Assert.Single(cai.GetProperty("alertas").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task El_medico_ve_solo_sus_citas_por_omision_y_todas_al_desmarcar()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, sucursal, usuario) = await EntrarAsync(db, api, ("PAC-02", "VER"));
        var paciente = await db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES (@n, 'Prueba', DATE '1990-05-10', 'M') RETURNING paciente_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico("pac") });
        var mio = await ReportesInventarioBaseTests.MedicoAsync(db);
        var otro = await ReportesInventarioBaseTests.MedicoAsync(db);
        await ReportesInventarioBaseTests.CitaHoyAsync(db, sucursal, paciente, mio, 9);
        await ReportesInventarioBaseTests.CitaHoyAsync(db, sucursal, paciente, otro, 10);
        await db.ExecuteAsync("UPDATE seg.usuario SET medico_id = @mio WHERE usuario_id = @usuario", new { mio, usuario });

        var mias = (await DataAsync(await cliente.GetConTokenAsync("/api/dsh", token))).GetProperty("citas");
        Assert.True(mias.GetProperty("medicoUsuario").GetBoolean());
        Assert.True(mias.GetProperty("soloMias").GetBoolean());
        Assert.Equal(1, mias.GetProperty("total").GetInt32());

        var todas = (await DataAsync(await cliente.GetConTokenAsync("/api/dsh?soloMisCitas=false", token))).GetProperty("citas");
        Assert.Equal(2, todas.GetProperty("total").GetInt32());
    }
}
