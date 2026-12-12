using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Indicadores y gráficas del dashboard en la base (V056): comparan el mismo tramo del período anterior y cuadran con
/// REP-01 y REP-03. Cada prueba trabaja en una sucursal de prueba creada en su transacción. Todo se revierte.
/// </summary>
public sealed class DashboardGraficasBaseTests
{
    private static async Task<JsonElement> JsonAsync(DbPrueba db, string sql, object parametros)
    {
        using var doc = JsonDocument.Parse(await db.ScalarAsync<string>(sql, parametros));
        return doc.RootElement.Clone();
    }

    private static decimal D(JsonElement e, string propiedad) => e.GetProperty(propiedad).GetDecimal();

    private static string S(JsonElement e, string propiedad) => e.GetProperty(propiedad).GetString()!;

    private static Task<DateTime> HoyAsync(DbPrueba db) => db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()::date");

    /// <summary>Copia de un documento ya emitido, en otra fecha y hora.</summary>
    private static Task CopiarDocumentoAsync(DbPrueba db, int id, int copia, DateTime fecha) =>
        db.ExecuteAsync(
            """
            INSERT INTO fac.documento OVERRIDING SYSTEM VALUE
            SELECT (jsonb_populate_record(d, jsonb_build_object('documento_id', -@copia, 'numero', 900000000 + @copia,
                                                                'fecha', @fecha::timestamp))).*
            FROM fac.documento d WHERE d.documento_id = @id
            """, new { id, copia, fecha });

    private static Task AtencionAsync(DbPrueba db, int suc, int paciente, int medico, DateTime fecha) =>
        db.ExecuteAsync(
            """
            INSERT INTO cli.atencion (paciente_id, medico_id, sucursal_id, fecha, motivo, diagnostico)
            VALUES (@paciente, @medico, @suc, @fecha::timestamp, 'Control', 'Sano')
            """, new { suc, paciente, medico, fecha });

