using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>Ayudas de las pruebas del cierre de mes (Fase 9C). Todo dentro de la transacción de la prueba.</summary>
internal static class Cierre
{
    public const string Cerrar = "SELECT cfg.fn_mes_cerrar(@anio, @mes, @usuario, NULL)";
    public const string Reabrir = "SELECT cfg.fn_mes_reabrir(@anio, @mes, @motivo, @usuario, NULL)";

    public static async Task<int> CerrarAsync(DbPrueba db, int anio, int mes) =>
        await db.ScalarAsync<int>(Cerrar, new { anio, mes, usuario = await InventarioBaseTests.UsuarioAdminAsync(db) });

    public static async Task<string> ErrorCerrarAsync(DbPrueba db, int anio, int mes) =>
        (await Assert.ThrowsAsync<PostgresException>(() => CerrarAsync(db, anio, mes))).SqlState;

    public static async Task<int> ReabrirAsync(DbPrueba db, int anio, int mes, string? motivo = "Faltó una compra") =>
        await db.ScalarAsync<int>(Reabrir, new { anio, mes, motivo, usuario = await InventarioBaseTests.UsuarioAdminAsync(db) });

    public static async Task<string> ErrorReabrirAsync(DbPrueba db, int anio, int mes, string? motivo = "Motivo") =>
        (await Assert.ThrowsAsync<PostgresException>(() => ReabrirAsync(db, anio, mes, motivo))).SqlState;

    public static async Task<JsonElement> EstadoAsync(DbPrueba db) =>
        JsonDocument.Parse(await db.ScalarAsync<string>("SELECT cfg.fn_cierre_estado()::text")).RootElement;

    /// <summary>
    /// Un gasto en marzo de 2001: el mes más antiguo con operaciones (los datos reales son posteriores), así que es
    /// el primer mes que se puede cerrar.
    /// </summary>
    public static async Task<(int Sucursal, int Categoria, int Gasto)> GastoAntiguoAsync(DbPrueba db, decimal monto = 100m)
    {
        var suc = await db.CrearSucursalAsync();
        var cat = await EgresosBaseTests.CategoriaAsync(db);
        return (suc, cat, await EgresosBaseTests.GastoAsync(db, suc, cat, monto, new DateTime(2001, 3, 15)));
    }

    public static (int Anio, int Mes) Mes(JsonElement e) => (e.GetProperty("anio").GetInt32(), e.GetProperty("mes").GetInt32());
}

/// <summary>
/// Fase 9C: CFG-05 Cierre de mes. Reglas que hace cumplir la base (todo se revierte). En la colección sin paralelismo
/// de las pruebas de concurrencia: así nunca ven los meses del año 2000 que esas pruebas confirman un momento.
/// </summary>
[Collection(ColeccionInventarioConcurrencia.Nombre)]
public sealed class CierreMesBaseTests
{
    [Fact]
    public async Task Se_cierra_en_orden_desde_el_mes_mas_antiguo_con_operaciones_y_solo_meses_terminados()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await Cierre.GastoAntiguoAsync(db);

        var estado = await Cierre.EstadoAsync(db);
        Assert.Equal((2001, 3), Cierre.Mes(estado.GetProperty("siguiente")));
        Assert.True(estado.GetProperty("puedeCerrar").GetBoolean());
        Assert.Equal(JsonValueKind.Null, estado.GetProperty("ultimoCerrado").ValueKind);
        Assert.Equal(JsonValueKind.Object, estado.GetProperty("vistaPrevia").ValueKind);

        // En orden, sin saltar meses; mes válido
        Assert.Equal("51141", await Cierre.ErrorCerrarAsync(db, 2001, 4));
        Assert.Equal("51147", await Cierre.ErrorCerrarAsync(db, 2001, 13));

        var h1 = await Cierre.CerrarAsync(db, 2001, 3);
        Assert.Equal(("CERRADO", 1), await db.QueryFirstOrDefaultAsync<(string, int)>(
            "SELECT estado, version FROM cfg.cierre_mes WHERE anio = 2001 AND mes = 3"));
        Assert.Equal("51141", await Cierre.ErrorCerrarAsync(db, 2001, 3));

        estado = await Cierre.EstadoAsync(db);
        Assert.Equal("2001-03", estado.GetProperty("ultimoCerrado").GetString());
        Assert.Equal((2001, 4), Cierre.Mes(estado.GetProperty("siguiente")));
        Assert.Equal((2001, 3), Cierre.Mes(estado.GetProperty("reabrible")));
        await Cierre.CerrarAsync(db, 2001, 4);

