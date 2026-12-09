using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Fase 7: EGR-01 (gasto manual con comprobantes, listado de los cuatro orígenes) y EGR-02 (consumo interno) en la
/// base. Todo se revierte; cada prueba usa sus propias sucursales, categorías, proveedores y artículos.
/// </summary>
public sealed class EgresosBaseTests
{
    private const string Registrar =
        """
        SELECT egr.fn_gasto_registrar(@sucursal, @categoria, @fecha::date, @monto, @proveedor, @numero, @descripcion,
                                      @nombre, @tipo, @tamano, @clave, @usuario, NULL)
        """;

    private const string Editar =
        """
        SELECT egr.fn_gasto_editar(@sucursal, @id, @categoria, @fecha::date, @monto, @proveedor, @numero, @descripcion,
                                   @usuario, NULL)
        """;

    private const string RegistrarConsumo =
        "SELECT egr.fn_consumo_registrar(@sucursal, @paciente, @atencion, @observacion, @lineas::jsonb, @usuario, NULL)";

    private static string Nombre(string prefijo) => "[PRUEBA] " + DbPrueba.NombreUnico(prefijo);

    internal static Task<int> CategoriaAsync(DbPrueba db, bool sistema = false, bool activo = true) =>
        db.ScalarAsync<int>(
            "INSERT INTO cat.categoria_gasto (nombre, es_sistema, activo) VALUES (@n, @sistema, @activo) RETURNING categoria_gasto_id",
            new { n = Nombre("cat"), sistema, activo });

    private static Task<DateTime> HoyAsync(DbPrueba db) => db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()::date");

    private static string Clave() => $"comprobantes/2026/12/{Guid.NewGuid():N}.pdf";

    private sealed record Gasto(int Sucursal, int Categoria, DateTime? Fecha, decimal Monto, int? Proveedor = null,
        string? Numero = null, string Descripcion = "Pago de luz", string? Comprobante = null);

    private static async Task<object> ParametrosAsync(DbPrueba db, Gasto g) => new
    {
        sucursal = g.Sucursal, categoria = g.Categoria, fecha = g.Fecha, monto = g.Monto, proveedor = g.Proveedor, numero = g.Numero,
        descripcion = g.Descripcion,
        nombre = g.Comprobante is null ? null : "recibo.pdf",
        tipo = g.Comprobante is null ? null : "application/pdf",
        tamano = g.Comprobante is null ? (int?)null : 2048,
        clave = g.Comprobante,
        usuario = await InventarioBaseTests.UsuarioAdminAsync(db)
    };

    internal static async Task<int> GastoAsync(DbPrueba db, int sucursal, int categoria, decimal monto = 100m, DateTime? fecha = null,
        int? proveedor = null, string? numero = null, string? comprobante = null) =>
        await db.ScalarAsync<int>(Registrar,
            await ParametrosAsync(db, new Gasto(sucursal, categoria, fecha ?? await HoyAsync(db), monto, proveedor, numero,
                Comprobante: comprobante)));

    private static async Task<string> ErrorAsync(DbPrueba db, Gasto g) =>
        (await Assert.ThrowsAsync<PostgresException>(async () => await db.ScalarAsync<int>(Registrar, await ParametrosAsync(db, g))))
        .SqlState;

    private static async Task EditarAsync(DbPrueba db, int sucursal, int id, int categoria, DateTime fecha, decimal monto,
        int? proveedor = null, string? numero = null, string descripcion = "Pago de luz") =>
        await db.ExecuteAsync(Editar, new
        {
            sucursal, id, categoria, fecha, monto, proveedor, numero, descripcion, usuario = await InventarioBaseTests.UsuarioAdminAsync(db)
        });

    private static async Task<string> ErrorEditarAsync(DbPrueba db, int sucursal, int id, int categoria, DateTime fecha, decimal monto,
        int? proveedor = null, string? numero = null, string descripcion = "Pago de luz") =>
        (await Assert.ThrowsAsync<PostgresException>(() =>
            EditarAsync(db, sucursal, id, categoria, fecha, monto, proveedor, numero, descripcion))).SqlState;

    private static async Task AnularGastoAsync(DbPrueba db, int sucursal, int id, string? motivo = "Registro duplicado") =>
        await db.ExecuteAsync("SELECT egr.fn_gasto_anular(@sucursal, @id, @motivo, @usuario, NULL)",
            new { sucursal, id, motivo, usuario = await InventarioBaseTests.UsuarioAdminAsync(db) });

    private static async Task<string> ErrorAnularGastoAsync(DbPrueba db, int sucursal, int id, string? motivo = "Motivo") =>
        (await Assert.ThrowsAsync<PostgresException>(() => AnularGastoAsync(db, sucursal, id, motivo))).SqlState;

    private static async Task<int> ComprobanteAsync(DbPrueba db, int sucursal, int id, string clave, string tipo = "image/png",
        int tamano = 500) =>
        await db.ScalarAsync<int>(
            "SELECT egr.fn_gasto_comprobante_guardar(@sucursal, @id, 'foto.png', @tipo, @tamano, @clave, @usuario, NULL)",
            new { sucursal, id, tipo, tamano, clave, usuario = await InventarioBaseTests.UsuarioAdminAsync(db) });

    private static Task CerrarMesAsync(DbPrueba db, DateTime fecha) =>
        db.ExecuteAsync(
            """
            INSERT INTO cfg.cierre_mes (anio, mes, estado, fecha_cierre)
            VALUES (extract(year FROM @fecha::date), extract(month FROM @fecha::date), 'CERRADO', cfg.fn_ahora())
            ON CONFLICT (anio, mes) DO UPDATE SET estado = 'CERRADO'
            """, new { fecha });

    private static Task AbrirMesAsync(DbPrueba db, DateTime fecha) =>
        db.ExecuteAsync(
            "UPDATE cfg.cierre_mes SET estado = 'REABIERTO' WHERE anio = extract(year FROM @fecha::date) AND mes = extract(month FROM @fecha::date)",
            new { fecha });