    private static Task<int> PacienteAsync(DbPrueba db) =>
        db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES (@n, 'Prueba', DATE '1990-05-10', 'F') RETURNING paciente_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico("pac") });

    private static Task<int> CategoriaAsync(DbPrueba db) =>
        db.ScalarAsync<int>("INSERT INTO cat.categoria_gasto (nombre) VALUES (@n) RETURNING categoria_gasto_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico("cat") });

    private static Task<JsonElement> IndicadoresAsync(DbPrueba db, int suc, DateTime ahora, bool pacientes = true,
        bool ingresos = true, bool utilidad = true) =>
        JsonAsync(db, "SELECT rep.fn_dashboard_indicadores(@suc, @pacientes, @ingresos, @utilidad, @ahora::timestamp)::text",
            new { suc, ahora, pacientes, ingresos, utilidad });

    [Fact]
    public async Task Hoy_se_compara_con_ayer_hasta_la_misma_hora_y_los_gastos_con_ayer_completo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var ayer = await HoyAsync(db);               // el gasto se registra con la fecha real: "hoy" será el día siguiente
        var hoy = ayer.AddDays(1);
        var ahora = hoy.AddHours(10);
        var servicio = await Fac.ServicioAsync(db, 100m);
        var doc = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(servicio)), 100m);
        // El original queda a la hora real de la prueba: se lo descuenta según haya sido antes o después de las 10:00
        var original = await db.ScalarAsync<decimal>(
            "SELECT CASE WHEN fecha::time <= TIME '10:00' THEN 100 ELSE 0 END::numeric FROM fac.documento WHERE documento_id = @doc", new { doc });
        await CopiarDocumentoAsync(db, doc, 1, ayer.AddHours(8));
        await CopiarDocumentoAsync(db, doc, 2, ayer.AddHours(15));     // después de la hora: no cuenta
        await CopiarDocumentoAsync(db, doc, 3, hoy.AddHours(9));
        await CopiarDocumentoAsync(db, doc, 4, hoy.AddHours(9.5));
        await EgresosBaseTests.GastoAsync(db, suc, await CategoriaAsync(db), 30m);

        var paciente = await PacienteAsync(db);
        var medico = await ReportesInventarioBaseTests.MedicoAsync(db);
        await AtencionAsync(db, suc, paciente, medico, hoy.AddHours(8));
        await AtencionAsync(db, suc, paciente, medico, hoy.AddHours(9));   // la misma persona: cuenta una vez
        await AtencionAsync(db, suc, paciente, medico, ayer.AddHours(15)); // después de la hora: no cuenta

        var dia = (await IndicadoresAsync(db, suc, ahora)).GetProperty("periodos").GetProperty("dia");
        Assert.Equal(200m, D(dia.GetProperty("ingresos"), "actual"));
        Assert.Equal(100m + original, D(dia.GetProperty("ingresos"), "anterior"));
        Assert.Equal(2m, D(dia.GetProperty("ingresos"), "documentos"));
        Assert.Equal(1m, D(dia.GetProperty("pacientes"), "actual"));
        Assert.Equal(0m, D(dia.GetProperty("pacientes"), "anterior"));
        Assert.Equal(0m, D(dia.GetProperty("gastos"), "actual"));
        Assert.Equal(30m, D(dia.GetProperty("gastos"), "anterior"));       // ayer completo
        Assert.Equal(70m + original, D(dia.GetProperty("utilidad"), "anterior"));
    }

    [Theory]
    // Sábado 12-dic: la semana empieza el lunes 7 y se compara con el lunes 30-nov al sábado 5-dic
    [InlineData("2026-12-12", "2026-12-07", "2026-11-30", "2026-12-05", "2026-11-01", "2026-11-12")]
    // Domingo: sigue siendo la semana del lunes anterior
    [InlineData("2026-12-13", "2026-12-07", "2026-11-30", "2026-12-06", "2026-11-01", "2026-11-13")]
    // 31 de marzo: febrero llega hasta su último día
    [InlineData("2027-03-31", "2027-03-29", "2027-03-22", "2027-03-24", "2027-02-01", "2027-02-28")]
    public async Task Semana_y_mes_comparan_el_mismo_tramo(string hoy, string lunes, string semanaDesde, string semanaHasta,
        string mesDesde, string mesHasta)
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var p = (await IndicadoresAsync(db, suc, DateTime.Parse(hoy).AddHours(10))).GetProperty("periodos");
        var semana = p.GetProperty("semana");
        Assert.Equal((lunes, hoy, semanaDesde, semanaHasta),
            (S(semana, "desde"), S(semana, "hasta"), S(semana, "desdeAnterior"), S(semana, "hastaAnterior")));
        var mes = p.GetProperty("mes");
        Assert.Equal((hoy[..8] + "01", hoy, mesDesde, mesHasta),
            (S(mes, "desde"), S(mes, "hasta"), S(mes, "desdeAnterior"), S(mes, "hastaAnterior")));
    }

    [Fact]
    public async Task Los_indicadores_sin_permiso_llegan_en_null()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var dia = (await IndicadoresAsync(db, suc, (await HoyAsync(db)).AddHours(10), pacientes: false, utilidad: false))
            .GetProperty("periodos").GetProperty("dia");
        Assert.Equal(JsonValueKind.Object, dia.GetProperty("ingresos").ValueKind);
        foreach (var oculto in new[] { "pacientes", "gastos", "utilidad" })
            Assert.Equal(JsonValueKind.Null, dia.GetProperty(oculto).ValueKind);
    }

    [Fact]
    public async Task Las_series_cuadran_con_REP_01_y_REP_03_sin_anulados_ni_consumos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var hoy = await HoyAsync(db);
        var usuario = await InventarioBaseTests.UsuarioAdminAsync(db);
        var servicio = await Fac.ServicioAsync(db, 100m);
        var articulo = await Fac.ArticuloAsync(db, impuesto: "EXENTO", costo: 4m);
        await Fac.AjusteAsync(db, suc, articulo, 10);

        var doc = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(servicio)), 100m);
        for (var i = 1; i <= 40; i++)
            await CopiarDocumentoAsync(db, doc, i, hoy.AddDays(-8 * i).AddHours(9));
        var anulado = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(servicio, 2)), 200m);
        await db.ExecuteAsync("SELECT fac.fn_documento_anular(@suc, @anulado, 'Error en el cliente', @usuario, NULL)",
            new { suc, anulado, usuario });
        await Fac.EmitirAsync(db, otra, "RECIBO", Fac.Json(Fac.S(servicio, 3)), 300m);
        await EgresosBaseTests.GastoAsync(db, suc, await CategoriaAsync(db), 30m);
        await ReportesInventarioBaseTests.ConsumoAsync(db, suc, null, (articulo, 2));   // informativo: no resta

        foreach (var (periodo, puntos) in new[] { ("DIA", 30), ("SEMANA", 12), ("MES", 12) })
        {
            var items = (await JsonAsync(db, "SELECT rep.fn_dashboard_ingresos(@suc, @periodo, true)::text", new { suc, periodo }))
                .GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(puntos, items.Count);
            foreach (var i in items)
            {
                var rep01 = (await JsonAsync(db, "SELECT rep.fn_ingresos(@suc, @desde::date, @hasta::date, NULL, 'DIA')::text",
                    new { suc, desde = S(i, "desde"), hasta = S(i, "hasta") })).GetProperty("resumen");
                Assert.Equal(D(rep01, "ingresos"), D(i, "ingresos"));
                Assert.Equal(D(i, "ingresos") - D(i, "gastos"), D(i, "utilidad"));
            }
            Assert.Equal(S(items[^1], "hasta"), hoy.ToString("yyyy-MM-dd"));
            Assert.Equal(30m, D(items[^1], "gastos"));

            if (periodo != "MES") continue;
            var meses = (await JsonAsync(db, "SELECT rep.fn_utilidad(@suc, @desde::date, @hoy::date)::text",
                new { suc, desde = S(items[0], "desde"), hoy })).GetProperty("meses").EnumerateArray().ToList();
            Assert.Equal(meses.Select(m => D(m, "utilidad")), items.Select(i => D(i, "utilidad")));
        }

        // Sin REP-03 la serie no trae gastos ni utilidad
        var solo = (await JsonAsync(db, "SELECT rep.fn_dashboard_ingresos(@suc, 'DIA', false)::text", new { suc })).GetProperty("items")[0];
        Assert.False(solo.TryGetProperty("gastos", out _));
        Assert.False(solo.TryGetProperty("utilidad", out _));
    }

    [Fact]
    public async Task La_grafica_de_pacientes_cuenta_atenciones_de_la_sucursal_y_nuevos_de_todo_el_consultorio()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var hoy = await HoyAsync(db);
        async Task<JsonElement> UltimoAsync() =>
            (await JsonAsync(db, "SELECT rep.fn_dashboard_pacientes(@suc, 'DIA')::text", new { suc }))
                .GetProperty("items").EnumerateArray().Last();
        var antes = await UltimoAsync();

        var paciente = await PacienteAsync(db);
        var medico = await ReportesInventarioBaseTests.MedicoAsync(db);
        await AtencionAsync(db, suc, paciente, medico, hoy.AddHours(1));
        await AtencionAsync(db, suc, paciente, medico, hoy.AddHours(2));
        await AtencionAsync(db, otra, paciente, medico, hoy.AddHours(3));

        var despues = await UltimoAsync();
        Assert.Equal(2m, D(despues, "atenciones"));
        Assert.Equal(D(antes, "nuevos") + 1, D(despues, "nuevos"));
    }

    [Fact]
    public async Task Un_periodo_desconocido_da_51812()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var e = await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync("SELECT rep.fn_dashboard_pacientes(NULL, 'ANIO')", new { }));
        Assert.Equal("51812", e.SqlState);
    }
}