        // Los meses anteriores al primer cierre quedan cerrados
        Assert.Equal("51123", (await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync("SELECT cfg.fn_periodo_verificar_abierto(DATE '2001-02-28')"))).SqlState);
        Assert.Equal("51123", (await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync("SELECT cfg.fn_periodo_verificar_abierto(DATE '1999-12-31')"))).SqlState);
        await db.ExecuteAsync("SELECT cfg.fn_periodo_verificar_abierto(DATE '2001-05-01')");
        // La ayuda "mes cerrado" de EGR-01 sigue la misma regla (V049)
        Assert.Equal(new[] { true, true, true, false }, (await db.QueryAsync<bool>(
            "SELECT egr.fn_mes_cerrado(f) FROM unnest(ARRAY[DATE '1999-12-31', DATE '2001-02-28', DATE '2001-04-30', DATE '2001-05-01']) f"))
            .ToArray());

        Assert.Equal(2L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'CFG-05' AND accion = 'EDITAR' AND (detalle ->> 'historialId')::int >= @h1",
            new { h1 }));
    }

    [Fact]
    public async Task El_mes_en_curso_no_se_cierra()
    {
        await using var db = await DbPrueba.AbrirAsync();
        // El inicio es el mes en curso (fila reabierta): es el siguiente, pero no ha terminado
        await db.ExecuteAsync(
            """
            INSERT INTO cfg.cierre_mes (anio, mes, estado, fecha_cierre)
            VALUES (extract(year FROM cfg.fn_ahora()), extract(month FROM cfg.fn_ahora()), 'REABIERTO', cfg.fn_ahora())
            """);
        var hoy = await db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()::date");
        var estado = await Cierre.EstadoAsync(db);
        Assert.False(estado.GetProperty("puedeCerrar").GetBoolean());
        Assert.Contains("todavía no termina", estado.GetProperty("motivoNoCierra").GetString());
        Assert.Equal(JsonValueKind.Null, estado.GetProperty("vistaPrevia").ValueKind);
        Assert.Equal("51142", await Cierre.ErrorCerrarAsync(db, hoy.Year, hoy.Month));
    }

    [Fact]
    public async Task La_foto_es_REP_03_del_mes_y_al_volver_a_cerrar_hay_version_y_foto_nuevas_sin_tocar_las_anteriores()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, cat, _) = await Cierre.GastoAntiguoAsync(db, 100m);

        var h1 = await Cierre.CerrarAsync(db, 2001, 3);
        const string Foto = "SELECT (cfg.fn_cierre_foto(@h) -> 'foto') - 'generado'";
        const string Vivo = "SELECT rep.fn_utilidad_mes_json(2001, 3) - 'generado'";
        var foto1 = await db.ScalarAsync<string>(Foto + "::text", new { h = h1 });
        Assert.True(await db.ScalarAsync<bool>($"SELECT ({Foto}) = ({Vivo})", new { h = h1 }));
        Assert.Contains("sucursales", foto1);

        // Reabrir: se vuelve a registrar en el mes y REP-03 en vivo cambia; la foto guardada no
        var r = await Cierre.ReabrirAsync(db, 2001, 3);
        Assert.Equal("REABIERTO", await db.ScalarAsync<string>("SELECT estado FROM cfg.cierre_mes WHERE anio = 2001 AND mes = 3"));
        await EgresosBaseTests.GastoAsync(db, suc, cat, 50m, new DateTime(2001, 3, 20));
        Assert.False(await db.ScalarAsync<bool>($"SELECT ({Foto}) = ({Vivo})", new { h = h1 }));
        Assert.Equal(foto1, await db.ScalarAsync<string>(Foto + "::text", new { h = h1 }));

        // Volver a cerrar: versión 2 y foto nueva con el gasto nuevo
        var h2 = await Cierre.CerrarAsync(db, 2001, 3);
        Assert.Equal(2, await db.ScalarAsync<int>("SELECT version FROM cfg.cierre_mes WHERE anio = 2001 AND mes = 3"));
        Assert.True(await db.ScalarAsync<bool>($"SELECT ({Foto}) = ({Vivo})", new { h = h2 }));
        Assert.Equal(foto1, await db.ScalarAsync<string>(Foto + "::text", new { h = h1 }));

        // Historial: lo más reciente primero
        var historial = (await db.QueryAsync<(int, string, int)>(
            "SELECT cierre_mes_historial_id, accion, version FROM cfg.fn_cierre_historial_listar(200) WHERE anio = 2001 AND mes = 3"))
            .ToArray();
        Assert.Equal(new[] { (h2, "CIERRE", 2), (r, "REAPERTURA", 1), (h1, "CIERRE", 1) }, historial);
        Assert.Equal("51146", (await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync("SELECT cfg.fn_cierre_foto(@r)", new { r }))).SqlState);
    }

    [Fact]
    public async Task Solo_se_reabre_el_ultimo_mes_cerrado_y_con_motivo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await Cierre.GastoAntiguoAsync(db);
        Assert.Equal("51144", await Cierre.ErrorReabrirAsync(db, 2001, 3));

        await Cierre.CerrarAsync(db, 2001, 3);
        await Cierre.CerrarAsync(db, 2001, 4);
        Assert.Equal("51144", await Cierre.ErrorReabrirAsync(db, 2001, 3));
        Assert.Equal("51143", await Cierre.ErrorReabrirAsync(db, 2001, 4, "  "));
        Assert.Equal("51143", await Cierre.ErrorReabrirAsync(db, 2001, 4, new string('x', 501)));

        await Cierre.ReabrirAsync(db, 2001, 4, "Faltó registrar una compra");
        Assert.Equal(("REABIERTO", "Faltó registrar una compra"), await db.QueryFirstOrDefaultAsync<(string, string)>(
            "SELECT estado, motivo_reapertura FROM cfg.cierre_mes WHERE anio = 2001 AND mes = 4"));
        var estado = await Cierre.EstadoAsync(db);
        Assert.Equal((2001, 4), Cierre.Mes(estado.GetProperty("siguiente")));
        Assert.Equal("2001-03", estado.GetProperty("ultimoCerrado").GetString());

        // Ya reabierto: el último cerrado es marzo
        Assert.Equal("51144", await Cierre.ErrorReabrirAsync(db, 2001, 4));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'CFG-05' AND accion = 'ANULAR' AND detalle ->> 'mes' = '2001-04'"));
    }

    [Fact]
    public async Task En_un_mes_cerrado_no_se_registra_edita_ni_anula_salvo_descripcion_y_comprobante_del_gasto()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, cat, gasto) = await Cierre.GastoAntiguoAsync(db);
        var usuario = await InventarioBaseTests.UsuarioAdminAsync(db);
        await Cierre.CerrarAsync(db, 2001, 3);

        async Task<string> FallaAsync(string sql, object p) =>
            (await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, p))).SqlState;

        // Registrar en el mes cerrado o en uno anterior al primer cierre
        Assert.Equal("51123", (await Assert.ThrowsAsync<PostgresException>(() =>
            EgresosBaseTests.GastoAsync(db, suc, cat, 10m, new DateTime(2001, 3, 31)))).SqlState);
        Assert.Equal("51123", (await Assert.ThrowsAsync<PostgresException>(() =>
            EgresosBaseTests.GastoAsync(db, suc, cat, 10m, new DateTime(2000, 6, 1)))).SqlState);

        const string Editar =
            """
            SELECT egr.fn_gasto_editar(@suc, @gasto, @cat, DATE '2001-03-15', @monto, NULL, NULL, @descripcion, @usuario, NULL)
            """;
        // La descripción sí cambia; la categoría no; anular tampoco
        await db.ExecuteAsync(Editar, new { suc, gasto, cat, monto = 100m, descripcion = "Pago de luz de marzo", usuario });
        Assert.Equal("Pago de luz de marzo", await db.ScalarAsync<string>(
            "SELECT descripcion FROM egr.egreso WHERE egreso_id = @gasto", new { gasto }));
        var otra = await EgresosBaseTests.CategoriaAsync(db);
        Assert.Equal("51123", await FallaAsync(Editar, new { suc, gasto, cat = otra, monto = 100m, descripcion = "Pago de luz", usuario }));
        Assert.Equal("51123", await FallaAsync("SELECT egr.fn_gasto_anular(@suc, @gasto, 'Duplicado', @usuario, NULL)",
            new { suc, gasto, usuario }));

        // Una compra con factura del mes cerrado
        var articulo = await Fac.ArticuloAsync(db);
        var proveedor = await db.ScalarAsync<int>("INSERT INTO cat.proveedor (nombre) VALUES (@n) RETURNING proveedor_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico("prov") });
        Assert.Equal("51123", await FallaAsync(
            """
            SELECT inv.fn_compra_registrar(@suc, @proveedor, 'F-1', DATE '2001-03-10',
                jsonb_build_array(jsonb_build_object('articulo_id', @articulo, 'cantidad', 1, 'total', 10)), @usuario, NULL)
            """, new { suc, proveedor, articulo, usuario }));
    }

    [Fact]
    public async Task La_vista_previa_advierte_cajas_abiertas_y_existencias_negativas_sin_bloquear()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, _, _) = await Cierre.GastoAntiguoAsync(db);
        var usuario = await Caja.UsuarioAsync(db);
        var caja = await db.ScalarAsync<int>(
            "INSERT INTO fac.caja_sesion (sucursal_id, usuario_id, fecha_apertura, monto_apertura) VALUES (@suc, @usuario, '2001-03-30 08:00', 0) RETURNING caja_sesion_id",
            new { suc, usuario });
        var salida = await db.ScalarAsync<int>(
            """
            INSERT INTO fac.caja_salida (caja_sesion_id, tipo, monto, concepto, usuario_creacion_id, fecha)
            VALUES (@caja, 'SALIDA', 5, 'Pago de agua', @usuario, '2001-03-30 09:00') RETURNING caja_salida_id
            """, new { caja, usuario });
        var articulo = await Fac.ArticuloAsync(db);
        await db.ExecuteAsync("INSERT INTO inv.existencia (articulo_id, sucursal_id, cantidad) VALUES (@articulo, @suc, -3)",
            new { articulo, suc });

        var avisos = (await Cierre.EstadoAsync(db)).GetProperty("avisos");
        var c = Assert.Single(avisos.GetProperty("cajasAbiertas").EnumerateArray(), x => x.GetProperty("cajaSesionId").GetInt32() == caja);
        Assert.Equal("2001-03-30T08:00:00", c.GetProperty("fechaApertura").GetString());
        var e = Assert.Single(avisos.GetProperty("existenciasNegativas").EnumerateArray(),
            x => x.GetProperty("articuloId").GetInt32() == articulo);
        Assert.Equal(-3, e.GetProperty("cantidad").GetInt32());

        // No bloquean: el mes se cierra y la bitácora cuenta los avisos
        var h = await Cierre.CerrarAsync(db, 2001, 3);
        Assert.True(await db.ScalarAsync<bool>(
            """
            SELECT (detalle ->> 'cajasAbiertas')::int >= 1 AND (detalle ->> 'existenciasNegativas')::int >= 1
            FROM seg.bitacora WHERE pantalla_codigo = 'CFG-05' AND (detalle ->> 'historialId')::int = @h
            """, new { h }));

        // La caja sigue abierta, pero su salida de marzo ya no se anula
        Assert.Equal("51123", await Caja.CodigoAsync(db, Caja.AnularSalida,
            new { sucursal = suc, id = salida, motivo = "Duplicada", usuario }));
    }

    [Fact]
    public async Task El_cierre_y_su_historial_no_se_modifican_ni_se_borran()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await Cierre.GastoAntiguoAsync(db);
        var h = await Cierre.CerrarAsync(db, 2001, 3);

        async Task<string> FallaAsync(string sql) =>
            (await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, new { h }))).SqlState;

        Assert.Equal("51145", await FallaAsync("UPDATE cfg.cierre_mes_historial SET version = 9 WHERE cierre_mes_historial_id = @h"));
        Assert.Equal("51145", await FallaAsync("DELETE FROM cfg.cierre_mes_historial WHERE cierre_mes_historial_id = @h"));
        Assert.Equal("51145", await FallaAsync("UPDATE cfg.cierre_mes SET mes = 5 WHERE anio = 2001 AND mes = 3"));
        Assert.Equal("51145", await FallaAsync("DELETE FROM cfg.cierre_mes WHERE anio = 2001 AND mes = 3"));

        // La limpieza de las pruebas de concurrencia solo borra meses del año 2000
        await db.ExecuteAsync("SELECT set_config('cfg.limpiando_pruebas_concurrencia', 'si', true)");
        Assert.Equal("51145", await FallaAsync("DELETE FROM cfg.cierre_mes_historial WHERE cierre_mes_historial_id = @h"));
        Assert.Equal("51145", await FallaAsync("DELETE FROM cfg.cierre_mes WHERE anio = 2001 AND mes = 3"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_proc WHERE prosrc LIKE '%cfg.limpiando_pruebas_concurrencia%' AND proname <> 'fn_cierre_mes_proteger'"));
    }
}
