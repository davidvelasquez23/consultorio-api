using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Fase 5B: compras (INV-02) en la base. Costo promedio global, egreso, factura única entre vigentes, anulación
/// y mes cerrado. Decisiones provisionales del usuario (especificación §9, punto 12). Todo se revierte; cada
/// prueba usa sus propias sucursales, proveedores y artículos.
/// </summary>
public sealed class ComprasBaseTests
{
    private const string Registrar =
        "SELECT inv.fn_compra_registrar(@sucursal, @proveedor, @factura, @fecha::date, @lineas::jsonb, @usuario, NULL)";

    private const string Anular = "SELECT inv.fn_compra_anular(@sucursal, @compra, @motivo, @usuario, NULL)";

    internal static Task<int> ProveedorAsync(DbPrueba db, bool activo = true) =>
        db.ScalarAsync<int>("INSERT INTO cat.proveedor (nombre, activo) VALUES (@n, @activo) RETURNING proveedor_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico("prov"), activo });

    internal static string Lineas(params (int Articulo, int Cantidad, decimal Total)[] lineas) =>
        JsonSerializer.Serialize(lineas.Select(l => new { articulo_id = l.Articulo, cantidad = l.Cantidad, total = l.Total }));

    private static Task<DateTime> HoyAsync(DbPrueba db) => db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()::date");

    internal static async Task<int> CompraAsync(DbPrueba db, int sucursal, int proveedor, string factura,
        params (int Articulo, int Cantidad, decimal Total)[] lineas) =>
        await db.ScalarAsync<int>(Registrar, new
        {
            sucursal, proveedor, factura, fecha = await HoyAsync(db), lineas = Lineas(lineas),
            usuario = await InventarioBaseTests.UsuarioAdminAsync(db)
        });

    private static async Task<string> ErrorAsync(DbPrueba db, int sucursal, int? proveedor, string? factura, DateTime? fecha,
        string lineas) =>
        (await Assert.ThrowsAsync<PostgresException>(async () => await db.ScalarAsync<int>(Registrar,
            new { sucursal, proveedor, factura, fecha, lineas, usuario = await InventarioBaseTests.UsuarioAdminAsync(db) }))).SqlState;

    private static async Task AnularAsync(DbPrueba db, int sucursal, int compra, string? motivo = "Factura equivocada") =>
        await db.ExecuteAsync(Anular, new { sucursal, compra, motivo, usuario = await InventarioBaseTests.UsuarioAdminAsync(db) });

    private static async Task<string> ErrorAnularAsync(DbPrueba db, int sucursal, int compra, string? motivo = "Motivo") =>
        (await Assert.ThrowsAsync<PostgresException>(() => AnularAsync(db, sucursal, compra, motivo))).SqlState;

    private static Task<int> ExistenciaAsync(DbPrueba db, int sucursal, int articulo) =>
        db.ScalarAsync<int>(
            "SELECT coalesce((SELECT cantidad FROM inv.existencia WHERE sucursal_id = @sucursal AND articulo_id = @articulo), 0)",
            new { sucursal, articulo });

    private static Task<decimal> CostoAsync(DbPrueba db, int articulo) =>
        db.ScalarAsync<decimal>("SELECT costo_promedio FROM cat.articulo WHERE articulo_id = @articulo", new { articulo });

    /// <summary>Cierra (dentro de la transacción de la prueba) el mes de la fecha dada.</summary>
    private static Task CerrarMesAsync(DbPrueba db, DateTime fecha) =>
        db.ExecuteAsync(
            """
            INSERT INTO cfg.cierre_mes (anio, mes, estado, fecha_cierre)
            VALUES (extract(year FROM @fecha::date), extract(month FROM @fecha::date), 'CERRADO', cfg.fn_ahora())
            ON CONFLICT (anio, mes) DO UPDATE SET estado = 'CERRADO'
            """, new { fecha });

    // ---------- Cálculo del costo promedio (función pura) ----------

    [Theory]
    [InlineData(10, "10", 10, "200", "15")]          // (10·10 + 200) / 20
    [InlineData(0, "10", 5, "50", "10")]             // existencia total 0: el costo de la compra
    [InlineData(-3, "10", 5, "50", "10")]            // existencia total negativa: el costo de la compra
    [InlineData(10, "10", 5, "0", "6.666667")]       // muestra con costo 0: entra al promedio
    [InlineData(0, "7", 4, "0", "0")]                // sin existencia y costo 0
    [InlineData(3, "1.5", 3, "10", "2.416667")]      // (3·1.5 + 10) / 6, a 6 decimales
    [InlineData(1, "0.000001", 2, "0.01", "0.003334")]
    public async Task El_costo_promedio_es_ponderado_y_con_existencia_total_no_positiva_es_el_de_la_compra(
        int existencia, string costoActual, int cantidad, string total, string esperado)
    {
        await using var db = await DbPrueba.AbrirAsync();
        Assert.Equal(decimal.Parse(esperado, System.Globalization.CultureInfo.InvariantCulture),
            await db.ScalarAsync<decimal>("SELECT inv.fn_costo_promedio_calcular(@existencia, @costo::numeric, @cantidad, @total::numeric)",
                new { existencia, costo = costoActual, cantidad, total }));
    }

    // ---------- Registrar ----------

    [Fact]
    public async Task La_compra_suma_en_su_sucursal_recalcula_el_costo_global_y_genera_su_egreso_con_la_fecha_de_la_factura()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var prov = await ProveedorAsync(db);
        var a = await InventarioBaseTests.ArticuloAsync(db, costo: 10m);
        // Existencia total de la empresa: 6 aquí y 4 en la otra sucursal
        await InventarioBaseTests.AjusteAsync(db, suc, "INVENTARIO_INICIAL", (a, 6));
        await InventarioBaseTests.AjusteAsync(db, otra, "INVENTARIO_INICIAL", (a, 4));
        var ayer = (await HoyAsync(db)).AddDays(-1);
        var usuario = await InventarioBaseTests.UsuarioAdminAsync(db);

        var compra = await db.ScalarAsync<int>(Registrar,
            new { sucursal = suc, proveedor = prov, factura = "  001-001-01-00000123 ", fecha = ayer, lineas = Lineas((a, 10, 200m)), usuario });

        Assert.Equal(16, await ExistenciaAsync(db, suc, a));
        Assert.Equal(4, await ExistenciaAsync(db, otra, a));
        Assert.Equal(15m, await CostoAsync(db, a)); // (10·10 + 200) / 20

        var c = await db.QueryFirstOrDefaultAsync<(string Factura, DateTime Fecha, decimal Total, string Estado)>(
            "SELECT numero_factura, fecha, total, estado FROM inv.compra WHERE compra_id = @compra", new { compra });
        Assert.Equal(("001-001-01-00000123", ayer, 200m, "VIGENTE"), c);

        var linea = await db.QueryFirstOrDefaultAsync<(decimal CostoUnitario, decimal Anterior, decimal Nuevo, int? Existencia)>(
            "SELECT costo_unitario, costo_promedio_anterior, costo_promedio_nuevo, existencia_resultante FROM inv.fn_compra_lineas(@compra)",
            new { compra });
        Assert.Equal((20m, 10m, 15m, (int?)16), linea);

        // Movimiento COMPRA al costo de la línea, ligado a la compra; el kárdex nombra al proveedor y la factura
        var mov = await db.QueryFirstOrDefaultAsync<(string Tipo, int Cantidad, decimal Costo, string Documento)>(
            """
            SELECT tipo, cantidad, costo_unitario, inv.fn_movimiento_documento(origen_tabla, origen_id)
            FROM inv.movimiento WHERE origen_tabla = 'inv.compra' AND origen_id = @compra
            """, new { compra });
        Assert.Equal("COMPRA", mov.Tipo);
        Assert.Equal((10, 20m), (mov.Cantidad, mov.Costo));
        Assert.EndsWith("· Fact. 001-001-01-00000123", mov.Documento);

        // Egreso "Compras de insumos" con la fecha de la factura y el total pagado
        var egreso = await db.QueryFirstOrDefaultAsync<(int Sucursal, DateTime Fecha, decimal Monto, string Estado, string Categoria, int Proveedor, string Documento)>(
            """
            SELECT e.sucursal_id, e.fecha, e.monto, e.estado, g.codigo, e.proveedor_id, e.numero_documento
            FROM egr.egreso e JOIN cat.categoria_gasto g ON g.categoria_gasto_id = e.categoria_gasto_id
            WHERE e.origen = 'COMPRA' AND e.origen_id = @compra
            """, new { compra });
        Assert.Equal((suc, ayer, 200m, "VIGENTE", "COMPRAS", prov, "001-001-01-00000123"), egreso);

        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'INV-02' AND accion = 'CREAR' AND entidad_id = @compra",
            new { compra }));
        Assert.True(await db.ScalarAsync<bool>("SELECT cat.fn_articulo_tiene_movimientos(@a)", new { a }));
    }

    [Fact]
    public async Task Con_existencia_total_en_cero_o_negativa_el_costo_es_el_de_la_compra()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var prov = await ProveedorAsync(db);
        var a = await InventarioBaseTests.ArticuloAsync(db, costo: 50m);
        var b = await InventarioBaseTests.ArticuloAsync(db, costo: 50m);
        // b queda en −2 (como tras una venta sin existencia de la Fase 6)
        await db.ExecuteAsync("INSERT INTO inv.existencia (articulo_id, sucursal_id, cantidad) VALUES (@b, @suc, -2)", new { b, suc });

        await CompraAsync(db, suc, prov, "F-1", (a, 4, 30m), (b, 5, 40m));

        Assert.Equal(7.5m, await CostoAsync(db, a));
        Assert.Equal(8m, await CostoAsync(db, b));
        Assert.Equal(3, await ExistenciaAsync(db, suc, b));
    }

    [Fact]
    public async Task Las_muestras_con_costo_0_entran_al_promedio_y_una_compra_en_0_no_genera_egreso()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var prov = await ProveedorAsync(db);
        var a = await InventarioBaseTests.ArticuloAsync(db, costo: 9m);
        await InventarioBaseTests.AjusteAsync(db, suc, "INVENTARIO_INICIAL", (a, 10));

        var muestras = await CompraAsync(db, suc, prov, "MUESTRAS-1", (a, 5, 0m));

        Assert.Equal(6m, await CostoAsync(db, a)); // (10·9 + 0) / 15
        Assert.Equal(15, await ExistenciaAsync(db, suc, a));
        Assert.Equal(0m, await db.ScalarAsync<decimal>("SELECT total FROM inv.compra WHERE compra_id = @muestras", new { muestras }));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM egr.egreso WHERE origen = 'COMPRA' AND origen_id = @muestras",
            new { muestras }));

        // Una línea en 0 dentro de una compra pagada: el egreso es el total de las líneas
        var b = await InventarioBaseTests.ArticuloAsync(db);
        var mixta = await CompraAsync(db, suc, prov, "F-2", (a, 1, 0m), (b, 2, 12.34m));
        Assert.Equal(12.34m, await db.ScalarAsync<decimal>(
            "SELECT monto FROM egr.egreso WHERE origen = 'COMPRA' AND origen_id = @mixta", new { mixta }));
    }

    [Fact]
    public async Task Los_datos_de_la_compra_se_validan_y_solo_entran_articulos_activos_con_control_de_inventario()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var prov = await ProveedorAsync(db);
        var inactivo = await ProveedorAsync(db, activo: false);
        var a = await InventarioBaseTests.ArticuloAsync(db);
        var sinControl = await InventarioBaseTests.ArticuloAsync(db, controla: false);
        var artInactivo = await InventarioBaseTests.ArticuloAsync(db);
        await db.ExecuteAsync("UPDATE cat.articulo SET activo = false WHERE articulo_id = @artInactivo", new { artInactivo });
        var hoy = await HoyAsync(db);
        var ok = Lineas((a, 1, 1m));

        Assert.Equal("51516", await ErrorAsync(db, suc, null, "F", hoy, ok));
        Assert.Equal("51516", await ErrorAsync(db, suc, inactivo, "F", hoy, ok));
        Assert.Equal("51516", await ErrorAsync(db, suc, int.MaxValue, "F", hoy, ok));
        Assert.Equal("51517", await ErrorAsync(db, suc, prov, "   ", hoy, ok));
        Assert.Equal("51517", await ErrorAsync(db, suc, prov, new string('9', 31), hoy, ok));
        Assert.Equal("51518", await ErrorAsync(db, suc, prov, "F", null, ok));
        Assert.Equal("51518", await ErrorAsync(db, suc, prov, "F", hoy.AddDays(1), ok));
        Assert.Equal("51519", await ErrorAsync(db, suc, prov, "F", hoy, "[]"));
        Assert.Equal("51519", await ErrorAsync(db, suc, prov, "F", hoy, "[5]"));
        Assert.Equal("51508", await ErrorAsync(db, suc, prov, "F", hoy, """[{"cantidad": 1, "total": 1}]"""));
        Assert.Equal("51520", await ErrorAsync(db, suc, prov, "F", hoy, Lineas((a, 0, 1m))));
        Assert.Equal("51520", await ErrorAsync(db, suc, prov, "F", hoy, Lineas((a, -1, 1m))));
        Assert.Equal("51520", await ErrorAsync(db, suc, prov, "F", hoy, Lineas((a, 1_000_000, 1m))));
        Assert.Equal("51520", await ErrorAsync(db, suc, prov, "F", hoy, $$"""[{"articulo_id": {{a}}, "cantidad": 1.5, "total": 1}]"""));
        Assert.Equal("51521", await ErrorAsync(db, suc, prov, "F", hoy, Lineas((a, 1, -0.01m))));
        Assert.Equal("51521", await ErrorAsync(db, suc, prov, "F", hoy, Lineas((a, 1, 1.234m))));
        Assert.Equal("51521", await ErrorAsync(db, suc, prov, "F", hoy, Lineas((a, 1, 100_000_000m))));
        Assert.Equal("51521", await ErrorAsync(db, suc, prov, "F", hoy, $$"""[{"articulo_id": {{a}}, "cantidad": 1}]"""));
        Assert.Equal("51522", await ErrorAsync(db, suc, prov, "F", hoy, Lineas((a, 1, 1m), (a, 2, 2m))));
        Assert.Equal("51523", await ErrorAsync(db, suc, prov, "F", hoy,
            Lineas(Enumerable.Range(1, 501).Select(i => (i, 1, 1m)).ToArray())));
        Assert.Equal("51508", await ErrorAsync(db, suc, prov, "F", hoy, Lineas((artInactivo, 1, 1m))));
        Assert.Equal("51508", await ErrorAsync(db, suc, prov, "F", hoy, Lineas((int.MaxValue, 1, 1m))));
        Assert.Equal("51509", await ErrorAsync(db, suc, prov, "F", hoy, Lineas((sinControl, 1, 1m))));

        // Nada quedó registrado
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM inv.compra WHERE proveedor_id = @prov", new { prov }));
    }

    [Fact]
    public async Task Proveedor_y_factura_no_se_repiten_en_otra_compra_vigente()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otraSucursal = await db.CrearSucursalAsync();
        var prov = await ProveedorAsync(db);
        var otroProv = await ProveedorAsync(db);
        var a = await InventarioBaseTests.ArticuloAsync(db);
        var hoy = await HoyAsync(db);

        var primera = await CompraAsync(db, suc, prov, "fac-100", (a, 2, 10m));

        // Sin distinguir mayúsculas ni espacios a los lados, y también desde otra sucursal
        Assert.Equal("51524", await ErrorAsync(db, suc, prov, " FAC-100 ", hoy, Lineas((a, 1, 1m))));
        Assert.Equal("51524", await ErrorAsync(db, otraSucursal, prov, "Fac-100", hoy, Lineas((a, 1, 1m))));

        // Otro proveedor sí puede tener ese número
        await CompraAsync(db, suc, otroProv, "FAC-100", (a, 1, 1m));

        // El índice cubre cualquier otro camino
        var usuario = await InventarioBaseTests.UsuarioAdminAsync(db);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(
            """
            INSERT INTO inv.compra (sucursal_id, proveedor_id, numero_factura, fecha, total, usuario_creacion_id)
            VALUES (@suc, @prov, 'FAC-100', cfg.fn_ahora()::date, 0, @usuario)
            """, new { suc, prov, usuario }));
        Assert.Equal(("23505", "uq_compra_factura"), (ex.SqlState, ex.ConstraintName));

        // Anulada la primera, el par se puede volver a usar
        await AnularAsync(db, suc, primera);
        await CompraAsync(db, suc, prov, "FAC-100", (a, 1, 1m));
    }

    // ---------- Anular ----------

    [Fact]
    public async Task Anular_saca_lo_que_entro_anula_el_egreso_y_no_revierte_el_costo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var prov = await ProveedorAsync(db);
        var a = await InventarioBaseTests.ArticuloAsync(db, costo: 10m);
        var b = await InventarioBaseTests.ArticuloAsync(db, costo: 1m);
        await InventarioBaseTests.AjusteAsync(db, suc, "INVENTARIO_INICIAL", (a, 10));
        var compra = await CompraAsync(db, suc, prov, "F-9", (a, 10, 300m), (b, 4, 8m));
        Assert.Equal(20m, await CostoAsync(db, a));

        await AnularAsync(db, suc, compra, "  Factura duplicada  ");

        Assert.Equal(10, await ExistenciaAsync(db, suc, a));
        Assert.Equal(0, await ExistenciaAsync(db, suc, b));
        Assert.Equal(20m, await CostoAsync(db, a)); // no se revierte
        Assert.Equal(2m, await CostoAsync(db, b));

        Assert.Equal(("ANULADA", "Factura duplicada"), await db.QueryFirstOrDefaultAsync<(string, string)>(
            "SELECT estado, motivo_anulacion FROM inv.compra WHERE compra_id = @compra", new { compra }));
        Assert.Equal(("ANULADO", "Factura duplicada"), await db.QueryFirstOrDefaultAsync<(string, string)>(
            "SELECT estado, motivo_anulacion FROM egr.egreso WHERE origen = 'COMPRA' AND origen_id = @compra", new { compra }));

        var movs = (await db.QueryAsync<(string Tipo, int Articulo, int Cantidad, decimal Costo)>(
            "SELECT tipo, articulo_id, cantidad, costo_unitario FROM inv.movimiento WHERE origen_tabla = 'inv.compra' AND origen_id = @compra AND tipo = 'ANULA_COMPRA' ORDER BY articulo_id",
            new { compra })).ToList();
        Assert.Equal([("ANULA_COMPRA", a, -10, 30m), ("ANULA_COMPRA", b, -4, 2m)], movs); // a < b: se crearon en ese orden

        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'INV-02' AND accion = 'ANULAR' AND entidad_id = @compra",
            new { compra }));

        Assert.Equal("51526", await ErrorAnularAsync(db, suc, compra));
    }

    [Fact]
    public async Task Anular_exige_existencia_suficiente_en_la_sucursal_motivo_y_que_la_compra_sea_de_la_sucursal()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var prov = await ProveedorAsync(db);
        var a = await InventarioBaseTests.ArticuloAsync(db);
        var b = await InventarioBaseTests.ArticuloAsync(db);
        var compra = await CompraAsync(db, suc, prov, "F-1", (a, 5, 50m), (b, 5, 50m));
        // Se usó una unidad de b: ya no se puede sacar todo lo que entró
        await InventarioBaseTests.AjusteAsync(db, suc, "MERMA_VENCIMIENTO", (b, -1));

        Assert.Equal("51527", await ErrorAnularAsync(db, suc, compra, "   "));
        Assert.Equal("51527", await ErrorAnularAsync(db, suc, compra, new string('x', 501)));
        Assert.Equal("51525", await ErrorAnularAsync(db, otra, compra));
        Assert.Equal("51525", await ErrorAnularAsync(db, suc, int.MaxValue));
        Assert.Equal("51512", await ErrorAnularAsync(db, suc, compra));

        // Todo o nada: la línea que sí alcanzaba no salió y la compra sigue vigente
        Assert.Equal(5, await ExistenciaAsync(db, suc, a));
        Assert.Equal("VIGENTE", await db.ScalarAsync<string>("SELECT estado FROM inv.compra WHERE compra_id = @compra", new { compra }));
        Assert.Equal("VIGENTE", await db.ScalarAsync<string>(
            "SELECT estado FROM egr.egreso WHERE origen = 'COMPRA' AND origen_id = @compra", new { compra }));
    }

    [Fact]
    public async Task No_se_registra_ni_se_anula_una_compra_con_fecha_en_un_mes_cerrado_ni_en_una_sucursal_inactiva()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var prov = await ProveedorAsync(db);
        var a = await InventarioBaseTests.ArticuloAsync(db);
        var hoy = await HoyAsync(db);
        var mesPasado = new DateTime(hoy.Year, hoy.Month, 1).AddDays(-1);
        var usuario = await InventarioBaseTests.UsuarioAdminAsync(db);

        // Con el mes pasado abierto, se registra con esa fecha; al cerrarlo, ya no se anula ni se registra otra
        await db.ExecuteAsync(
            "UPDATE cfg.cierre_mes SET estado = 'REABIERTO' WHERE anio = extract(year FROM @f::date) AND mes = extract(month FROM @f::date)",
            new { f = mesPasado });
        var compra = await db.ScalarAsync<int>(Registrar,
            new { sucursal = suc, proveedor = prov, factura = "F-VIEJA", fecha = mesPasado, lineas = Lineas((a, 3, 3m)), usuario });
        Assert.Equal(mesPasado, await db.ScalarAsync<DateTime>(
            "SELECT fecha FROM egr.egreso WHERE origen = 'COMPRA' AND origen_id = @compra", new { compra }));

        await CerrarMesAsync(db, mesPasado);
        Assert.Equal("51123", await ErrorAnularAsync(db, suc, compra));
        Assert.Equal("51123", await ErrorAsync(db, suc, prov, "F-OTRA", mesPasado, Lineas((a, 1, 1m))));
        Assert.Equal(3, await ExistenciaAsync(db, suc, a));

        // Sucursal inactiva
        await db.ExecuteAsync("UPDATE cfg.sucursal SET activo = false WHERE sucursal_id = @suc", new { suc });
        Assert.Equal("51139", await ErrorAsync(db, suc, prov, "F-NUEVA", hoy, Lineas((a, 1, 1m))));
    }

    [Fact]
    public async Task Las_compras_no_se_modifican_ni_se_borran_solo_se_anulan()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var prov = await ProveedorAsync(db);
        var a = await InventarioBaseTests.ArticuloAsync(db);
        var compra = await CompraAsync(db, suc, prov, "F-1", (a, 2, 4m));

        async Task FallaAsync(string sql) => Assert.Equal("51528",
            (await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, new { compra }))).SqlState);

        await FallaAsync("UPDATE inv.compra_linea SET cantidad = 9 WHERE compra_id = @compra");
        await FallaAsync("DELETE FROM inv.compra_linea WHERE compra_id = @compra");
        await FallaAsync("UPDATE inv.compra SET total = 1 WHERE compra_id = @compra");
        await FallaAsync("UPDATE inv.compra SET numero_factura = 'X' WHERE compra_id = @compra");
        // Con líneas, el encabezado tampoco se borra
        Assert.Equal("23503", (await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync("DELETE FROM inv.compra WHERE compra_id = @compra", new { compra }))).SqlState);

        await AnularAsync(db, suc, compra);
        await FallaAsync("UPDATE inv.compra SET estado = 'VIGENTE', motivo_anulacion = NULL, fecha_anulacion = NULL, usuario_anulacion_id = NULL WHERE compra_id = @compra");
        await FallaAsync("UPDATE inv.compra SET motivo_anulacion = 'otro' WHERE compra_id = @compra");
    }

    // ---------- Listado ----------

    [Fact]
    public async Task El_listado_es_de_la_sucursal_y_filtra_por_fechas_proveedor_factura_y_estado()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var prov = await ProveedorAsync(db);
        var otroProv = await ProveedorAsync(db);
        var a = await InventarioBaseTests.ArticuloAsync(db);
        var hoy = await HoyAsync(db);

        var c1 = await CompraAsync(db, suc, prov, "A-001", (a, 2, 10m));
        var c2 = await CompraAsync(db, suc, otroProv, "B-002", (a, 3, 9m));
        var c3 = await CompraAsync(db, otra, prov, "A-003", (a, 1, 1m));
        await AnularAsync(db, suc, c2);

        async Task<List<int>> ListarAsync(int sucursal, int? proveedor = null, string? factura = null, string? estado = null,
            DateTime? desde = null, DateTime? hasta = null, int? id = null) =>
            (await db.QueryAsync<int>(
                "SELECT compra_id FROM inv.fn_compra_listar(@sucursal, @desde::date, @hasta::date, @proveedor, @factura, @estado, 50, @id)",
                new { sucursal, desde, hasta, proveedor, factura, estado, id })).ToList();

        Assert.Equal([c2, c1], await ListarAsync(suc));
        Assert.Equal([c1], await ListarAsync(suc, proveedor: prov));
        Assert.Equal([c1], await ListarAsync(suc, factura: "a-0"));
        Assert.Equal([c2], await ListarAsync(suc, estado: "ANULADA"));
        Assert.Equal([c2, c1], await ListarAsync(suc, desde: hoy, hasta: hoy));
        Assert.Empty(await ListarAsync(suc, desde: hoy.AddDays(1)));
        Assert.Equal([c3], await ListarAsync(otra));
        Assert.Empty(await ListarAsync(suc, id: c3)); // la compra de otra sucursal no se ve

        var fila = await db.QueryFirstOrDefaultAsync<(long Lineas, long Unidades, string? EgresoEstado, string? Motivo)>(
            "SELECT lineas, unidades, egreso_estado, motivo_anulacion FROM inv.fn_compra_listar(@suc, NULL, NULL, NULL, NULL, NULL, 1, @c2)",
            new { suc, c2 });
        Assert.Equal((1L, 3L, "ANULADO", "Factura equivocada"), fila);
    }
}