    private static async Task<DateTime> MesPasadoAbiertoAsync(DbPrueba db)
    {
        var hoy = await HoyAsync(db);
        var mesPasado = new DateTime(hoy.Year, hoy.Month, 1).AddDays(-1);
        await AbrirMesAsync(db, mesPasado);
        return mesPasado;
    }

    // =====================================================================
    // EGR-01 · Gasto manual
    // =====================================================================

    [Fact]
    public async Task El_gasto_manual_se_registra_con_su_comprobante_y_queda_en_la_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var cat = await CategoriaAsync(db);
        var prov = await ComprasBaseTests.ProveedorAsync(db);
        var clave = Clave();
        var hoy = await HoyAsync(db);

        var id = await db.ScalarAsync<int>(Registrar, await ParametrosAsync(db,
            new Gasto(suc, cat, hoy.AddDays(-1), 1500.5m, prov, "  fac-77  ", "  Pago de energía  ", clave)));

        var e = await db.QueryFirstOrDefaultAsync<(int Sucursal, string Origen, decimal Monto, string Numero, string Descripcion, string Estado)>(
            "SELECT sucursal_id, origen, monto, numero_documento, descripcion, estado FROM egr.egreso WHERE egreso_id = @id", new { id });
        Assert.Equal((suc, "MANUAL", 1500.5m, "fac-77", "Pago de energía", "VIGENTE"), e);

        var c = await db.QueryFirstOrDefaultAsync<(string Clave, bool Vigente, string Tipo)>(
            "SELECT clave, vigente, tipo_mime FROM egr.egreso_comprobante WHERE egreso_id = @id", new { id });
        Assert.Equal((clave, true, "application/pdf"), c);

        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'EGR-01' AND accion = 'CREAR' AND entidad_id = @id", new { id }));

