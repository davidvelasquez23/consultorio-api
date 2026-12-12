using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Reportes REP-01 a REP-06 en la base (Fase 8A). Cada prueba trabaja en sucursales de prueba creadas en su transacción,
/// con sus propios documentos, gastos y movimientos, así los datos reales no cambian los resultados. Todo se revierte.
/// </summary>
public sealed class ReportesBaseTests
{
    private const string Anular = "SELECT fac.fn_documento_anular(@suc, @id, 'Error en el cliente', @usuario, NULL)";

    private static Task<int> AdminAsync(DbPrueba db) => InventarioBaseTests.UsuarioAdminAsync(db);

    private static Task<DateTime> HoyAsync(DbPrueba db) => db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()::date");

    private static async Task<JsonElement> JsonAsync(DbPrueba db, string sql, object parametros)
    {
        using var doc = JsonDocument.Parse(await db.ScalarAsync<string>(sql, parametros));
        return doc.RootElement.Clone();
    }

    private static Task<JsonElement> IngresosAsync(DbPrueba db, int? suc, DateTime hoy, string agrupar, string? tipo = null) =>
        JsonAsync(db, "SELECT rep.fn_ingresos(@suc, @hoy::date, @hoy::date, @tipo, @agrupar)::text", new { suc, hoy, tipo, agrupar });

    private static decimal D(JsonElement e, string propiedad) => e.GetProperty(propiedad).GetDecimal();

    private static int I(JsonElement e, string propiedad) => e.GetProperty(propiedad).GetInt32();

    private static async Task AnularAsync(DbPrueba db, int suc, int id) =>
        await db.ExecuteAsync(Anular, new { suc, id, usuario = await AdminAsync(db) });

