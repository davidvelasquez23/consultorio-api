using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Fase 5A: reglas de inventario que hace cumplir la base (existencias, movimientos, ajustes, kárdex y
/// alertas). Todo se revierte. Cada prueba usa su propia sucursal y sus propios artículos.
/// </summary>
public sealed class InventarioBaseTests
{
    private const string Registrar =
        "SELECT inv.fn_ajuste_registrar(@sucursal, @motivo, @observacion, @lineas::jsonb, @usuario, NULL)";

    private static string Nombre(string prefijo) => "[PRUEBA] " + DbPrueba.NombreUnico(prefijo);

    internal static Task<int> UsuarioAdminAsync(DbPrueba db) =>
        db.ScalarAsync<int>("SELECT usuario_id FROM seg.usuario WHERE nombre_usuario = 'admin'");

    /// <summary>Artículo de prueba en una categoría nueva.</summary>
    internal static Task<int> ArticuloAsync(DbPrueba db, decimal costo = 10m, bool controla = true, int minima = 0,
        string? nombre = null) =>
        db.ScalarAsync<int>(
            """
            WITH c AS (INSERT INTO cat.categoria_articulo (nombre) VALUES (@n) RETURNING categoria_articulo_id)
            INSERT INTO cat.articulo (nombre, presentacion, categoria_articulo_id, impuesto_id, precio, costo_promedio,
                                      controla_inventario, existencia_minima)
            SELECT @n, 'Tableta', c.categoria_articulo_id, (SELECT min(impuesto_id) FROM cat.impuesto), 20, @costo,
                   @controla, @minima
            FROM c
            RETURNING articulo_id
            """, new { n = nombre ?? Nombre("art"), costo, controla, minima });

    internal static string Lineas(params (int Articulo, int Cantidad)[] lineas) =>
        JsonSerializer.Serialize(lineas.Select(l => new { articulo_id = l.Articulo, cantidad = l.Cantidad }));

    internal static async Task<int> AjusteAsync(DbPrueba db, int sucursal, string motivo, params (int Articulo, int Cantidad)[] lineas) =>
        await db.ScalarAsync<int>(Registrar,
            new { sucursal, motivo, observacion = (string?)null, lineas = Lineas(lineas), usuario = await UsuarioAdminAsync(db) });

    private static async Task<string> ErrorAsync(DbPrueba db, int sucursal, string motivo, string lineas, string? observacion = null) =>
        (await Assert.ThrowsAsync<PostgresException>(async () => await db.ScalarAsync<int>(Registrar,
            new { sucursal, motivo, observacion, lineas, usuario = await UsuarioAdminAsync(db) }))).SqlState;

    private static Task<int> ExistenciaAsync(DbPrueba db, int sucursal, int articulo) =>
        db.ScalarAsync<int>(
            "SELECT coalesce((SELECT cantidad FROM inv.existencia WHERE sucursal_id = @sucursal AND articulo_id = @articulo), 0)",
            new { sucursal, articulo });

    private static Task<int> SiguienteNumeroAsync(DbPrueba db) =>
        db.ScalarAsync<int>("SELECT numero_siguiente FROM inv.ajuste_correlativo");

    // ---------- Ajustes y movimientos ----------

    [Fact]
    public async Task El_ajuste_suma_y_resta_con_movimientos_ligados_a_su_origen_y_no_cambia_el_costo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var a = await ArticuloAsync(db, costo: 12.5m);
        var b = await ArticuloAsync(db, costo: 3m);

        var inicial = await AjusteAsync(db, suc, "INVENTARIO_INICIAL", (a, 10), (b, 4));
        var conteo = await AjusteAsync(db, suc, "CONTEO_FISICO", (a, -3), (b, 2));

        Assert.Equal(7, await ExistenciaAsync(db, suc, a));
        Assert.Equal(6, await ExistenciaAsync(db, suc, b));

        // Cada línea es un movimiento AJUSTE con su origen, el costo del momento y la existencia que dejó
        var movs = (await db.QueryAsync<(string Tipo, string Tabla, int Origen, int Cantidad, decimal Costo, int Saldo)>(
            """
            SELECT tipo, origen_tabla, origen_id, cantidad, costo_unitario, existencia_resultante
            FROM inv.movimiento WHERE sucursal_id = @suc AND articulo_id = @a ORDER BY movimiento_id
            """, new { suc, a })).ToList();
        Assert.Equal([("AJUSTE", "inv.ajuste", inicial, 10, 12.5m, 10), ("AJUSTE", "inv.ajuste", conteo, -3, 12.5m, 7)], movs);

        // El ajuste no cambia el costo promedio
        Assert.Equal(12.5m, await db.ScalarAsync<decimal>("SELECT costo_promedio FROM cat.articulo WHERE articulo_id = @a", new { a }));

        // Números consecutivos, fecha de hoy, en la bitácora
        var numeros = (await db.QueryAsync<int>("SELECT numero FROM inv.ajuste WHERE ajuste_id IN (@inicial, @conteo) ORDER BY numero",
            new { inicial, conteo })).ToList();
        Assert.Equal(numeros[0] + 1, numeros[1]);
        Assert.True(await db.ScalarAsync<bool>("SELECT fecha::date = cfg.fn_ahora()::date FROM inv.ajuste WHERE ajuste_id = @conteo",
            new { conteo }));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'INV-03' AND accion = 'CREAR' AND entidad_id = @conteo",
            new { conteo }));

        // Listado de la sucursal con sus totales
        var fila = await db.QueryFirstOrDefaultAsync<(long Lineas, long Suman, long Restan, decimal Valor)>(
            "SELECT lineas, unidades_suman, unidades_restan, valor FROM inv.fn_ajuste_listar(@suc, NULL, NULL, NULL, 10, @conteo)",
            new { suc, conteo });
        Assert.Equal((2L, 2L, 3L, -31.5m), fila);
    }

    [Fact]
    public async Task Movimientos_y_ajustes_no_se_modifican_ni_se_borran()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var a = await ArticuloAsync(db);
        var ajuste = await AjusteAsync(db, suc, "INVENTARIO_INICIAL", (a, 5));

        async Task FallaAsync(string sql) => Assert.Equal("51501",
            (await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, new { ajuste }))).SqlState);

        await FallaAsync("UPDATE inv.movimiento SET cantidad = 50 WHERE origen_tabla = 'inv.ajuste' AND origen_id = @ajuste");
        await FallaAsync("DELETE FROM inv.movimiento WHERE origen_tabla = 'inv.ajuste' AND origen_id = @ajuste");
        await FallaAsync("UPDATE inv.ajuste SET observacion = 'x' WHERE ajuste_id = @ajuste");
        await FallaAsync("DELETE FROM inv.ajuste_linea WHERE ajuste_id = @ajuste");
        await FallaAsync("UPDATE inv.ajuste_linea SET cantidad = 9 WHERE ajuste_id = @ajuste");
    }

    [Fact]
    public async Task Ninguna_linea_que_resta_deja_la_existencia_en_negativo_y_el_ajuste_es_todo_o_nada()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var a = await ArticuloAsync(db);
        var b = await ArticuloAsync(db);
        await AjusteAsync(db, suc, "INVENTARIO_INICIAL", (a, 5), (b, 5));
        var siguiente = await SiguienteNumeroAsync(db);

        Assert.Equal("51512", await ErrorAsync(db, suc, "MERMA_VENCIMIENTO", Lineas((b, -1), (a, -6))));
        // Nada quedó: ni la línea que sí alcanzaba, ni el número (sin huecos)
        Assert.Equal(5, await ExistenciaAsync(db, suc, b));
        Assert.Equal(siguiente, await SiguienteNumeroAsync(db));

        // Hasta cero sí
        await AjusteAsync(db, suc, "MERMA_VENCIMIENTO", (a, -5));
        Assert.Equal(0, await ExistenciaAsync(db, suc, a));
        Assert.Equal(siguiente + 1, await SiguienteNumeroAsync(db));
        // Sin existencia (ni fila) tampoco resta
        var c = await ArticuloAsync(db);
        Assert.Equal("51512", await ErrorAsync(db, suc, "OTRO", Lineas((c, -1))));
    }

    [Fact]
    public async Task El_inventario_inicial_solo_suma_y_solo_para_articulos_sin_movimientos_en_esa_sucursal()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var a = await ArticuloAsync(db);

        Assert.Equal("51510", await ErrorAsync(db, suc, "INVENTARIO_INICIAL", Lineas((a, -2))));

        await AjusteAsync(db, suc, "CONTEO_FISICO", (a, 3));
        Assert.Equal("51511", await ErrorAsync(db, suc, "INVENTARIO_INICIAL", Lineas((a, 2))));

        // En otra sucursal el artículo no tiene movimientos: sí se carga
        await AjusteAsync(db, otra, "INVENTARIO_INICIAL", (a, 2));
        Assert.Equal(3, await ExistenciaAsync(db, suc, a));
        Assert.Equal(2, await ExistenciaAsync(db, otra, a));
    }

    [Fact]
    public async Task Solo_entran_articulos_activos_con_control_de_inventario_y_los_datos_se_validan()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var a = await ArticuloAsync(db);
        var sinControl = await ArticuloAsync(db, controla: false);
        var inactivo = await ArticuloAsync(db);
        await db.ExecuteAsync("UPDATE cat.articulo SET activo = false WHERE articulo_id = @inactivo", new { inactivo });

        Assert.Equal("51508", await ErrorAsync(db, suc, "OTRO", Lineas((inactivo, 1))));
        Assert.Equal("51508", await ErrorAsync(db, suc, "OTRO", Lineas((int.MaxValue, 1))));
        Assert.Equal("51509", await ErrorAsync(db, suc, "OTRO", Lineas((sinControl, 1))));
        Assert.Equal("51502", await ErrorAsync(db, suc, "TRASPASO", Lineas((a, 1))));
        Assert.Equal("51503", await ErrorAsync(db, suc, "OTRO", Lineas((a, 1)), new string('x', 501)));
        Assert.Equal("51504", await ErrorAsync(db, suc, "OTRO", "[]"));
        Assert.Equal("51506", await ErrorAsync(db, suc, "OTRO", Lineas((a, 1), (a, 2))));
        Assert.Equal("51505", await ErrorAsync(db, suc, "OTRO", Lineas((a, 0))));
        Assert.Equal("51505", await ErrorAsync(db, suc, "OTRO", """[{"articulo_id": 1, "cantidad": 1.5}]"""));
        Assert.Equal("51505", await ErrorAsync(db, suc, "OTRO", Lineas((a, 1_000_000))));
        Assert.Equal("51507", await ErrorAsync(db, suc, "OTRO",
            Lineas(Enumerable.Range(1, 501).Select(i => (i, 1)).ToArray())));
    }

    [Fact]
    public async Task No_se_ajusta_en_un_mes_cerrado_ni_en_una_sucursal_inactiva()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var a = await ArticuloAsync(db);

        await db.ExecuteAsync("UPDATE cfg.sucursal SET activo = false WHERE sucursal_id = @suc", new { suc });
        Assert.Equal("51139", await ErrorAsync(db, suc, "OTRO", Lineas((a, 1))));
        await db.ExecuteAsync("UPDATE cfg.sucursal SET activo = true WHERE sucursal_id = @suc", new { suc });

        await db.ExecuteAsync(
            """
            INSERT INTO cfg.cierre_mes (anio, mes, estado, fecha_cierre)
            SELECT extract(year FROM cfg.fn_ahora()), extract(month FROM cfg.fn_ahora()), 'CERRADO', cfg.fn_ahora()
            WHERE NOT EXISTS (SELECT 1 FROM cfg.cierre_mes WHERE anio = extract(year FROM cfg.fn_ahora())
                                                              AND mes = extract(month FROM cfg.fn_ahora()))
            """);
        await db.ExecuteAsync(
            """
            UPDATE cfg.cierre_mes SET estado = 'CERRADO'
            WHERE anio = extract(year FROM cfg.fn_ahora()) AND mes = extract(month FROM cfg.fn_ahora())
            """);
        Assert.Equal("51123", await ErrorAsync(db, suc, "OTRO", Lineas((a, 1))));
        Assert.Equal(0, await ExistenciaAsync(db, suc, a));
    }

    [Fact]
    public async Task Con_un_movimiento_real_MNT03_ya_no_edita_el_costo_ni_el_control()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var a = await ArticuloAsync(db, costo: 10m);
        Assert.False(await db.ScalarAsync<bool>("SELECT cat.fn_articulo_tiene_movimientos(@a)", new { a }));

        await AjusteAsync(db, suc, "INVENTARIO_INICIAL", (a, 1));

        Assert.True(await db.ScalarAsync<bool>("SELECT tiene_movimientos FROM cat.fn_articulo_listar(NULL, NULL, NULL, 1, @a)", new { a }));
        var (nombre, categoria, impuesto) = await db.QueryFirstOrDefaultAsync<(string, int, int)>(
            "SELECT nombre, categoria_articulo_id, impuesto_id FROM cat.articulo WHERE articulo_id = @a", new { a });
        const string editar =
            "SELECT cat.fn_articulo_editar(@a, NULL, @nombre, 'Tableta', @categoria, @impuesto, 20, @costo, @controla, 0, NULL, NULL)";
        Assert.Equal("51214", (await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync(editar, new { a, nombre, categoria, impuesto, costo = 11m, controla = true }))).SqlState);
        Assert.Equal("51214", (await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync(editar, new { a, nombre, categoria, impuesto, costo = 10m, controla = false }))).SqlState);
    }

    // ---------- Existencias y alertas ----------

    [Fact]
    public async Task La_existencia_es_por_sucursal_con_su_estado_y_las_alertas_solo_de_activos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var marca = Nombre("est");
        var normal = await ArticuloAsync(db, minima: 5, nombre: marca + " A");
        var bajo = await ArticuloAsync(db, minima: 5, nombre: marca + " B");
        var agotado = await ArticuloAsync(db, minima: 5, nombre: marca + " C");
        var inactivo = await ArticuloAsync(db, minima: 5, nombre: marca + " D");
        await AjusteAsync(db, suc, "INVENTARIO_INICIAL", (normal, 5), (bajo, 4), (inactivo, 1));
        await AjusteAsync(db, otra, "INVENTARIO_INICIAL", (agotado, 9));
        await db.ExecuteAsync("UPDATE cat.articulo SET activo = false WHERE articulo_id = @inactivo", new { inactivo });

        var filas = (await db.QueryAsync<(int Id, int Existencia, string Estado)>(
            "SELECT articulo_id, existencia, estado FROM inv.fn_existencia_listar(@suc, @marca, NULL, NULL, 50)",
            new { suc, marca })).ToList();
        // El inactivo sale porque aún tiene existencia; "agotado" solo tiene existencia en la otra sucursal
        Assert.Equal([(normal, 5, "NORMAL"), (bajo, 4, "BAJO_MINIMO"), (agotado, 0, "AGOTADO"), (inactivo, 1, "BAJO_MINIMO")], filas);

        // Alertas (revisión 8B, V042): "agotado" nunca tuvo movimientos en esta sucursal, así que no sale como agotado
        var alertas = (await db.QueryAsync<int>(
            "SELECT articulo_id FROM inv.fn_existencia_listar(@suc, @marca, NULL, 'ALERTA', 50)", new { suc, marca })).ToList();
        Assert.Equal([bajo], alertas);

        Assert.Equal([(agotado, 9, "NORMAL")], (await db.QueryAsync<(int, int, string)>(
            "SELECT articulo_id, existencia, estado FROM inv.fn_existencia_listar(@otra, @marca, NULL, 'NORMAL', 50)",
            new { otra, marca })).ToList());
    }

    [Fact]
    public async Task En_las_alertas_un_agotado_cuenta_solo_si_tuvo_movimientos_en_la_sucursal()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var marca = Nombre("ago");
        var vendido = await ArticuloAsync(db, minima: 5, nombre: marca + " A");      // entró y salió: agotado
        var nunca = await ArticuloAsync(db, minima: 5, nombre: marca + " B");        // nunca se movió aquí
        var enOtra = await ArticuloAsync(db, minima: 5, nombre: marca + " C");       // solo se movió en la otra sucursal
        var bajo = await ArticuloAsync(db, minima: 5, nombre: marca + " D");         // bajo mínimo: sigue igual
        await AjusteAsync(db, suc, "INVENTARIO_INICIAL", (vendido, 3), (bajo, 2));
        await AjusteAsync(db, suc, "CONTEO_FISICO", (vendido, -3));
        await AjusteAsync(db, otra, "INVENTARIO_INICIAL", (enOtra, 4));
        await AjusteAsync(db, otra, "CONTEO_FISICO", (enOtra, -4));

        var alertas = (await db.QueryAsync<(int Id, string Estado)>(
            "SELECT articulo_id, estado FROM inv.fn_existencia_listar(@suc, @marca, NULL, 'ALERTA', 50)", new { suc, marca })).ToList();
        Assert.Equal([(vendido, "AGOTADO"), (bajo, "BAJO_MINIMO")], alertas);

        // En la otra sucursal, el que se movió ahí sí es agotado
        Assert.Equal([enOtra], (await db.QueryAsync<int>(
            "SELECT articulo_id FROM inv.fn_existencia_listar(@otra, @marca, NULL, 'ALERTA', 50)", new { otra, marca })).ToList());

        // INV-01 no cambia: el filtro AGOTADO sigue mostrando también los que nunca se movieron
        Assert.Equal([vendido, nunca, enOtra], (await db.QueryAsync<int>(
            "SELECT articulo_id FROM inv.fn_existencia_listar(@suc, @marca, NULL, 'AGOTADO', 50)", new { suc, marca })).ToList());
    }

    // ---------- Kárdex e impresiones ----------

    [Fact]
    public async Task El_kardex_trae_saldo_inicial_movimientos_del_rango_y_su_documento()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var a = await ArticuloAsync(db, costo: 4m);
        var usuario = await UsuarioAdminAsync(db);

        // Un movimiento anterior al rango (insertado directo con fecha pasada) da el saldo inicial
        var viejo = await AjusteAsync(db, suc, "OTRO", (await ArticuloAsync(db), 1));
        await db.ExecuteAsync(
            """
            INSERT INTO inv.movimiento (sucursal_id, articulo_id, tipo, origen_tabla, origen_id, fecha, cantidad, costo_unitario,
                                        existencia_resultante, usuario_id)
            VALUES (@suc, @a, 'AJUSTE', 'inv.ajuste', @viejo, cfg.fn_ahora() - interval '40 days', 8, 4, 8, @usuario)
            """, new { suc, a, viejo, usuario });
        await db.ExecuteAsync("INSERT INTO inv.existencia (articulo_id, sucursal_id, cantidad) VALUES (@a, @suc, 8)", new { a, suc });

        var ajuste = await AjusteAsync(db, suc, "MERMA_VENCIMIENTO", (a, -3));
        var numero = await db.ScalarAsync<int>("SELECT numero FROM inv.ajuste WHERE ajuste_id = @ajuste", new { ajuste });

        Assert.Equal(8, await db.ScalarAsync<int>("SELECT inv.fn_kardex_saldo_inicial(@suc, @a, cfg.fn_ahora()::date - 7)", new { suc, a }));
        var filas = (await db.QueryAsync<(string Tipo, string Documento, int? Entrada, int? Salida, int Saldo)>(
            "SELECT tipo, documento, entrada, salida, existencia_resultante FROM inv.fn_kardex(@suc, @a, cfg.fn_ahora()::date - 7, cfg.fn_ahora()::date, 50)",
            new { suc, a })).ToList();
        Assert.Equal([("AJUSTE", $"Ajuste N.º {numero} · Merma o vencimiento", null, 3, 5)], filas);

        // Otra sucursal no ve estos movimientos
        var otra = await db.CrearSucursalAsync();
        Assert.Empty(await db.QueryAsync<long>(
            "SELECT movimiento_id FROM inv.fn_kardex(@otra, @a, cfg.fn_ahora()::date - 60, cfg.fn_ahora()::date, 50)", new { otra, a }));

        Assert.Equal("51514", (await Assert.ThrowsAsync<PostgresException>(() => db.QueryAsync<long>(
            "SELECT movimiento_id FROM inv.fn_kardex(@suc, @a, cfg.fn_ahora()::date, cfg.fn_ahora()::date - 1, 50)", new { suc, a }))).SqlState);
        Assert.Equal("51515", (await Assert.ThrowsAsync<PostgresException>(() => db.QueryAsync<long>(
            "SELECT movimiento_id FROM inv.fn_kardex(@suc, 2147483647, cfg.fn_ahora()::date, cfg.fn_ahora()::date, 50)", new { suc }))).SqlState);

        // Impresión: saldos y bitácora INV-04
        var doc = JsonDocument.Parse(await db.ScalarAsync<string>(
            "SELECT inv.fn_kardex_imprimir(@suc, @a, cfg.fn_ahora()::date - 7, cfg.fn_ahora()::date, @usuario, NULL)::text",
            new { suc, a, usuario })).RootElement;
        Assert.Equal(8, doc.GetProperty("saldoInicial").GetInt32());
        Assert.Equal(5, doc.GetProperty("saldoFinal").GetInt32());
        Assert.False(doc.GetProperty("truncado").GetBoolean());
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'INV-04' AND accion = 'IMPRIMIR' AND entidad_id = @a", new { a }));
    }

    [Fact]
    public async Task El_ajuste_se_imprime_solo_en_su_sucursal_y_queda_en_la_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var a = await ArticuloAsync(db, costo: 2.5m);
        var usuario = await UsuarioAdminAsync(db);
        var ajuste = await AjusteAsync(db, suc, "INVENTARIO_INICIAL", (a, 4));

        var doc = JsonDocument.Parse(await db.ScalarAsync<string>(
            "SELECT inv.fn_ajuste_imprimir(@suc, @ajuste, @usuario, NULL)::text", new { suc, ajuste, usuario })).RootElement;
        var linea = doc.GetProperty("ajuste").GetProperty("lineas")[0];
        Assert.Equal(4, linea.GetProperty("cantidad").GetInt32());
        Assert.Equal(10m, linea.GetProperty("valor").GetDecimal());
        Assert.Equal(4, linea.GetProperty("existenciaResultante").GetInt32());
        Assert.Equal("Inventario inicial", doc.GetProperty("ajuste").GetProperty("motivoNombre").GetString());
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'INV-03' AND accion = 'IMPRIMIR' AND entidad_id = @ajuste",
            new { ajuste }));

        Assert.Equal("51513", (await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<string>(
            "SELECT inv.fn_ajuste_imprimir(@otra, @ajuste, @usuario, NULL)::text", new { otra, ajuste, usuario }))).SqlState);
    }
}