        // Sin comprobante también se registra (se agrega después)
        var sin = await GastoAsync(db, suc, cat);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM egr.egreso_comprobante WHERE egreso_id = @sin", new { sin }));
    }

    [Fact]
    public async Task Los_datos_del_gasto_se_validan()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var cat = await CategoriaAsync(db);
        var sistema = await CategoriaAsync(db, sistema: true);
        var inactiva = await CategoriaAsync(db, activo: false);
        var prov = await ComprasBaseTests.ProveedorAsync(db);
        var provInactivo = await ComprasBaseTests.ProveedorAsync(db, activo: false);
        var hoy = await HoyAsync(db);

        Assert.Equal("51701", await ErrorAsync(db, new Gasto(suc, 0, hoy, 1m)));
        Assert.Equal("51701", await ErrorAsync(db, new Gasto(suc, inactiva, hoy, 1m)));
        Assert.Equal("51702", await ErrorAsync(db, new Gasto(suc, sistema, hoy, 1m)));
        Assert.Equal("51703", await ErrorAsync(db, new Gasto(suc, cat, null, 1m)));
        Assert.Equal("51703", await ErrorAsync(db, new Gasto(suc, cat, hoy.AddDays(1), 1m)));
        Assert.Equal("51704", await ErrorAsync(db, new Gasto(suc, cat, hoy, 0m)));
        Assert.Equal("51704", await ErrorAsync(db, new Gasto(suc, cat, hoy, -5m)));
        Assert.Equal("51704", await ErrorAsync(db, new Gasto(suc, cat, hoy, 1.234m)));
        Assert.Equal("51705", await ErrorAsync(db, new Gasto(suc, cat, hoy, 1m, Descripcion: "   ")));
        Assert.Equal("51705", await ErrorAsync(db, new Gasto(suc, cat, hoy, 1m, Descripcion: new string('x', 501))));
        Assert.Equal("51706", await ErrorAsync(db, new Gasto(suc, cat, hoy, 1m, Numero: "F-1")));
        Assert.Equal("51706", await ErrorAsync(db, new Gasto(suc, cat, hoy, 1m, prov, new string('9', 31))));
        Assert.Equal("51707", await ErrorAsync(db, new Gasto(suc, cat, hoy, 1m, provInactivo)));
        Assert.Equal("51707", await ErrorAsync(db, new Gasto(suc, cat, hoy, 1m, int.MaxValue)));

        // Comprobante: tipo y tamaño
        var usuario = await InventarioBaseTests.UsuarioAdminAsync(db);
        async Task<string> ErrorComprobanteAsync(string tipo, int tamano) =>
            (await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<int>(Registrar, new
            {
                sucursal = suc, categoria = cat, fecha = hoy, monto = 1m, proveedor = (int?)null, numero = (string?)null,
                descripcion = "x", nombre = "archivo", tipo, tamano, clave = Clave(), usuario
            }))).SqlState;
        Assert.Equal("51716", await ErrorComprobanteAsync("application/x-msdownload", 10));
        Assert.Equal("51716", await ErrorComprobanteAsync("application/pdf", 0));
        Assert.Equal("51716", await ErrorComprobanteAsync("application/pdf", 10 * 1024 * 1024 + 1));

        // Una sucursal inactiva no registra gastos
        await db.ExecuteAsync("UPDATE cfg.sucursal SET activo = false WHERE sucursal_id = @suc", new { suc });
        Assert.Equal("51139", await ErrorAsync(db, new Gasto(suc, cat, hoy, 1m)));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM egr.egreso WHERE categoria_gasto_id = @cat", new { cat }));
    }

    [Fact]
    public async Task Proveedor_y_numero_no_se_repiten_entre_gastos_vigentes_ni_con_compras_vigentes()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var cat = await CategoriaAsync(db);
        var prov = await ComprasBaseTests.ProveedorAsync(db);
        var otroProv = await ComprasBaseTests.ProveedorAsync(db);
        var a = await InventarioBaseTests.ArticuloAsync(db);
        var hoy = await HoyAsync(db);

        var primero = await GastoAsync(db, suc, cat, proveedor: prov, numero: "rec-10");

        // Sin distinguir mayúsculas ni espacios, y desde otra sucursal
        Assert.Equal("51708", await ErrorAsync(db, new Gasto(suc, cat, hoy, 1m, prov, " REC-10 ")));
        Assert.Equal("51708", await ErrorAsync(db, new Gasto(otra, cat, hoy, 1m, prov, "Rec-10")));
        // Otro proveedor, o el mismo sin número, sí
        await GastoAsync(db, suc, cat, proveedor: otroProv, numero: "REC-10");
        await GastoAsync(db, suc, cat, proveedor: prov);

        // Una compra con el mismo par se rechaza (51708) y, al revés, un gasto con el par de una compra vigente (51709)
        var usuario = await InventarioBaseTests.UsuarioAdminAsync(db);
        Assert.Equal("51708", (await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<int>(
            "SELECT inv.fn_compra_registrar(@suc, @prov, 'REC-10', @hoy::date, @lineas::jsonb, @usuario, NULL)",
            new { suc, prov, hoy, lineas = ComprasBaseTests.Lineas((a, 1, 1m)), usuario }))).SqlState);
        var compra = await ComprasBaseTests.CompraAsync(db, suc, prov, "FC-500", (a, 1, 5m));
        Assert.Equal("51709", await ErrorAsync(db, new Gasto(suc, cat, hoy, 1m, prov, "fc-500")));

        // Al editar también se revisa (excluyendo el propio gasto)
        var editable = await GastoAsync(db, suc, cat, proveedor: prov, numero: "OTRO-1");
        Assert.Equal("51708", await ErrorEditarAsync(db, suc, editable, cat, hoy, 100m, prov, "rec-10"));
        Assert.Equal("51709", await ErrorEditarAsync(db, suc, editable, cat, hoy, 100m, prov, "FC-500"));
        await EditarAsync(db, suc, editable, cat, hoy, 100m, prov, "otro-1"); // cambia solo mayúsculas: el propio no choca

        // El índice cubre cualquier otro camino
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(
            """
            INSERT INTO egr.egreso (sucursal_id, origen, categoria_gasto_id, fecha, proveedor_id, numero_documento, descripcion, monto, usuario_creacion_id)
            VALUES (@suc, 'MANUAL', @cat, cfg.fn_ahora()::date, @prov, 'REC-10', 'x', 1, @usuario)
            """, new { suc, cat, prov, usuario }));
        Assert.Equal(("23505", "uq_egreso_documento"), (ex.SqlState, ex.ConstraintName));

        // Anulados, los pares se liberan
        await AnularGastoAsync(db, suc, primero);
        await GastoAsync(db, suc, cat, proveedor: prov, numero: "REC-10");
        await db.ExecuteAsync("SELECT inv.fn_compra_anular(@suc, @compra, 'Error', @usuario, NULL)", new { suc, compra, usuario });
        await GastoAsync(db, suc, cat, proveedor: prov, numero: "FC-500");
    }

    [Fact]
    public async Task Fecha_y_monto_solo_se_editan_en_el_mes_en_curso_y_la_descripcion_siempre()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var cat = await CategoriaAsync(db);
        var otraCat = await CategoriaAsync(db);
        var prov = await ComprasBaseTests.ProveedorAsync(db);
        var hoy = await HoyAsync(db);
        var mesPasado = await MesPasadoAbiertoAsync(db);

        // Del mes en curso: todo se edita, pero la fecha nueva debe seguir en el mes en curso
        var actual = await GastoAsync(db, suc, cat, 100m, hoy);
        await EditarAsync(db, suc, actual, otraCat, hoy, 250.75m, prov, "R-1", "Pago de agua");
        var e = await db.QueryFirstOrDefaultAsync<(int Cat, decimal Monto, int? Prov, string Num, string Desc, int? Usuario)>(
            "SELECT categoria_gasto_id, monto, proveedor_id, numero_documento, descripcion, usuario_modificacion_id FROM egr.egreso WHERE egreso_id = @actual",
            new { actual });
        Assert.Equal((otraCat, 250.75m, (int?)prov, "R-1", "Pago de agua", (int?)await InventarioBaseTests.UsuarioAdminAsync(db)), e);
        Assert.Equal("51713", await ErrorEditarAsync(db, suc, actual, otraCat, mesPasado, 250.75m, prov, "R-1", "Pago de agua"));

        // De un mes pasado (abierto): fecha y monto no; categoría, proveedor, número y descripción sí
        var viejo = await GastoAsync(db, suc, cat, 80m, mesPasado);
        Assert.Equal("51713", await ErrorEditarAsync(db, suc, viejo, cat, mesPasado, 81m));
        Assert.Equal("51713", await ErrorEditarAsync(db, suc, viejo, cat, hoy, 80m));
        await EditarAsync(db, suc, viejo, otraCat, mesPasado, 80m, prov, "R-2", "Otra");

        // Mes cerrado: solo la descripción; el comprobante también se puede agregar
        await CerrarMesAsync(db, mesPasado);
        Assert.Equal("51123", await ErrorEditarAsync(db, suc, viejo, cat, mesPasado, 80m, prov, "R-2", "Otra"));
        await EditarAsync(db, suc, viejo, otraCat, mesPasado, 80m, prov, "R-2", "Descripción corregida");
        await ComprobanteAsync(db, suc, viejo, Clave());
        Assert.Equal("51123", await ErrorAnularGastoAsync(db, suc, viejo));

        var flags = await db.QueryFirstOrDefaultAsync<(bool Cerrado, bool Editable)>(
            "SELECT mes_cerrado, editable_fecha_monto FROM egr.fn_egreso_listar(@suc, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 1, @viejo)",
            new { suc, viejo });
        Assert.Equal((true, false), flags);
        flags = await db.QueryFirstOrDefaultAsync<(bool Cerrado, bool Editable)>(
            "SELECT mes_cerrado, editable_fecha_monto FROM egr.fn_egreso_listar(@suc, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 1, @actual)",
            new { suc, actual });
        Assert.Equal((false, true), flags);

        // Bitácora: cada edición con antes y después; sin cambios no se registra
        var antes = await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'EGR-01' AND accion = 'EDITAR' AND entidad_id = @actual", new { actual });
        await EditarAsync(db, suc, actual, otraCat, hoy, 250.75m, prov, "R-1", "Pago de agua");
        Assert.Equal(antes, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'EGR-01' AND accion = 'EDITAR' AND entidad_id = @actual", new { actual }));
        Assert.Equal(1L, antes);
    }

    [Fact]
    public async Task Solo_los_gastos_manuales_de_la_sucursal_se_editan_o_anulan_y_un_anulado_no_cambia()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var cat = await CategoriaAsync(db);
        var prov = await ComprasBaseTests.ProveedorAsync(db);
        var a = await InventarioBaseTests.ArticuloAsync(db);
        var hoy = await HoyAsync(db);
        var compra = await ComprasBaseTests.CompraAsync(db, suc, prov, "F-1", (a, 1, 10m));
        var deCompra = await db.ScalarAsync<int>("SELECT egreso_id FROM egr.egreso WHERE origen = 'COMPRA' AND origen_id = @compra", new { compra });

        Assert.Equal("51711", await ErrorEditarAsync(db, suc, deCompra, cat, hoy, 10m));
        Assert.Equal("51711", await ErrorAnularGastoAsync(db, suc, deCompra));
        Assert.Equal("51711", (await Assert.ThrowsAsync<PostgresException>(() => ComprobanteAsync(db, suc, deCompra, Clave()))).SqlState);

        var gasto = await GastoAsync(db, suc, cat);
        Assert.Equal("51710", await ErrorEditarAsync(db, otra, gasto, cat, hoy, 10m));
        Assert.Equal("51710", await ErrorAnularGastoAsync(db, otra, gasto));
        Assert.Equal("51710", await ErrorAnularGastoAsync(db, suc, int.MaxValue));

        Assert.Equal("51714", await ErrorAnularGastoAsync(db, suc, gasto, "  "));
        Assert.Equal("51714", await ErrorAnularGastoAsync(db, suc, gasto, new string('x', 501)));
        await AnularGastoAsync(db, suc, gasto, "  Duplicado  ");
        Assert.Equal(("ANULADO", "Duplicado"), await db.QueryFirstOrDefaultAsync<(string, string)>(
            "SELECT estado, motivo_anulacion FROM egr.egreso WHERE egreso_id = @gasto", new { gasto }));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'EGR-01' AND accion = 'ANULAR' AND entidad_id = @gasto", new { gasto }));

        Assert.Equal("51712", await ErrorAnularGastoAsync(db, suc, gasto));
        Assert.Equal("51712", await ErrorEditarAsync(db, suc, gasto, cat, hoy, 5m, descripcion: "Otra"));
        Assert.Equal("51712", (await Assert.ThrowsAsync<PostgresException>(() => ComprobanteAsync(db, suc, gasto, Clave()))).SqlState);
    }

    [Fact]
    public async Task El_comprobante_reemplazado_se_conserva_y_abrirlo_queda_en_la_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var cat = await CategoriaAsync(db);
        var primera = Clave();
        var gasto = await GastoAsync(db, suc, cat, comprobante: primera);
        var segunda = $"comprobantes/2026/12/{Guid.NewGuid():N}.png";

        var nuevo = await ComprobanteAsync(db, suc, gasto, segunda);

        var lista = (await db.QueryAsync<(int Id, bool Vigente, DateTime? Reemplazo, string? UsuarioReemplazo)>(
            "SELECT egreso_comprobante_id, vigente, fecha_reemplazo, usuario_reemplazo FROM egr.fn_gasto_comprobantes(@suc, @gasto)",
            new { suc, gasto })).ToList();
        Assert.Equal(2, lista.Count);
        Assert.Equal(nuevo, lista[0].Id);
        Assert.True(lista[0].Vigente);
        Assert.False(lista[1].Vigente);
        Assert.NotNull(lista[1].Reemplazo);
        Assert.NotNull(lista[1].UsuarioReemplazo);
        Assert.Empty(await db.QueryAsync<int>("SELECT egreso_comprobante_id FROM egr.fn_gasto_comprobantes(@otra, @gasto)", new { otra, gasto }));

        var fila = await db.QueryFirstOrDefaultAsync<(int? Comprobante, long Total)>(
            "SELECT comprobante_id, comprobantes FROM egr.fn_egreso_listar(@suc, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 1, @gasto)",
            new { suc, gasto });
        Assert.Equal(((int?)nuevo, 2L), fila);
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'EGR-01' AND accion = 'EDITAR' AND entidad_id = @gasto AND detalle::text LIKE '%COMPROBANTE%'",
            new { gasto }));

        // Abrir: el anterior también se puede ver; queda la bitácora; desde otra sucursal no existe
        var usuario = await InventarioBaseTests.UsuarioAdminAsync(db);
        var viejo = lista[1].Id;
        var abierto = await db.QueryFirstOrDefaultAsync<(string Clave, string Nombre, string Tipo)>(
            "SELECT * FROM egr.fn_gasto_comprobante_abrir(@suc, @viejo, 'VER', @usuario, NULL)", new { suc, viejo, usuario });
        Assert.Equal((primera, "recibo.pdf", "application/pdf"), abierto);
        await db.QueryAsync<string>("SELECT clave FROM egr.fn_gasto_comprobante_abrir(@suc, @nuevo, 'DESCARGAR', @usuario, NULL)",
            new { suc, nuevo, usuario });
        Assert.Equal(["DESCARGAR", "VER"], await db.QueryAsync<string>(
            "SELECT accion FROM seg.bitacora WHERE pantalla_codigo = 'EGR-01' AND entidad = 'egr.egreso_comprobante' AND entidad_id IN (@viejo, @nuevo) ORDER BY accion",
            new { viejo, nuevo }));
        Assert.Equal("51717", (await Assert.ThrowsAsync<PostgresException>(() => db.QueryAsync<string>(
            "SELECT clave FROM egr.fn_gasto_comprobante_abrir(@otra, @viejo, 'VER', @usuario, NULL)", new { otra, viejo, usuario }))).SqlState);

        // Datos inválidos del comprobante
        Assert.Equal("51716", (await Assert.ThrowsAsync<PostgresException>(() => ComprobanteAsync(db, suc, gasto, Clave(), "text/plain"))).SqlState);
        Assert.Equal("51716", (await Assert.ThrowsAsync<PostgresException>(() => ComprobanteAsync(db, suc, gasto, Clave(), tamano: 0))).SqlState);
    }

    [Fact]
    public async Task Los_egresos_y_sus_comprobantes_no_se_borran_ni_se_alteran_por_fuera()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var cat = await CategoriaAsync(db);
        var gasto = await GastoAsync(db, suc, cat, comprobante: Clave());

        async Task FallaAsync(string sql) => Assert.Equal("51715",
            (await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, new { gasto }))).SqlState);

        await FallaAsync("DELETE FROM egr.egreso_comprobante WHERE egreso_id = @gasto");
        await FallaAsync("UPDATE egr.egreso_comprobante SET clave = 'x' WHERE egreso_id = @gasto");
        await FallaAsync("DELETE FROM egr.egreso WHERE egreso_id = @gasto");
        await FallaAsync("UPDATE egr.egreso SET origen = 'COMPRA' WHERE egreso_id = @gasto");
        await FallaAsync("UPDATE egr.egreso SET sucursal_id = sucursal_id + 0, usuario_creacion_id = NULL WHERE egreso_id = @gasto");

        await AnularGastoAsync(db, suc, gasto);
        await FallaAsync("UPDATE egr.egreso SET estado = 'VIGENTE' WHERE egreso_id = @gasto");
        await FallaAsync("UPDATE egr.egreso SET descripcion = 'otra' WHERE egreso_id = @gasto");
    }

    [Fact]
    public async Task El_listado_trae_los_cuatro_origenes_de_la_sucursal_con_sus_filtros()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var cat = await CategoriaAsync(db);
        var prov = await ComprasBaseTests.ProveedorAsync(db);
        var a = await InventarioBaseTests.ArticuloAsync(db, costo: 3m);
        await InventarioBaseTests.AjusteAsync(db, suc, "INVENTARIO_INICIAL", (a, 10));
        var hoy = await HoyAsync(db);

        var manual = await GastoAsync(db, suc, cat, 40m, proveedor: prov, numero: "LUZ-01");
        var anulado = await GastoAsync(db, suc, cat, 10m);
        await AnularGastoAsync(db, suc, anulado);
        var compra = await ComprasBaseTests.CompraAsync(db, suc, prov, "C-77", (a, 2, 8m));
        var consumo = await db.ScalarAsync<int>(RegistrarConsumo, new
        {
            sucursal = suc, paciente = (int?)null, atencion = (int?)null, observacion = (string?)null,
            lineas = InventarioBaseTests.Lineas((a, 2)), usuario = await InventarioBaseTests.UsuarioAdminAsync(db)
        });
        await GastoAsync(db, otra, cat, 99m);

        async Task<List<(string Origen, string? Referencia)>> ListarAsync(string? origen = null, string? estado = null, string? texto = null,
            int? proveedor = null, int? categoria = null, DateTime? desde = null) =>
            (await db.QueryAsync<(string, string?)>(
                "SELECT origen, origen_referencia FROM egr.fn_egreso_listar(@suc, @desde::date, NULL, @origen, @categoria, @proveedor, @estado, @texto, 50) ORDER BY egreso_id",
                new { suc, desde, origen, categoria, proveedor, estado, texto })).ToList();

        var todos = await ListarAsync();
        Assert.Equal(["MANUAL", "MANUAL", "COMPRA", "CONSUMO"], todos.Select(t => t.Origen));
        Assert.Equal("Compra · Fact. C-77", todos[2].Referencia);
        Assert.Equal($"Consumo N.º {consumo}", todos[3].Referencia);
        Assert.Equal(["COMPRA", "CONSUMO"], (await ListarAsync(estado: "VIGENTE")).Select(t => t.Origen).Where(o => o != "MANUAL"));
        Assert.Single(await ListarAsync(estado: "ANULADO"));
        Assert.Equal(["CONSUMO"], (await ListarAsync(origen: "CONSUMO")).Select(t => t.Origen));
        Assert.Single(await ListarAsync(texto: "luz-0"));
        Assert.Equal(2, (await ListarAsync(proveedor: prov)).Count); // el manual y el de la compra
        Assert.Equal(2, (await ListarAsync(categoria: cat)).Count);
        Assert.Empty(await ListarAsync(desde: hoy.AddDays(1)));

        // Uno por id solo si es de la sucursal
        Assert.Empty(await db.QueryAsync<int>(
            "SELECT egreso_id FROM egr.fn_egreso_listar(@otra, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 1, @manual)", new { otra, manual }));
        // El tope se informa con el total
        Assert.Equal(4L, await db.ScalarAsync<long>(
            "SELECT total_filas FROM egr.fn_egreso_listar(@suc, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 1)", new { suc }));
        Assert.True(compra > 0);
    }

    // =====================================================================
    // EGR-02 · Consumo interno
    // =====================================================================

    private static async Task<int> ConsumoAsync(DbPrueba db, int sucursal, int? paciente = null, int? atencion = null,
        string? observacion = null, params (int Articulo, int Cantidad)[] lineas) =>
        await db.ScalarAsync<int>(RegistrarConsumo, new
        {
            sucursal, paciente, atencion, observacion, lineas = InventarioBaseTests.Lineas(lineas),
            usuario = await InventarioBaseTests.UsuarioAdminAsync(db)
        });

    private static async Task<string> ErrorConsumoAsync(DbPrueba db, int sucursal, string lineas, int? paciente = null,
        int? atencion = null, string? observacion = null) =>
        (await Assert.ThrowsAsync<PostgresException>(async () => await db.ScalarAsync<int>(RegistrarConsumo, new
        {
            sucursal, paciente, atencion, observacion, lineas, usuario = await InventarioBaseTests.UsuarioAdminAsync(db)
        }))).SqlState;

    private static async Task AnularConsumoAsync(DbPrueba db, int sucursal, int id, string? motivo = "Se registró de más") =>
        await db.ExecuteAsync("SELECT egr.fn_consumo_anular(@sucursal, @id, @motivo, @usuario, NULL)",
            new { sucursal, id, motivo, usuario = await InventarioBaseTests.UsuarioAdminAsync(db) });

    private static async Task<string> ErrorAnularConsumoAsync(DbPrueba db, int sucursal, int id, string? motivo = "Motivo") =>
        (await Assert.ThrowsAsync<PostgresException>(() => AnularConsumoAsync(db, sucursal, id, motivo))).SqlState;

    private static Task<int> ExistenciaAsync(DbPrueba db, int sucursal, int articulo) =>
        db.ScalarAsync<int>(
            "SELECT coalesce((SELECT cantidad FROM inv.existencia WHERE sucursal_id = @sucursal AND articulo_id = @articulo), 0)",
            new { sucursal, articulo });

    private static Task<int> PacienteAsync(DbPrueba db) =>
        db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES (@n, 'Prueba', DATE '1990-05-10', 'F') RETURNING paciente_id",
            new { n = Nombre("pac") });

    private static async Task<int> AtencionAsync(DbPrueba db, int paciente)
    {
        var medico = await db.ScalarAsync<int>("INSERT INTO cat.medico (nombre, activo) VALUES (@n, true) RETURNING medico_id",
            new { n = Nombre("med") });
        return await db.ScalarAsync<int>(
            "SELECT cli.fn_atencion_crear((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @paciente, @medico, NULL, 'Curación', NULL, NULL, NULL, NULL, NULL, NULL)",
            new { paciente, medico });
    }

    [Fact]
    public async Task El_consumo_saca_la_existencia_al_costo_promedio_y_genera_su_egreso()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var gasas = await InventarioBaseTests.ArticuloAsync(db, costo: 2.5m);
        var jeringa = await InventarioBaseTests.ArticuloAsync(db, costo: 1.333333m);
        await InventarioBaseTests.AjusteAsync(db, suc, "INVENTARIO_INICIAL", (gasas, 10), (jeringa, 5));
        await InventarioBaseTests.AjusteAsync(db, otra, "INVENTARIO_INICIAL", (gasas, 4));

        var id = await ConsumoAsync(db, suc, observacion: "  Curaciones del día  ", lineas: [(jeringa, 3), (gasas, 4)]);

        Assert.Equal(6, await ExistenciaAsync(db, suc, gasas));
        Assert.Equal(2, await ExistenciaAsync(db, suc, jeringa));
        Assert.Equal(4, await ExistenciaAsync(db, otra, gasas));

        var c = await db.QueryFirstOrDefaultAsync<(DateTime Fecha, decimal Total, string Estado, string Obs)>(
            "SELECT fecha, total, estado, observacion FROM egr.consumo WHERE consumo_id = @id", new { id });
        Assert.Equal((await HoyAsync(db), 14m, "VIGENTE", "Curaciones del día"), c); // 4·2.5 + 3·1.333333 = 13.999999 → 14.00

        var lineas = (await db.QueryAsync<(int Articulo, int Cantidad, decimal Costo, decimal Importe, int? Existencia)>(
            "SELECT articulo_id, cantidad, costo_unitario, importe, existencia_resultante FROM egr.fn_consumo_lineas(@id) ORDER BY orden",
            new { id })).ToList();
        Assert.Equal([(jeringa, 3, 1.333333m, 4m, (int?)2), (gasas, 4, 2.5m, 10m, (int?)6)], lineas);

        // Movimientos CONSUMO; el kárdex nombra el consumo
        var docs = await db.QueryAsync<string>(
            "SELECT DISTINCT inv.fn_movimiento_documento(origen_tabla, origen_id) FROM inv.movimiento WHERE origen_tabla = 'egr.consumo' AND origen_id = @id AND tipo = 'CONSUMO'",
            new { id });
        Assert.Equal([$"Consumo interno N.º {id}"], docs);

        var e = await db.QueryFirstOrDefaultAsync<(int Sucursal, decimal Monto, string Estado, string Categoria, string Descripcion)>(
            """
            SELECT e.sucursal_id, e.monto, e.estado, g.codigo, e.descripcion
            FROM egr.egreso e JOIN cat.categoria_gasto g ON g.categoria_gasto_id = e.categoria_gasto_id
            WHERE e.origen = 'CONSUMO' AND e.origen_id = @id
            """, new { id });
        Assert.Equal((suc, 14m, "VIGENTE", "CONSUMO", $"Consumo interno N.º {id}"), e);
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'EGR-02' AND accion = 'CREAR' AND entidad_id = @id", new { id }));
    }

    [Fact]
    public async Task Un_consumo_valorado_en_0_no_genera_egreso()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var muestra = await InventarioBaseTests.ArticuloAsync(db, costo: 0m);
        await InventarioBaseTests.AjusteAsync(db, suc, "INVENTARIO_INICIAL", (muestra, 3));

        var id = await ConsumoAsync(db, suc, lineas: [(muestra, 2)]);

        Assert.Equal(0m, await db.ScalarAsync<decimal>("SELECT total FROM egr.consumo WHERE consumo_id = @id", new { id }));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM egr.egreso WHERE origen = 'CONSUMO' AND origen_id = @id", new { id }));
        Assert.Equal(1, await ExistenciaAsync(db, suc, muestra));
        // Y se anula sin egreso que anular
        await AnularConsumoAsync(db, suc, id);
        Assert.Equal(3, await ExistenciaAsync(db, suc, muestra));
    }

    [Fact]
    public async Task Los_datos_del_consumo_se_validan_y_sin_existencia_se_rechaza()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var a = await InventarioBaseTests.ArticuloAsync(db);
        var b = await InventarioBaseTests.ArticuloAsync(db);
        var sinControl = await InventarioBaseTests.ArticuloAsync(db, controla: false);
        var inactivo = await InventarioBaseTests.ArticuloAsync(db);
        await InventarioBaseTests.AjusteAsync(db, suc, "INVENTARIO_INICIAL", (a, 5), (b, 1), (inactivo, 2));
        await db.ExecuteAsync("UPDATE cat.articulo SET activo = false WHERE articulo_id = @inactivo", new { inactivo });
        string L(params (int, int)[] l) => InventarioBaseTests.Lineas(l);

        Assert.Equal("51720", await ErrorConsumoAsync(db, suc, "[]"));
        Assert.Equal("51720", await ErrorConsumoAsync(db, suc, "{}"));
        Assert.Equal("51720", await ErrorConsumoAsync(db, suc, "[5]"));
        Assert.Equal("51720", await ErrorConsumoAsync(db, suc, L(Enumerable.Range(1, 101).Select(i => (i, 1)).ToArray())));
        Assert.Equal("51723", await ErrorConsumoAsync(db, suc, """[{"cantidad": 1}]"""));
        Assert.Equal("51722", await ErrorConsumoAsync(db, suc, L((a, 1), (a, 2))));
        Assert.Equal("51721", await ErrorConsumoAsync(db, suc, L((a, 0))));
        Assert.Equal("51721", await ErrorConsumoAsync(db, suc, L((a, 10_000))));
        Assert.Equal("51721", await ErrorConsumoAsync(db, suc, $$"""[{"articulo_id": {{a}}, "cantidad": 1.5}]"""));
        Assert.Equal("51723", await ErrorConsumoAsync(db, suc, L((inactivo, 1))));
        Assert.Equal("51723", await ErrorConsumoAsync(db, suc, L((int.MaxValue, 1))));
        Assert.Equal("51724", await ErrorConsumoAsync(db, suc, L((sinControl, 1))));
        Assert.Equal("51726", await ErrorConsumoAsync(db, suc, L((a, 1)), observacion: new string('x', 501)));
        Assert.Equal("51725", await ErrorConsumoAsync(db, suc, L((a, 1)), paciente: int.MaxValue));
        Assert.Equal("51725", await ErrorConsumoAsync(db, suc, L((a, 1)), atencion: int.MaxValue));

        // Sin existencia suficiente: se rechaza todo (la línea que alcanzaba tampoco sale)
        Assert.Equal("51512", await ErrorConsumoAsync(db, suc, L((a, 2), (b, 2))));
        Assert.Equal(5, await ExistenciaAsync(db, suc, a));

        // 100 líneas sí se admiten (validación de formato antes que de artículos)
        Assert.Equal("51723", await ErrorConsumoAsync(db, suc, L(Enumerable.Range(1, 100).Select(i => (-i, 1)).ToArray())));

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM egr.consumo WHERE sucursal_id = @suc", new { suc }));
    }

    [Fact]
    public async Task Con_atencion_el_paciente_sale_de_ella_y_al_eliminar_el_historial_el_consumo_pierde_el_vinculo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var a = await InventarioBaseTests.ArticuloAsync(db, costo: 5m);
        await InventarioBaseTests.AjusteAsync(db, suc, "INVENTARIO_INICIAL", (a, 10));
        var paciente = await PacienteAsync(db);
        var otro = await PacienteAsync(db);
        var atencion = await AtencionAsync(db, paciente);

        Assert.Equal("51725", await ErrorConsumoAsync(db, suc, InventarioBaseTests.Lineas((a, 1)), paciente: otro, atencion: atencion));

        var conAtencion = await ConsumoAsync(db, suc, atencion: atencion, lineas: [(a, 2)]);
        var soloPaciente = await ConsumoAsync(db, suc, paciente: paciente, lineas: [(a, 1)]);
        Assert.Equal(((int?)paciente, (int?)atencion), await db.QueryFirstOrDefaultAsync<(int?, int?)>(
            "SELECT paciente_id, atencion_id FROM egr.consumo WHERE consumo_id = @conAtencion", new { conAtencion }));

        // CLI-05: con EGR-02 · VER aparecen con artículos, cantidades, valor y sucursal; sin ese permiso no
        var hoy = await HoyAsync(db);
        var eventos = (await db.QueryAsync<(string Tipo, int Ref, string Titulo, string? Detalle, decimal? Monto, string? Sucursal)>(
            "SELECT tipo, referencia_id, titulo, detalle, monto, sucursal FROM cli.fn_historial_listar(@paciente, @hoy::date, @hoy::date, 200, false, true) WHERE tipo = 'CONSUMO' ORDER BY referencia_id",
            new { paciente, hoy })).ToList();
        Assert.Equal([conAtencion, soloPaciente], eventos.Select(e => e.Ref));
        Assert.Equal($"Consumo N.º {conAtencion}", eventos[0].Titulo);
        Assert.Contains("× 2", eventos[0].Detalle);
        Assert.Equal(10m, eventos[0].Monto);
        Assert.NotNull(eventos[0].Sucursal);
        Assert.Empty(await db.QueryAsync<string>(
            "SELECT tipo FROM cli.fn_historial_listar(@paciente, @hoy::date, @hoy::date, 200, true, false) WHERE tipo = 'CONSUMO'",
            new { paciente, hoy }));

        // Eliminar el historial clínico: los consumos se conservan sin la atención
        var nombres = await db.ScalarAsync<string>("SELECT nombres FROM pac.paciente WHERE paciente_id = @paciente", new { paciente });
        await db.ExecuteAsync("SELECT cli.fn_historial_eliminar(@paciente, 'Pedido del paciente', @nombre, @usuario, NULL)",
            new { paciente, nombre = nombres + " Prueba", usuario = await InventarioBaseTests.UsuarioAdminAsync(db) });
        Assert.Equal(((int?)paciente, (int?)null, "VIGENTE"), await db.QueryFirstOrDefaultAsync<(int?, int?, string)>(
            "SELECT paciente_id, atencion_id, estado FROM egr.consumo WHERE consumo_id = @conAtencion", new { conAtencion }));
        Assert.Equal(7, await ExistenciaAsync(db, suc, a));
    }

    [Fact]
    public async Task Anular_devuelve_la_existencia_al_costo_de_la_linea_y_anula_el_egreso()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var a = await InventarioBaseTests.ArticuloAsync(db, costo: 4m);
        await InventarioBaseTests.AjusteAsync(db, suc, "INVENTARIO_INICIAL", (a, 10));
        var id = await ConsumoAsync(db, suc, lineas: [(a, 3)]);
        // El costo promedio cambia después: la devolución usa el de la línea
        await db.ExecuteAsync("UPDATE cat.articulo SET costo_promedio = 9 WHERE articulo_id = @a", new { a });

        Assert.Equal("51729", await ErrorAnularConsumoAsync(db, suc, id, "  "));
        Assert.Equal("51729", await ErrorAnularConsumoAsync(db, suc, id, new string('x', 501)));
        Assert.Equal("51727", await ErrorAnularConsumoAsync(db, otra, id));
        Assert.Equal("51727", await ErrorAnularConsumoAsync(db, suc, int.MaxValue));

        await AnularConsumoAsync(db, suc, id, "  Error de registro ");

        Assert.Equal(10, await ExistenciaAsync(db, suc, a));
        Assert.Equal(("ANULADO", "Error de registro"), await db.QueryFirstOrDefaultAsync<(string, string)>(
            "SELECT estado, motivo_anulacion FROM egr.consumo WHERE consumo_id = @id", new { id }));
        Assert.Equal(("ANULADO", "Error de registro"), await db.QueryFirstOrDefaultAsync<(string, string)>(
            "SELECT estado, motivo_anulacion FROM egr.egreso WHERE origen = 'CONSUMO' AND origen_id = @id", new { id }));
        Assert.Equal((3, 4m), await db.QueryFirstOrDefaultAsync<(int, decimal)>(
            "SELECT cantidad, costo_unitario FROM inv.movimiento WHERE origen_tabla = 'egr.consumo' AND origen_id = @id AND tipo = 'DEV_ANULACION'",
            new { id }));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'EGR-02' AND accion = 'ANULAR' AND entidad_id = @id", new { id }));

        Assert.Equal("51728", await ErrorAnularConsumoAsync(db, suc, id));
        Assert.Equal(10, await ExistenciaAsync(db, suc, a));
    }

    [Fact]
    public async Task Con_el_mes_cerrado_no_se_registra_ni_se_anula_un_consumo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var a = await InventarioBaseTests.ArticuloAsync(db);
        await InventarioBaseTests.AjusteAsync(db, suc, "INVENTARIO_INICIAL", (a, 10));
        var id = await ConsumoAsync(db, suc, lineas: [(a, 1)]);

        await CerrarMesAsync(db, await HoyAsync(db));

        Assert.Equal("51123", await ErrorConsumoAsync(db, suc, InventarioBaseTests.Lineas((a, 1))));
        Assert.Equal("51123", await ErrorAnularConsumoAsync(db, suc, id));
        Assert.Equal(9, await ExistenciaAsync(db, suc, a));
    }

    [Fact]
    public async Task Los_consumos_no_se_modifican_ni_se_borran_solo_se_anulan()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var a = await InventarioBaseTests.ArticuloAsync(db);
        await InventarioBaseTests.AjusteAsync(db, suc, "INVENTARIO_INICIAL", (a, 10));
        var id = await ConsumoAsync(db, suc, lineas: [(a, 1)]);

        async Task FallaAsync(string sql) => Assert.Equal("51730",
            (await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, new { id }))).SqlState);

        await FallaAsync("UPDATE egr.consumo_linea SET cantidad = 9 WHERE consumo_id = @id");
        await FallaAsync("DELETE FROM egr.consumo_linea WHERE consumo_id = @id");
        await FallaAsync("UPDATE egr.consumo SET total = 0 WHERE consumo_id = @id");
        await FallaAsync("UPDATE egr.consumo SET observacion = 'x' WHERE consumo_id = @id");
        await FallaAsync("DELETE FROM egr.consumo WHERE consumo_id = @id");

        await AnularConsumoAsync(db, suc, id);
        await FallaAsync("UPDATE egr.consumo SET estado = 'VIGENTE' WHERE consumo_id = @id");
    }

    [Fact]
    public async Task El_listado_de_consumos_es_de_la_sucursal_y_filtra_por_fechas_paciente_y_estado()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var a = await InventarioBaseTests.ArticuloAsync(db, costo: 2m);
        await InventarioBaseTests.AjusteAsync(db, suc, "INVENTARIO_INICIAL", (a, 10));
        await InventarioBaseTests.AjusteAsync(db, otra, "INVENTARIO_INICIAL", (a, 10));
        var paciente = await PacienteAsync(db);
        var hoy = await HoyAsync(db);

        var c1 = await ConsumoAsync(db, suc, paciente: paciente, lineas: [(a, 2)]);
        var c2 = await ConsumoAsync(db, suc, lineas: [(a, 1)]);
        var c3 = await ConsumoAsync(db, otra, lineas: [(a, 1)]);
        await AnularConsumoAsync(db, suc, c2);

        async Task<List<int>> ListarAsync(int sucursal, int? pac = null, string? estado = null, DateTime? desde = null, int? id = null) =>
            (await db.QueryAsync<int>(
                "SELECT consumo_id FROM egr.fn_consumo_listar(@sucursal, @desde::date, NULL, @pac, @estado, 50, @id)",
                new { sucursal, desde, pac, estado, id })).ToList();

        Assert.Equal([c2, c1], await ListarAsync(suc));
        Assert.Equal([c1], await ListarAsync(suc, pac: paciente));
        Assert.Equal([c2], await ListarAsync(suc, estado: "ANULADO"));
        Assert.Empty(await ListarAsync(suc, desde: hoy.AddDays(1)));
        Assert.Equal([c3], await ListarAsync(otra));
        Assert.Empty(await ListarAsync(suc, id: c3));

        var fila = await db.QueryFirstOrDefaultAsync<(long Lineas, long Unidades, decimal Total, string? Paciente, string? EgresoEstado)>(
            "SELECT lineas, unidades, total, paciente_nombre, egreso_estado FROM egr.fn_consumo_listar(@suc, NULL, NULL, NULL, NULL, 1, @c1)",
            new { suc, c1 });
        Assert.Equal((1L, 2L, 4m, "VIGENTE"), (fila.Lineas, fila.Unidades, fila.Total, fila.EgresoEstado));
        Assert.StartsWith("[PRUEBA]", fila.Paciente);
    }
}