    private static async Task<string> ErrorAsync(DbPrueba db, string sql, object parametros) =>
        (await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, parametros))).SqlState;

    private static Task<int> MedicoAsync(DbPrueba db) =>
        db.ScalarAsync<int>("INSERT INTO cat.medico (nombre) VALUES (@n) RETURNING medico_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico("med") });

    private static Task<int> PacienteAsync(DbPrueba db) =>
        db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES (@n, 'Prueba', DATE '1990-05-10', 'F') RETURNING paciente_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico("pac") });

    private static Task<int> FormaAsync(DbPrueba db, string nombre) =>
        db.ScalarAsync<int>("SELECT forma_pago_id FROM cat.forma_pago WHERE nombre = @nombre", new { nombre });

    private static async Task<int> EmitirConPagosAsync(DbPrueba db, int suc, string tipo, string lineas, string pagos,
        int? paciente = null, int? medico = null) =>
        await db.ScalarAsync<int>(Fac.Emitir, await Fac.ParametrosAsync(db, suc, tipo, lineas, pagos, paciente: paciente, medico: medico));

    private static async Task<int> ConsumoAsync(DbPrueba db, int suc, int articulo, int cantidad, int? paciente = null) =>
        await db.ScalarAsync<int>(
            "SELECT egr.fn_consumo_registrar(@suc, @paciente, NULL, NULL, @lineas::jsonb, @usuario, NULL)",
            new
            {
                suc, paciente, usuario = await AdminAsync(db),
                lineas = JsonSerializer.Serialize(new[] { new { articulo_id = articulo, cantidad } })
            });

    // ---------- REP-01 Ingresos ----------

    [Fact]
    public async Task Los_ingresos_excluyen_los_anulados_y_el_ISV_de_los_recibos_va_aparte_sin_sumar_a_los_ingresos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await Fac.FijarParametroAsync(db, "RECIBO_CALCULA_ISV", "SI");
        var suc = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        var exento = await Fac.ServicioAsync(db, 100m);
        var gravado = await Fac.ServicioAsync(db, 200m, "ISV15");
        var hoy = await HoyAsync(db);

        await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(exento), Fac.S(gravado)), 330m);   // 300 + ISV 30
        await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(gravado)), 230m);                   // 200 + ISV 30
        var anulada = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(exento)), 100m);
        await AnularAsync(db, suc, anulada);

        var r = await IngresosAsync(db, suc, hoy, "TIPO");
        var resumen = r.GetProperty("resumen");
        Assert.Equal(2, I(resumen, "documentos"));
        Assert.Equal(300m, D(resumen, "ingresosFacturas"));
        Assert.Equal(200m, D(resumen, "ingresosRecibos"));
        Assert.Equal(500m, D(resumen, "ingresos"));               // sin ISV: ni el de facturas ni el de recibos
        Assert.Equal(30m, D(resumen, "isvFacturas"));
        Assert.Equal(30m, D(resumen, "isvRecibos"));              // aparte
        Assert.Equal(560m, D(resumen, "cobrado"));
        Assert.Equal(1, I(r.GetProperty("anulados"), "cantidad"));
        Assert.Equal(100m, D(r.GetProperty("anulados"), "total"));

        var grupos = r.GetProperty("grupos").EnumerateArray().ToDictionary(g => g.GetProperty("clave").GetString()!);
        Assert.Equal(300m, D(grupos["FACTURA"], "ingresos"));
        Assert.Equal(1, I(grupos["FACTURA"], "documentos"));
        Assert.Equal(200m, D(grupos["RECIBO"], "ingresos"));
        Assert.Equal(30m, D(grupos["RECIBO"], "isvRecibos"));
        Assert.Equal(0m, D(grupos["RECIBO"], "isvFacturas"));

        // Solo recibos
        var recibos = await IngresosAsync(db, suc, hoy, "DIA", "RECIBO");
        Assert.Equal(200m, D(recibos.GetProperty("resumen"), "ingresos"));
        Assert.Equal(0m, D(recibos.GetProperty("resumen"), "isvFacturas"));
        Assert.Single(recibos.GetProperty("grupos").EnumerateArray());
    }

    [Fact]
    public async Task Por_forma_de_pago_suma_lo_cobrado_y_por_servicio_y_medico_cuadra_con_los_ingresos_sin_las_no_cobradas()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await Fac.FijarParametroAsync(db, "RECIBO_CALCULA_ISV", "SI");
        var suc = await db.CrearSucursalAsync();
        var gravado = await Fac.ServicioAsync(db, 200m, "ISV15");
        var articulo = await Fac.ArticuloAsync(db, precio: 50m, impuesto: "EXENTO", costo: 4m);
        await Fac.AjusteAsync(db, suc, articulo, 10);
        var medico = await MedicoAsync(db);
        var hoy = await HoyAsync(db);
        var efectivo = await Fac.EfectivoAsync(db);
        var tarjeta = await FormaAsync(db, "Tarjeta");

        // Recibo con médico: servicio 200 + ISV 30, artículo cobrado 2 × 50 y el mismo artículo no cobrado (no es ingreso)
        await EmitirConPagosAsync(db, suc, "RECIBO",
            Fac.Json(Fac.S(gravado), Fac.A(articulo, 2), Fac.A(articulo, 1, noCobrado: true)),
            Fac.Pagos((efectivo, 130m), (tarjeta, 200m)), medico: medico);
        // Recibo sin médico, en efectivo
        await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.A(articulo, 1)), 50m);

        var resumen = (await IngresosAsync(db, suc, hoy, "TIPO")).GetProperty("resumen");
        Assert.Equal(350m, D(resumen, "ingresos"));
        Assert.Equal(380m, D(resumen, "cobrado"));

        var formas = (await IngresosAsync(db, suc, hoy, "FORMA_PAGO")).GetProperty("grupos").EnumerateArray()
            .ToDictionary(g => g.GetProperty("etiqueta").GetString()!);
        Assert.Equal(180m, D(formas["Efectivo"], "cobrado"));      // ISV incluido
        Assert.Equal(2, I(formas["Efectivo"], "documentos"));
        Assert.Equal(200m, D(formas["Tarjeta"], "cobrado"));
        Assert.Equal(D(resumen, "cobrado"), formas.Values.Sum(g => D(g, "cobrado")));

        var items = (await IngresosAsync(db, suc, hoy, "SERVICIO")).GetProperty("grupos").EnumerateArray().ToList();
        Assert.Equal(D(resumen, "ingresos"), items.Sum(g => D(g, "ingresos")));
        var art = items.Single(g => g.GetProperty("tipo").GetString() == "ARTICULO");
        Assert.Equal(3, I(art, "cantidad"));                       // 2 + 1 cobrados; la no cobrada no cuenta
        Assert.Equal(150m, D(art, "ingresos"));

        var medicos = (await IngresosAsync(db, suc, hoy, "MEDICO")).GetProperty("grupos").EnumerateArray().ToList();
        Assert.Equal(2, medicos.Count);
        Assert.Equal(300m, D(medicos[0], "ingresos"));             // primero los médicos, al final "Sin médico"
        Assert.Equal("Sin médico", medicos[1].GetProperty("etiqueta").GetString());
        Assert.Equal(50m, D(medicos[1], "ingresos"));
    }

    [Fact]
    public async Task Cada_sucursal_ve_solo_lo_suyo_y_todas_las_incluye()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var a = await db.CrearSucursalAsync();
        var b = await db.CrearSucursalAsync();
        var servicio = await Fac.ServicioAsync(db, 100m);
        var hoy = await HoyAsync(db);
        var antes = D((await IngresosAsync(db, null, hoy, "TIPO")).GetProperty("resumen"), "ingresos");

        await Fac.EmitirAsync(db, a, "RECIBO", Fac.Json(Fac.S(servicio)), 100m);
        await Fac.EmitirAsync(db, b, "RECIBO", Fac.Json(Fac.S(servicio, 3)), 300m);

        Assert.Equal(100m, D((await IngresosAsync(db, a, hoy, "TIPO")).GetProperty("resumen"), "ingresos"));
        Assert.Equal(300m, D((await IngresosAsync(db, b, hoy, "TIPO")).GetProperty("resumen"), "ingresos"));
        var todas = await IngresosAsync(db, null, hoy, "TIPO");
        Assert.Equal(antes + 400m, D(todas.GetProperty("resumen"), "ingresos"));
        Assert.Equal("Todas las sucursales", todas.GetProperty("sucursal").GetProperty("nombre").GetString());
    }

    // ---------- REP-02 Egresos ----------

    [Fact]
    public async Task Los_egresos_son_los_vigentes_de_los_cuatro_origenes_con_grupos_y_detalle_con_tope()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var categoria = await EgresosBaseTests.CategoriaAsync(db);
        var proveedor = await ComprasBaseTests.ProveedorAsync(db);
        var articulo = await Fac.ArticuloAsync(db, costo: 4m);
        var hoy = await HoyAsync(db);

        await EgresosBaseTests.GastoAsync(db, suc, categoria, 50m, proveedor: proveedor);
        var anulado = await EgresosBaseTests.GastoAsync(db, suc, categoria, 70m);
        await db.ExecuteAsync("SELECT egr.fn_gasto_anular(@suc, @anulado, 'Duplicado', @usuario, NULL)",
            new { suc, anulado, usuario = await AdminAsync(db) });
        await ComprasBaseTests.CompraAsync(db, suc, proveedor, "F-" + DbPrueba.NombreUnico()[..8], (articulo, 10, 40m));
        await ConsumoAsync(db, suc, articulo, 2);

        const string sql = "SELECT rep.fn_egresos(@suc, @hoy::date, @hoy::date, @origen, NULL, NULL, @agrupar, @limite)::text";
        var r = await JsonAsync(db, sql, new { suc, hoy, origen = (string?)null, agrupar = "ORIGEN", limite = 200 });
        var resumen = r.GetProperty("resumen");
        Assert.Equal(3, I(resumen, "cantidad"));                  // el gasto anulado no está
        Assert.Equal(98m, D(resumen, "total"));                  // 50 + 40 + 2 × 4 (costo promedio de la compra)
        var porOrigen = resumen.GetProperty("porOrigen").EnumerateArray().ToDictionary(o => o.GetProperty("origen").GetString()!);
        Assert.Equal(50m, D(porOrigen["MANUAL"], "total"));
        Assert.Equal(40m, D(porOrigen["COMPRA"], "total"));
        Assert.Equal(8m, D(porOrigen["CONSUMO"], "total"));
        Assert.Equal(0m, D(porOrigen["DOCUMENTO"], "total"));

        var porProveedor = (await JsonAsync(db, sql, new { suc, hoy, origen = (string?)null, agrupar = "PROVEEDOR", limite = 200 }))
            .GetProperty("grupos").EnumerateArray().ToList();
        Assert.Equal(90m, D(porProveedor[0], "total"));            // gasto y compra del proveedor
        Assert.Equal("Sin proveedor", porProveedor[1].GetProperty("etiqueta").GetString());

        var manual = await JsonAsync(db, sql, new { suc, hoy, origen = "MANUAL", agrupar = "CATEGORIA", limite = 1 });
        Assert.Equal(50m, D(manual.GetProperty("resumen"), "total"));
        var detalle = await JsonAsync(db, sql, new { suc, hoy, origen = (string?)null, agrupar = "FECHA", limite = 1 });
        Assert.Equal(1, detalle.GetProperty("detalle").GetProperty("items").GetArrayLength());
        Assert.Equal(3, I(detalle.GetProperty("detalle"), "totalFilas"));
        Assert.True(detalle.GetProperty("detalle").GetProperty("truncado").GetBoolean());
    }

    // ---------- REP-03 Utilidad ----------

    [Fact]
    public async Task La_utilidad_resta_gastos_manuales_y_compras_y_el_consumo_es_informativo_y_la_foto_usa_la_misma_consulta()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await Fac.FijarParametroAsync(db, "RECIBO_CALCULA_ISV", "SI");
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var gravado = await Fac.ServicioAsync(db, 200m, "ISV15");
        var categoria = await EgresosBaseTests.CategoriaAsync(db);
        var proveedor = await ComprasBaseTests.ProveedorAsync(db);
        var articulo = await Fac.ArticuloAsync(db, precio: 50m, impuesto: "EXENTO", costo: 4m);
        var hoy = await HoyAsync(db);

        await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(gravado)), 230m);                // ingreso 200, ISV 30
        await EgresosBaseTests.GastoAsync(db, suc, categoria, 50m);
        await ComprasBaseTests.CompraAsync(db, suc, proveedor, "F-" + DbPrueba.NombreUnico()[..8], (articulo, 10, 40m));
        await ConsumoAsync(db, suc, articulo, 2);                                                  // 8 al costo
        await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(gravado), Fac.A(articulo, 1, noCobrado: true)), 230m); // +200, no cobrado 4
        await Fac.EmitirAsync(db, otra, "RECIBO", Fac.Json(Fac.S(gravado)), 230m);

        var r = await JsonAsync(db, "SELECT rep.fn_utilidad(@suc, @hoy::date, @hoy::date)::text", new { suc, hoy });
        var mes = Assert.Single(r.GetProperty("meses").EnumerateArray());
        Assert.Equal(400m, D(mes, "ingresos"));
        Assert.Equal(60m, D(mes, "isvRecibos"));
        Assert.Equal(50m, D(mes, "gastosManuales"));
        Assert.Equal(40m, D(mes, "compras"));
        Assert.Equal(310m, D(mes, "utilidad"));                    // 400 − 50 − 40; el consumo no se resta
        Assert.Equal(8m, D(mes, "consumoInterno"));
        Assert.Equal(4m, D(mes, "insumosNoCobrados"));
        Assert.Equal(12m, D(mes, "consumoInsumos"));
        Assert.Equal(D(mes, "utilidad"), D(r.GetProperty("total"), "utilidad"));

        // Varios meses: los meses sin movimiento salen en cero
        var anio = await JsonAsync(db, "SELECT rep.fn_utilidad(@suc, (@hoy::date - interval '2 months')::date, @hoy::date)::text",
            new { suc, hoy });
        Assert.Equal(3, anio.GetProperty("meses").GetArrayLength());
        Assert.Equal(0m, D(anio.GetProperty("meses")[0], "ingresos"));
        Assert.Equal(310m, D(anio.GetProperty("total"), "utilidad"));

        // Foto del cierre: por sucursal igual que la pantalla, y el consolidado es la suma de las sucursales
        var foto = await JsonAsync(db, "SELECT rep.fn_utilidad_mes_json(@a, @m)::text", new { a = hoy.Year, m = hoy.Month });
        var sucursales = foto.GetProperty("sucursales").EnumerateArray().ToList();
        var deSuc = sucursales.Single(s => I(s, "sucursalId") == suc);
        foreach (var campo in new[] { "ingresos", "isvRecibos", "gastosManuales", "compras", "utilidad", "consumoInsumos" })
            Assert.Equal(D(mes, campo), D(deSuc, campo));
        Assert.Equal(200m, D(sucursales.Single(s => I(s, "sucursalId") == otra), "ingresos"));
        foreach (var campo in new[] { "ingresos", "utilidad", "compras", "gastosManuales" })
            Assert.Equal(sucursales.Sum(s => D(s, campo)), D(foto.GetProperty("consolidado"), campo));
        var todas = await JsonAsync(db, "SELECT rep.fn_utilidad(NULL, @hoy::date, @hoy::date)::text", new { hoy });
        Assert.Equal(D(foto.GetProperty("consolidado"), "utilidad"), D(todas.GetProperty("total"), "utilidad"));
    }

    // ---------- REP-04 Contador ----------

    [Fact]
    public async Task El_reporte_del_contador_va_por_CAI_con_las_anuladas_en_cero_y_los_saltos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await Fac.FijarParametroAsync(db, "RECIBO_CALCULA_ISV", "SI");
        var suc = await db.CrearSucursalAsync();
        var cai1 = await Fac.CaiAsync(db, suc, inicial: 1, final: 100);
        var servicio = await Fac.ServicioAsync(db, 100m, "ISV15");
        var hoy = await HoyAsync(db);

        var f1 = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(servicio)), 115m);      // 1
        var f2 = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(servicio, 2)), 230m);   // 2, se anula
        await db.ExecuteAsync("UPDATE cfg.cai SET numero_siguiente = 6 WHERE cai_id = @cai1", new { cai1 }); // salto 3–5
        await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(servicio)), 115m);              // 6
        await AnularAsync(db, suc, f2);
        // Un CAI nuevo en la misma sucursal (el anterior queda inactivo)
        await db.ExecuteAsync("UPDATE cfg.cai SET activo = false WHERE cai_id = @cai1", new { cai1 });
        var cai2 = await Fac.CaiAsync(db, suc, inicial: 101, final: 200);
        await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(servicio)), 115m);              // 101
        // Un recibo no entra en REP-04
        await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(servicio)), 115m);

        var r = await JsonAsync(db, "SELECT rep.fn_contador_sar(@suc, @a, @m)::text", new { suc, a = hoy.Year, m = hoy.Month });
        var cais = r.GetProperty("cais").EnumerateArray().ToDictionary(c => I(c, "caiId"));
        Assert.Equal(2, cais.Count);
        var c1 = cais[cai1];
        var est = await db.ScalarAsync<string>("SELECT establecimiento FROM cfg.sucursal WHERE sucursal_id = @suc", new { suc });
        Assert.Equal(3, I(c1, "emitidas"));
        Assert.Equal(2, I(c1, "vigentes"));
        Assert.Equal(1, I(c1, "anuladas"));
        Assert.Equal($"{est}-001-01-00000001", c1.GetProperty("primerNumero").GetString());
        Assert.Equal($"{est}-001-01-00000006", c1.GetProperty("ultimoNumero").GetString());
        Assert.Equal($"{est}-001-01-00000001", c1.GetProperty("rangoDesde").GetString());
        Assert.Equal(200m, D(c1, "gravado15"));
        Assert.Equal(30m, D(c1, "isv15"));
        Assert.Equal(230m, D(c1, "total"));
        var salto = Assert.Single(c1.GetProperty("saltos").EnumerateArray());
        Assert.Equal($"{est}-001-01-00000003", salto.GetProperty("desde").GetString());
        Assert.Equal($"{est}-001-01-00000005", salto.GetProperty("hasta").GetString());
        Assert.Equal(3, I(salto, "cantidad"));
        Assert.Empty(cais[cai2].GetProperty("saltos").EnumerateArray());
        Assert.Equal(1, I(cais[cai2], "emitidas"));

        var facturas = r.GetProperty("facturas").EnumerateArray().ToList();
        Assert.Equal(4, facturas.Count);
        var anulada = facturas.Single(f => I(f, "documentoId") == f2);
        Assert.Equal("ANULADO", anulada.GetProperty("estado").GetString());
        foreach (var campo in new[] { "exento", "gravado15", "isv15", "total" })
            Assert.Equal(0m, D(anulada, campo));
        Assert.Equal(115m, D(facturas.Single(f => I(f, "documentoId") == f1), "total"));
        Assert.Equal(4, I(r.GetProperty("totales"), "emitidas"));
        Assert.Equal(345m, D(r.GetProperty("totales"), "total"));

        // Otra sucursal no ve estas facturas
        var otra = await db.CrearSucursalAsync();
        var vacio = await JsonAsync(db, "SELECT rep.fn_contador_sar(@otra, @a, @m)::text", new { otra, a = hoy.Year, m = hoy.Month });
        Assert.Empty(vacio.GetProperty("cais").EnumerateArray());
        Assert.Equal(0, I(vacio.GetProperty("totales"), "emitidas"));
    }

    // ---------- REP-05 Recibos ----------

    [Fact]
    public async Task Los_recibos_indican_si_un_salto_coincide_con_un_cambio_de_correlativo_en_CFG03()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await Fac.FijarParametroAsync(db, "RECIBO_CALCULA_ISV", "SI");
        var suc = await db.CrearSucursalAsync();
        var gravado = await Fac.ServicioAsync(db, 100m, "ISV15");
        var hoy = await HoyAsync(db);
        var recibo = await db.ScalarAsync<int>("SELECT tipo_documento_id FROM cfg.tipo_documento WHERE codigo = 'RECIBO'");
        var admin = await AdminAsync(db);

        var r1 = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(gravado)), 115m);
        var n1 = await db.ScalarAsync<int>("SELECT numero FROM fac.documento WHERE documento_id = @r1", new { r1 });
        // CFG-03 sube el correlativo: n1+1 a n1+3 quedan sin usar y el cambio queda registrado
        await db.ExecuteAsync("SELECT cfg.fn_tipo_documento_editar(@recibo, 'Recibo interno', NULL, @numero, @admin, NULL)",
            new { recibo, numero = n1 + 4, admin });
        var r2 = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(gravado)), 115m);
        // Un salto sin cambio registrado (simulado)
        await db.ExecuteAsync("UPDATE cfg.tipo_documento SET numero_siguiente = numero_siguiente + 2 WHERE tipo_documento_id = @recibo",
            new { recibo });
        var r3 = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(gravado)), 115m);
        await AnularAsync(db, suc, r3);

        var r = await JsonAsync(db, "SELECT rep.fn_recibos(@suc, @a, @m)::text", new { suc, a = hoy.Year, m = hoy.Month });
        var tipo = Assert.Single(r.GetProperty("tipos").EnumerateArray());
        Assert.Equal(3, I(tipo, "emitidos"));
        Assert.Equal(1, I(tipo, "anulados"));
        Assert.Equal(200m, D(tipo, "ingresos"));
        Assert.Equal(30m, D(tipo, "isv"));                         // el ISV de los recibos, aparte
        Assert.Equal(230m, D(tipo, "total"));

        var saltos = tipo.GetProperty("saltos").EnumerateArray().Where(s => I(s, "desde") > n1).ToList();
        Assert.Equal(2, saltos.Count);
        Assert.Equal(n1 + 1, I(saltos[0], "desde"));
        Assert.Equal(n1 + 3, I(saltos[0], "hasta"));
        Assert.True(saltos[0].GetProperty("coincideCambio").GetBoolean());
        Assert.Equal(n1 + 1, I(saltos[0].GetProperty("cambio"), "valorAnterior"));
        Assert.Equal(n1 + 4, I(saltos[0].GetProperty("cambio"), "valorNuevo"));
        Assert.Equal(n1 + 5, I(saltos[1], "desde"));
        Assert.Equal(n1 + 6, I(saltos[1], "hasta"));
        Assert.False(saltos[1].GetProperty("coincideCambio").GetBoolean());

        var anulado = r.GetProperty("recibos").EnumerateArray().Single(x => I(x, "documentoId") == r3);
        Assert.Equal(0m, D(anulado, "total"));
        Assert.Equal(115m, D(r.GetProperty("recibos").EnumerateArray().Single(x => I(x, "documentoId") == r2), "total"));
    }

    [Fact]
    public async Task Los_saltos_de_los_recibos_son_de_la_serie_completa_y_un_recibo_de_otra_sucursal_no_es_salto()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var a = await db.CrearSucursalAsync();
        var b = await db.CrearSucursalAsync();
        var servicio = await Fac.ServicioAsync(db, 100m);
        var hoy = await HoyAsync(db);

        var r1 = await Fac.EmitirAsync(db, a, "RECIBO", Fac.Json(Fac.S(servicio)), 100m);
        await Fac.EmitirAsync(db, b, "RECIBO", Fac.Json(Fac.S(servicio)), 100m);
        await Fac.EmitirAsync(db, a, "RECIBO", Fac.Json(Fac.S(servicio)), 100m);
        var n1 = await db.ScalarAsync<int>("SELECT numero FROM fac.documento WHERE documento_id = @r1", new { r1 });

        var r = await JsonAsync(db, "SELECT rep.fn_recibos(@a, @y, @m)::text", new { a, y = hoy.Year, m = hoy.Month });
        Assert.Equal(2, r.GetProperty("recibos").GetArrayLength());       // solo los de la sucursal
        var tipo = r.GetProperty("tipos")[0];
        Assert.DoesNotContain(tipo.GetProperty("saltos").EnumerateArray(), s => I(s, "desde") > n1);
    }

    // ---------- REP-06 Historial financiero ----------

    [Fact]
    public async Task El_historial_financiero_trae_documentos_pagos_e_insumos_del_paciente_y_su_impresion_queda_en_la_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var paciente = await PacienteAsync(db);
        var otroPaciente = await PacienteAsync(db);
        var servicio = await Fac.ServicioAsync(db, 100m);
        var articulo = await Fac.ArticuloAsync(db, precio: 50m, impuesto: "EXENTO", costo: 4m);
        await Fac.AjusteAsync(db, suc, articulo, 10);
        var hoy = await HoyAsync(db);
        var efectivo = await Fac.EfectivoAsync(db);
        var tarjeta = await FormaAsync(db, "Tarjeta");

        await EmitirConPagosAsync(db, suc, "RECIBO", Fac.Json(Fac.S(servicio, 3)), Fac.Pagos((efectivo, 100m), (tarjeta, 200m)),
            paciente: paciente);
        var anulado = await EmitirConPagosAsync(db, suc, "RECIBO", Fac.Json(Fac.S(servicio)), Fac.Pagos((efectivo, 100m)),
            paciente: paciente);
        await AnularAsync(db, suc, anulado);
        await EmitirConPagosAsync(db, suc, "RECIBO", Fac.Json(Fac.S(servicio)), Fac.Pagos((efectivo, 100m)), paciente: otroPaciente);
        await ConsumoAsync(db, suc, articulo, 2, paciente);

        const string sql = "SELECT rep.fn_historial_financiero(@suc, @paciente, @hoy::date, @hoy::date, @limite)::text";
        var r = await JsonAsync(db, sql, new { suc, paciente, hoy, limite = 200 });
        var docs = r.GetProperty("documentos");
        Assert.Equal(2, I(docs, "totalFilas"));                    // el anulado se muestra, marcado
        Assert.Contains(docs.GetProperty("items").EnumerateArray(), d => d.GetProperty("estado").GetString() == "ANULADO");
        var pagado = docs.GetProperty("items").EnumerateArray().Single(d => d.GetProperty("estado").GetString() == "VIGENTE");
        Assert.Equal(2, pagado.GetProperty("pagos").GetArrayLength());
        var totales = r.GetProperty("totales");
        Assert.Equal(300m, D(totales, "total"));                   // el anulado no suma
        Assert.Equal(1, I(totales, "documentos"));
        Assert.Equal(1, I(totales, "anulados"));
        var pagos = totales.GetProperty("pagos").EnumerateArray().ToDictionary(p => p.GetProperty("formaPago").GetString()!);
        Assert.Equal(100m, D(pagos["Efectivo"], "monto"));
        Assert.Equal(200m, D(pagos["Tarjeta"], "monto"));
        Assert.Equal(8m, D(totales, "insumos"));
        var consumo = Assert.Single(r.GetProperty("consumos").GetProperty("items").EnumerateArray());
        Assert.Equal(2, I(consumo.GetProperty("lineas")[0], "cantidad"));

        // Con tope
        var tope = await JsonAsync(db, sql, new { suc, paciente, hoy, limite = 1 });
        Assert.True(tope.GetProperty("documentos").GetProperty("truncado").GetBoolean());
        Assert.Equal(1, tope.GetProperty("documentos").GetProperty("items").GetArrayLength());

        // Impresión: queda en la bitácora con el paciente y los filtros, sin montos
        var admin = await AdminAsync(db);
        var impreso = await JsonAsync(db,
            "SELECT rep.fn_historial_financiero_imprimir(@suc, @paciente, @hoy::date, @hoy::date, @admin, '10.0.0.7')::text",
            new { suc, paciente, hoy, admin });
        Assert.Equal(300m, D(impreso.GetProperty("totales"), "total"));
        var bitacora = await db.QueryFirstOrDefaultAsync<(string Entidad, long Id, string Detalle)>(
            """
            SELECT entidad, entidad_id, detalle::text FROM seg.bitacora
            WHERE pantalla_codigo = 'REP-06' AND accion = 'IMPRIMIR' AND usuario_id = @admin ORDER BY bitacora_id DESC LIMIT 1
            """, new { admin });
        Assert.Equal("pac.paciente", bitacora.Entidad);
        Assert.Equal(paciente, bitacora.Id);
        using (var detalle = JsonDocument.Parse(bitacora.Detalle))
            Assert.Equal(["desde", "hasta", "sucursalId"],
                detalle.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray());

        Assert.Equal("51301", await ErrorAsync(db, "SELECT rep.fn_historial_financiero(@suc, -1, @hoy::date, @hoy::date, 10)",
            new { suc, hoy }));
    }

    // ---------- Filtro de sucursal ----------

    [Fact]
    public async Task Todas_solo_para_quien_tiene_todas_y_otra_sucursal_solo_si_es_del_usuario()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var principal = await db.SucursalPrincipalAsync();
        var otra = await db.CrearSucursalAsync();                  // hay al menos dos activas
        var soloPrincipal = await db.CrearUsuarioAsync(DbPrueba.NombreUnico("rep"), "Correcta123", null, false, principal);
        var conTodas = await db.CrearUsuarioAsync(DbPrueba.NombreUnico("rep"), "Correcta123", null, false,
            [.. await db.QueryAsync<int>("SELECT sucursal_id FROM cfg.sucursal WHERE activo")]);
        var admin = await db.CrearUsuarioAsync(DbPrueba.NombreUnico("adm"), "Correcta123", await db.RolAdministradorAsync(), false);
        const string resolver = "SELECT rep.fn_sucursal_resolver(@usuario, @sesion, @sucursal, @todas)";

        Assert.Equal("51801", await ErrorAsync(db, resolver, new { usuario = soloPrincipal, sesion = principal, sucursal = (int?)null, todas = true }));
        Assert.Equal("51802", await ErrorAsync(db, resolver, new { usuario = soloPrincipal, sesion = principal, sucursal = (int?)otra, todas = false }));
        Assert.Equal(principal, await db.ScalarAsync<int?>(resolver, new { usuario = soloPrincipal, sesion = principal, sucursal = (int?)null, todas = false }));
        Assert.Null(await db.ScalarAsync<int?>(resolver, new { usuario = conTodas, sesion = principal, sucursal = (int?)null, todas = true }));
        Assert.Equal(otra, await db.ScalarAsync<int?>(resolver, new { usuario = conTodas, sesion = principal, sucursal = (int?)otra, todas = false }));
        Assert.Null(await db.ScalarAsync<int?>(resolver, new { usuario = admin, sesion = principal, sucursal = (int?)null, todas = true }));

        var opciones = await JsonAsync(db, "SELECT rep.fn_opciones(@admin, @principal)::text", new { admin, principal });
        Assert.True(opciones.GetProperty("todas").GetBoolean());
        Assert.True(opciones.GetProperty("mostrarFiltro").GetBoolean());
        var limitado = await JsonAsync(db, "SELECT rep.fn_opciones(@soloPrincipal, @principal)::text", new { soloPrincipal, principal });
        Assert.False(limitado.GetProperty("todas").GetBoolean());
        Assert.False(limitado.GetProperty("mostrarFiltro").GetBoolean());  // una sola sucursal: no hay nada que elegir
        Assert.Single(limitado.GetProperty("sucursales").EnumerateArray());
    }

    [Fact]
    public async Task Los_filtros_invalidos_se_rechazan_con_su_codigo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.SucursalPrincipalAsync();
        var hoy = await HoyAsync(db);

        Assert.Equal("51803", await ErrorAsync(db, "SELECT rep.fn_ingresos(@suc, @hoy::date, (@hoy::date - 1), NULL, 'DIA')", new { suc, hoy }));
        Assert.Equal("51803", await ErrorAsync(db, "SELECT rep.fn_ingresos(@suc, NULL, @hoy::date, NULL, 'DIA')", new { suc, hoy }));
        Assert.Equal("51804", await ErrorAsync(db, "SELECT rep.fn_ingresos(@suc, @hoy::date, @hoy::date, 'NOTA', 'DIA')", new { suc, hoy }));
        Assert.Equal("51805", await ErrorAsync(db, "SELECT rep.fn_ingresos(@suc, @hoy::date, @hoy::date, NULL, 'MES')", new { suc, hoy }));
        Assert.Equal("51805", await ErrorAsync(db,
            "SELECT rep.fn_egresos(@suc, @hoy::date, @hoy::date, NULL, NULL, NULL, 'DIA', 10)", new { suc, hoy }));
        Assert.Equal("51806", await ErrorAsync(db,
            "SELECT rep.fn_egresos(@suc, @hoy::date, @hoy::date, 'CAJA', NULL, NULL, 'FECHA', 10)", new { suc, hoy }));
        Assert.Equal("51807", await ErrorAsync(db,
            "SELECT rep.fn_utilidad(@suc, @hoy::date, (@hoy::date - interval '1 month')::date)", new { suc, hoy }));
        Assert.Equal("51807", await ErrorAsync(db,
            "SELECT rep.fn_utilidad(@suc, (@hoy::date - interval '60 months')::date, @hoy::date)", new { suc, hoy }));
        Assert.Equal("51808", await ErrorAsync(db, "SELECT rep.fn_contador_sar(@suc, 2026, 13)", new { suc }));
        Assert.Equal("51808", await ErrorAsync(db, "SELECT rep.fn_recibos(@suc, 0, 1)", new { suc }));
        Assert.Equal("51808", await ErrorAsync(db, "SELECT rep.fn_utilidad_mes_json(2026, 0)", new { }));
    }
}
