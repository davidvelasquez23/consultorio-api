using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// REP-07 a REP-10 y DSH-01 en la base (Fase 8B). Cada prueba trabaja en sucursales de prueba creadas en su transacción,
/// con sus propios artículos, ajustes, documentos, consumos y citas. Todo se revierte.
/// </summary>
public sealed class ReportesInventarioBaseTests
{
    private static Task<int> AdminAsync(DbPrueba db) => InventarioBaseTests.UsuarioAdminAsync(db);

    private static Task<DateTime> HoyAsync(DbPrueba db) => db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()::date");

    private static async Task<JsonElement> JsonAsync(DbPrueba db, string sql, object parametros)
    {
        using var doc = JsonDocument.Parse(await db.ScalarAsync<string>(sql, parametros));
        return doc.RootElement.Clone();
    }

    private static decimal D(JsonElement e, string propiedad) => e.GetProperty(propiedad).GetDecimal();

    private static int I(JsonElement e, string propiedad) => e.GetProperty(propiedad).GetInt32();

    private static List<JsonElement> Items(JsonElement e, string propiedad) =>
        e.GetProperty(propiedad).GetProperty("items").EnumerateArray().ToList();

    private static async Task<string> ErrorAsync(DbPrueba db, string sql, object parametros) =>
        (await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, parametros))).SqlState;

    /// <summary>Artículo exento (el recibo cuadra sin ISV) con su propia categoría.</summary>
    private static Task<int> ArticuloAsync(DbPrueba db, decimal costo = 4m, decimal precio = 10m) =>
        Fac.ArticuloAsync(db, precio: precio, impuesto: "EXENTO", costo: costo);

    private static Task<int> PacienteAsync(DbPrueba db, string nombre = "pac") =>
        db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES (@n, 'Prueba', DATE '1990-05-10', 'F') RETURNING paciente_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico(nombre) });

    internal static async Task<int> ConsumoAsync(DbPrueba db, int suc, int? paciente, params (int Articulo, int Cantidad)[] lineas) =>
        await db.ScalarAsync<int>(
            "SELECT egr.fn_consumo_registrar(@suc, @paciente, NULL, NULL, @lineas::jsonb, @usuario, NULL)",
            new
            {
                suc, paciente, usuario = await AdminAsync(db),
                lineas = JsonSerializer.Serialize(lineas.Select(l => new { articulo_id = l.Articulo, cantidad = l.Cantidad }))
            });

    private static async Task AnularConsumoAsync(DbPrueba db, int suc, int id) =>
        await db.ExecuteAsync("SELECT egr.fn_consumo_anular(@suc, @id, 'Registro duplicado', @usuario, NULL)",
            new { suc, id, usuario = await AdminAsync(db) });

    // ---------- REP-07 Existencias valorizadas ----------

    private static Task<JsonElement> ExistenciasAsync(DbPrueba db, int? suc, int limite = 200, int? categoria = null) =>
        JsonAsync(db, "SELECT rep.fn_existencias_valorizadas(@suc, @categoria, NULL, @limite)::text", new { suc, categoria, limite });

    [Fact]
    public async Task Existencias_valorizadas_al_costo_promedio_sin_las_de_cero_y_las_negativas_aparte_sin_valor()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await Fac.FijarParametroAsync(db, "FACTURAR_SIN_STOCK", "ADVERTIR");
        var suc = await db.CrearSucursalAsync();
        var conValor = await ArticuloAsync(db, costo: 4m);
        var enCero = await ArticuloAsync(db);
        var negativo = await ArticuloAsync(db, costo: 3m);
        var inactivo = await ArticuloAsync(db, costo: 2.5m);

        await Fac.AjusteAsync(db, suc, conValor, 10);
        await Fac.AjusteAsync(db, suc, enCero, 5);
        await Fac.AjusteAsync(db, suc, enCero, -5);
        await Fac.AjusteAsync(db, suc, inactivo, 3);
        await db.ExecuteAsync("UPDATE cat.articulo SET activo = false WHERE articulo_id = @inactivo", new { inactivo });
        await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.A(negativo, 2)), 20m, confirmar: true);   // queda en −2

        var r = await ExistenciasAsync(db, suc);
        var resumen = r.GetProperty("resumen");
        Assert.Equal(2, I(resumen, "articulos"));
        Assert.Equal(13, I(resumen, "unidades"));
        Assert.Equal(47.5m, D(resumen, "valor"));                  // 10 × 4 + 3 × 2.5; la negativa no suma
        Assert.Equal(1, I(resumen, "negativas"));
        Assert.Equal(-2, I(resumen, "unidadesNegativas"));

        var positivas = Items(r, "existencias");
        Assert.DoesNotContain(positivas, x => I(x, "articuloId") == enCero);
        Assert.Equal(40m, D(positivas.Single(x => I(x, "articuloId") == conValor), "valor"));
        Assert.False(positivas.Single(x => I(x, "articuloId") == inactivo).GetProperty("activo").GetBoolean());

        var negativa = Assert.Single(Items(r, "negativas"));
        Assert.Equal(negativo, I(negativa, "articuloId"));
        Assert.Equal(-2, I(negativa, "cantidad"));
        Assert.Equal(JsonValueKind.Null, negativa.GetProperty("valor").ValueKind);

        // Totales por categoría: solo las positivas (cada artículo de prueba tiene su categoría)
        var categorias = r.GetProperty("categorias").EnumerateArray().ToList();
        Assert.Equal(2, categorias.Count);
        Assert.Equal(47.5m, categorias.Sum(c => D(c, "valor")));

        // Filtro de categoría y tope
        var categoria = await db.ScalarAsync<int>("SELECT categoria_articulo_id FROM cat.articulo WHERE articulo_id = @conValor", new { conValor });
        Assert.Single(Items(await ExistenciasAsync(db, suc, categoria: categoria), "existencias"));
        var conTope = (await ExistenciasAsync(db, suc, limite: 1)).GetProperty("existencias");
        Assert.True(conTope.GetProperty("truncado").GetBoolean());
        Assert.Equal(2, I(conTope, "totalFilas"));
        Assert.Single(conTope.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task Existencias_de_cada_sucursal_y_todas_con_la_sucursal_de_cada_fila()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var a = await db.CrearSucursalAsync();
        var b = await db.CrearSucursalAsync();
        var articulo = await ArticuloAsync(db, costo: 4m);
        await Fac.AjusteAsync(db, a, articulo, 10);
        await Fac.AjusteAsync(db, b, articulo, 5);

        Assert.Equal(40m, D((await ExistenciasAsync(db, a)).GetProperty("resumen"), "valor"));
        Assert.Equal(20m, D((await ExistenciasAsync(db, b)).GetProperty("resumen"), "valor"));
        var todas = Items(await ExistenciasAsync(db, null, 5000), "existencias").Where(x => I(x, "articuloId") == articulo).ToList();
        Assert.Equal(2, todas.Count);
        Assert.Equal(60m, todas.Sum(x => D(x, "valor")));
        Assert.All(todas, x => Assert.StartsWith("[PRUEBA]", x.GetProperty("sucursal").GetString()));
    }

    // ---------- REP-08 Movimientos de inventario ----------

    private static Task<JsonElement> MovimientosAsync(DbPrueba db, int? suc, DateTime hoy, string? tipo = null, int? articulo = null,
        int limite = 200) =>
        JsonAsync(db, "SELECT rep.fn_movimientos_inventario(@suc, @hoy::date, @hoy::date, @tipo, @articulo, @limite)::text",
            new { suc, hoy, tipo, articulo, limite });

    [Fact]
    public async Task Movimientos_por_fecha_tipo_y_articulo_con_resumen_por_tipo_y_detalle_con_tope()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var a = await ArticuloAsync(db, costo: 4m);
        var b = await ArticuloAsync(db, costo: 2m);
        var hoy = await HoyAsync(db);

        await Fac.AjusteAsync(db, suc, a, 10);                                         // AJUSTE +10 × 4
        await Fac.AjusteAsync(db, suc, b, 6);                                          // AJUSTE +6 × 2
        await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.A(a, 2)), 20m);          // VENTA −2 × 4
        await ConsumoAsync(db, suc, null, (b, 1));                                     // CONSUMO −1 × 2

        var r = await MovimientosAsync(db, suc, hoy);
        var resumen = r.GetProperty("resumen");
        Assert.Equal(4, I(resumen, "movimientos"));
        Assert.Equal(16, I(resumen, "entradas"));
        Assert.Equal(3, I(resumen, "salidas"));
        Assert.Equal(52m, D(resumen, "valorEntradas"));
        Assert.Equal(10m, D(resumen, "valorSalidas"));

        var tipos = r.GetProperty("tipos").EnumerateArray().ToDictionary(t => t.GetProperty("tipo").GetString()!);
        Assert.Equal(6, tipos.Count);                                                  // todos los tipos, aunque estén en cero
        Assert.Equal(2, I(tipos["AJUSTE"], "movimientos"));
        Assert.Equal(2, I(tipos["VENTA"], "salidas"));
        Assert.Equal(1, I(tipos["CONSUMO"], "salidas"));
        Assert.Equal(0, I(tipos["COMPRA"], "movimientos"));

        var detalle = Items(r, "detalle");
        Assert.Equal(4, detalle.Count);
        var venta = detalle.Single(x => x.GetProperty("tipo").GetString() == "VENTA");
        Assert.Equal(2, I(venta, "salida"));
        Assert.Equal(JsonValueKind.Null, venta.GetProperty("entrada").ValueKind);
        Assert.Equal(8, I(venta, "existencia"));
        Assert.StartsWith("Recibo", venta.GetProperty("documento").GetString());

        // Filtros
        Assert.Equal(1, I((await MovimientosAsync(db, suc, hoy, "VENTA")).GetProperty("resumen"), "movimientos"));
        var deB = await MovimientosAsync(db, suc, hoy, articulo: b);
        Assert.Equal(2, I(deB.GetProperty("resumen"), "movimientos"));
        Assert.Equal(b, I(deB.GetProperty("articulo"), "articuloId"));

        // Tope del detalle; el resumen sigue con todo
        var conTope = await MovimientosAsync(db, suc, hoy, limite: 3);
        Assert.True(conTope.GetProperty("detalle").GetProperty("truncado").GetBoolean());
        Assert.Equal(3, Items(conTope, "detalle").Count);
        Assert.Equal(4, I(conTope.GetProperty("resumen"), "movimientos"));

        // Otro día: nada
        Assert.Equal(0, I((await JsonAsync(db,
            "SELECT rep.fn_movimientos_inventario(@suc, (@hoy::date - 1), (@hoy::date - 1), NULL, NULL, 200)::text",
            new { suc, hoy })).GetProperty("resumen"), "movimientos"));
    }

    // ---------- REP-09 Consumo interno ----------

    private static Task<JsonElement> ConsumoInternoAsync(DbPrueba db, int? suc, DateTime hoy, string agrupar, int limite = 200) =>
        JsonAsync(db, "SELECT rep.fn_consumo_interno(@suc, @hoy::date, @hoy::date, @agrupar, @limite)::text",
            new { suc, hoy, agrupar, limite });

    [Fact]
    public async Task El_consumo_interno_es_solo_el_de_EGR_02_vigente_por_articulo_y_por_paciente()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var a = await ArticuloAsync(db, costo: 4m);
        var b = await ArticuloAsync(db, costo: 10m);
        var paciente = await PacienteAsync(db);
        var hoy = await HoyAsync(db);
        await Fac.AjusteAsync(db, suc, a, 20);
        await Fac.AjusteAsync(db, suc, b, 20);

        await ConsumoAsync(db, suc, paciente, (a, 2), (b, 1));                    // 8 + 10
        await ConsumoAsync(db, suc, null, (a, 3));                                // 12, sin paciente
        var anulado = await ConsumoAsync(db, suc, paciente, (b, 5));
        await AnularConsumoAsync(db, suc, anulado);
        // Línea no cobrada de un recibo: no es consumo interno en REP-09
        var servicio = await Fac.ServicioAsync(db, 50m);
        await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(servicio), Fac.A(a, 4, noCobrado: true)), 50m);

        var r = await ConsumoInternoAsync(db, suc, hoy, "ARTICULO");
        var resumen = r.GetProperty("resumen");
        Assert.Equal(2, I(resumen, "consumos"));
        Assert.Equal(3, I(resumen, "lineas"));
        Assert.Equal(6, I(resumen, "unidades"));
        Assert.Equal(30m, D(resumen, "valor"));
        Assert.Equal(1, I(r.GetProperty("anulados"), "cantidad"));
        Assert.Equal(50m, D(r.GetProperty("anulados"), "total"));

        var articulos = r.GetProperty("grupos").EnumerateArray().ToList();
        Assert.Equal(2, articulos.Count);
        Assert.Equal(a.ToString(), articulos[0].GetProperty("clave").GetString());   // de mayor a menor valor: 20 y 10
        Assert.Equal(5, I(articulos[0], "unidades"));
        Assert.Equal(20m, D(articulos[0], "valor"));
        Assert.Equal(2, I(articulos[0], "consumos"));

        var pacientes = (await ConsumoInternoAsync(db, suc, hoy, "PACIENTE")).GetProperty("grupos").EnumerateArray().ToList();
        Assert.Equal(2, pacientes.Count);
        Assert.Equal(paciente.ToString(), pacientes[0].GetProperty("clave").GetString());
        Assert.Equal(18m, D(pacientes[0], "valor"));
        Assert.Equal("Sin paciente", pacientes[1].GetProperty("etiqueta").GetString());   // al final
        Assert.Equal(12m, D(pacientes[1], "valor"));

        var conTope = await ConsumoInternoAsync(db, suc, hoy, "ARTICULO", limite: 2);
        Assert.True(conTope.GetProperty("detalle").GetProperty("truncado").GetBoolean());
        Assert.Equal(3, I(conTope.GetProperty("detalle"), "totalFilas"));
    }

    // ---------- REP-10 Artículos más vendidos y consumidos ----------

    private static Task<JsonElement> MasMovidosAsync(DbPrueba db, int? suc, DateTime hoy, int top = 10) =>
        JsonAsync(db, "SELECT rep.fn_articulos_mas_movidos(@suc, @hoy::date, @hoy::date, @top)::text", new { suc, hoy, top });

    [Fact]
    public async Task Mas_vendidos_son_las_lineas_cobradas_y_consumidos_suman_el_consumo_interno_y_las_no_cobradas()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var a = await ArticuloAsync(db, costo: 4m, precio: 10m);
        var b = await ArticuloAsync(db, costo: 2m, precio: 30m);
        var hoy = await HoyAsync(db);
        await Fac.AjusteAsync(db, suc, a, 50);
        await Fac.AjusteAsync(db, suc, b, 50);

        // Vendidos: a 5 (50) y b 2 (60); consumidos: a 1 no cobrada + 2 de consumo, b 4 no cobradas
        await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.A(a, 5), Fac.A(a, 1, noCobrado: true)), 50m);
        await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.A(b, 2), Fac.A(b, 4, noCobrado: true)), 60m);
        await ConsumoAsync(db, suc, null, (a, 2));
        // Lo anulado no cuenta
        var anulado = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.A(b, 9), Fac.A(a, 9, noCobrado: true)), 270m);
        await db.ExecuteAsync("SELECT fac.fn_documento_anular(@suc, @anulado, 'Error en el cliente', @usuario, NULL)",
            new { suc, anulado, usuario = await AdminAsync(db) });
        var consumoAnulado = await ConsumoAsync(db, suc, null, (b, 7));
        await AnularConsumoAsync(db, suc, consumoAnulado);

        var r = await MasMovidosAsync(db, suc, hoy);
        var vendidos = Items(r, "vendidos");
        Assert.Equal(2, vendidos.Count);
        Assert.Equal(a, I(vendidos[0], "articuloId"));                         // por cantidad: 5 antes que 2
        Assert.Equal(1, I(vendidos[0], "posicion"));
        Assert.Equal(5, I(vendidos[0], "cantidad"));
        Assert.Equal(50m, D(vendidos[0], "ingresos"));
        Assert.Equal(2, I(vendidos[1], "cantidad"));
        Assert.Equal(110m, D(r.GetProperty("vendidos").GetProperty("resumen"), "ingresos"));

        var consumidos = Items(r, "consumidos");
        Assert.Equal(2, consumidos.Count);
        Assert.Equal(b, I(consumidos[0], "articuloId"));                       // 4 antes que 3
        Assert.Equal(4, I(consumidos[0], "cantidadNoCobrada"));
        Assert.Equal(0, I(consumidos[0], "cantidadConsumo"));
        Assert.Equal(8m, D(consumidos[0], "valor"));
        Assert.Equal(3, I(consumidos[1], "cantidad"));
        Assert.Equal(2, I(consumidos[1], "cantidadConsumo"));
        Assert.Equal(1, I(consumidos[1], "cantidadNoCobrada"));
        Assert.Equal(12m, D(consumidos[1], "valor"));
        Assert.Equal(7, I(r.GetProperty("consumidos").GetProperty("resumen"), "unidades"));
    }

    [Fact]
    public async Task El_ranking_corta_en_el_tope_pedido_y_el_resumen_cuenta_todos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var hoy = await HoyAsync(db);
        var lineas = new List<Dictionary<string, object?>>();
        for (var i = 1; i <= 11; i++)
        {
            var articulo = await ArticuloAsync(db, precio: 1m);
            await Fac.AjusteAsync(db, suc, articulo, 20);
            lineas.Add(Fac.A(articulo, i));
        }
        await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json([.. lineas]), 66m);   // 1 + 2 + … + 11

        var r = await MasMovidosAsync(db, suc, hoy, 10);
        var vendidos = Items(r, "vendidos");
        Assert.Equal(10, vendidos.Count);
        Assert.Equal(11, I(vendidos[0], "cantidad"));
        Assert.Equal(2, I(vendidos[9], "cantidad"));
        Assert.Equal(11, I(r.GetProperty("vendidos").GetProperty("resumen"), "articulos"));
        Assert.Equal(10, I(r, "top"));
    }

    // ---------- Validaciones ----------

    [Fact]
    public async Task Validaciones_de_los_reportes_de_inventario()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var hoy = await HoyAsync(db);

        Assert.Equal("51803", await ErrorAsync(db, "SELECT rep.fn_movimientos_inventario(@suc, @hoy::date, (@hoy::date - 1), NULL, NULL, 200)", new { suc, hoy }));
        Assert.Equal("51809", await ErrorAsync(db, "SELECT rep.fn_movimientos_inventario(@suc, @hoy::date, @hoy::date, 'TRASPASO', NULL, 200)", new { suc, hoy }));
        Assert.Equal("51811", await ErrorAsync(db, "SELECT rep.fn_movimientos_inventario(@suc, @hoy::date, @hoy::date, NULL, -1, 200)", new { suc, hoy }));
        Assert.Equal("51803", await ErrorAsync(db, "SELECT rep.fn_consumo_interno(@suc, NULL, @hoy::date, 'ARTICULO', 200)", new { suc, hoy }));
        Assert.Equal("51805", await ErrorAsync(db, "SELECT rep.fn_consumo_interno(@suc, @hoy::date, @hoy::date, 'MEDICO', 200)", new { suc, hoy }));
        Assert.Equal("51810", await ErrorAsync(db, "SELECT rep.fn_articulos_mas_movidos(@suc, @hoy::date, @hoy::date, 15)", new { suc, hoy }));
        Assert.Equal("51803", await ErrorAsync(db, "SELECT rep.fn_articulos_mas_movidos(@suc, @hoy::date, (@hoy::date - 1), 10)", new { suc, hoy }));
    }

    // ---------- DSH-01 ----------

    private static Task<JsonElement> DashboardAsync(DbPrueba db, int suc, int usuario, bool bloques = true, bool soloMias = true) =>
        JsonAsync(db, "SELECT rep.fn_dashboard(@suc, @usuario, @b, @b, @b, @b, @soloMias, 100, 10)::text",
            new { suc, usuario, b = bloques, soloMias });

    internal static Task<int> MedicoAsync(DbPrueba db) =>
        db.ScalarAsync<int>("INSERT INTO cat.medico (nombre) VALUES (@n) RETURNING medico_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico("med") });

    /// <summary>Cita de hoy en la sucursal (inserción directa, a la hora dada).</summary>
    internal static Task<int> CitaHoyAsync(DbPrueba db, int suc, int paciente, int medico, int hora, string estado = "PROGRAMADA") =>
        db.ScalarAsync<int>(
            """
            INSERT INTO pac.cita (sucursal_id, paciente_id, medico_id, inicio, fin, estado, motivo_cancelacion)
            VALUES (@suc, @paciente, @medico, cfg.fn_ahora()::date + make_interval(hours => @hora),
                    cfg.fn_ahora()::date + make_interval(hours => @hora, mins => 30), @estado,
                    CASE WHEN @estado = 'CANCELADA' THEN 'No vino' END)
            RETURNING cita_id
            """, new { suc, paciente, medico, hora, estado });

    [Fact]
    public async Task El_dashboard_trae_ingresos_del_dia_y_del_mes_citas_existencias_bajo_minimo_y_el_CAI()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var usuario = await AdminAsync(db);
        var servicio = await Fac.ServicioAsync(db, 100m);
        var articulo = await ArticuloAsync(db);
        await db.ExecuteAsync("UPDATE cat.articulo SET existencia_minima = 5 WHERE articulo_id = @articulo", new { articulo });
        await Fac.AjusteAsync(db, suc, articulo, 2);
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);

        await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(servicio)), 100m);
        var anulado = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(servicio, 2)), 200m);
        await db.ExecuteAsync("SELECT fac.fn_documento_anular(@suc, @anulado, 'Error en el cliente', @usuario, NULL)",
            new { suc, anulado, usuario });
        await Fac.EmitirAsync(db, otra, "RECIBO", Fac.Json(Fac.S(servicio, 3)), 300m);   // otra sucursal: no cuenta
        await CitaHoyAsync(db, suc, paciente, medico, 9);
        await CitaHoyAsync(db, suc, paciente, medico, 10, "CANCELADA");
        await CitaHoyAsync(db, otra, paciente, medico, 11);

        var r = await DashboardAsync(db, suc, usuario, soloMias: false);
        var ingresos = r.GetProperty("ingresos");
        Assert.Equal(100m, D(ingresos.GetProperty("dia"), "ingresos"));      // sin el anulado ni la otra sucursal
        Assert.Equal(1, I(ingresos.GetProperty("dia"), "documentos"));
        Assert.Equal(100m, D(ingresos.GetProperty("mes"), "ingresos"));

        var citas = r.GetProperty("citas");
        Assert.Equal(2, I(citas, "total"));
        Assert.Equal(1, I(citas, "programadas"));
        Assert.Equal(1, I(citas, "canceladas"));
        Assert.Equal(2, citas.GetProperty("items").GetArrayLength());

        var existencias = r.GetProperty("existencias");
        Assert.Equal(1, I(existencias, "bajoMinimo"));                        // la única con existencia positiva bajo el mínimo
        Assert.Equal(0, I(existencias, "agotados"));                          // sucursal nueva: nada se movió hasta agotarse (V042)
        Assert.Single(existencias.GetProperty("items").EnumerateArray());

        // Un artículo que entró y salió de la sucursal sí cuenta como agotado
        var vendido = await ArticuloAsync(db);
        await Fac.AjusteAsync(db, suc, vendido, 1);
        await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.A(vendido, 1)), 10m);
        var conAgotado = (await DashboardAsync(db, suc, usuario, soloMias: false)).GetProperty("existencias");
        Assert.Equal(1, I(conAgotado, "agotados"));
        Assert.Equal(vendido, I(conAgotado.GetProperty("items")[0], "articuloId"));   // primero los agotados

        var cai = r.GetProperty("cai");
        Assert.Equal(JsonValueKind.Null, cai.GetProperty("activo").ValueKind);
        await Fac.CaiAsync(db, suc, inicial: 1, final: 100, siguiente: 90, diasParaVencer: 10);
        var activo = (await DashboardAsync(db, suc, usuario)).GetProperty("cai").GetProperty("activo");
        Assert.Equal(90, I(activo, "numeroSiguiente"));
        Assert.Equal(100, I(activo, "rangoFinal"));

        // Bloques sin permiso: null
        var sinBloques = await DashboardAsync(db, suc, usuario, bloques: false);
        foreach (var bloque in new[] { "ingresos", "citas", "existencias", "cai" })
            Assert.Equal(JsonValueKind.Null, sinBloques.GetProperty(bloque).ValueKind);
    }

    [Fact]
    public async Task Solo_mis_citas_filtra_por_el_medico_ligado_al_usuario_y_sin_medico_ligado_no_filtra()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var paciente = await PacienteAsync(db);
        var mio = await MedicoAsync(db);
        var otro = await MedicoAsync(db);
        await CitaHoyAsync(db, suc, paciente, mio, 9);
        await CitaHoyAsync(db, suc, paciente, otro, 10);
        var usuario = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123", sucursales: [suc]);

        // Sin médico ligado: todas, aunque pida solo las suyas
        var sinMedico = (await DashboardAsync(db, suc, usuario)).GetProperty("citas");
        Assert.False(sinMedico.GetProperty("medicoUsuario").GetBoolean());
        Assert.False(sinMedico.GetProperty("soloMias").GetBoolean());
        Assert.Equal(2, I(sinMedico, "total"));

        await db.ExecuteAsync("UPDATE seg.usuario SET medico_id = @mio WHERE usuario_id = @usuario", new { mio, usuario });
        var mias = (await DashboardAsync(db, suc, usuario)).GetProperty("citas");
        Assert.True(mias.GetProperty("medicoUsuario").GetBoolean());
        Assert.True(mias.GetProperty("soloMias").GetBoolean());
        Assert.Equal(1, I(mias, "total"));
        Assert.Single(mias.GetProperty("items").EnumerateArray());

        var todas = (await DashboardAsync(db, suc, usuario, soloMias: false)).GetProperty("citas");
        Assert.False(todas.GetProperty("soloMias").GetBoolean());
        Assert.Equal(2, I(todas, "total"));
    }
}
