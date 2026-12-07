using System.Text.Json;
using Consultorio.Api.Services;
using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>Reglas de CFG-01 a CFG-04 y del período abierto que hace cumplir la base (todo se revierte).</summary>
public sealed class ConfiguracionBaseTests
{
    private static Task<PostgresException> FallaAsync(DbPrueba db, string sql, object? p = null) =>
        Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, p));

    /// <summary>CAI aleatorio con el formato SAR, en minúsculas (la base lo guarda en mayúsculas).</summary>
    public static string CaiAleatorio()
    {
        var h = (Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")).ToLowerInvariant();
        return $"{h[..6]}-{h[6..12]}-{h[12..18]}-{h[18..24]}-{h[24..30]}-{h[30..32]}";
    }

    /// <summary>Establecimiento que no usa el consultorio real, para que los rangos de prueba no choquen.</summary>
    public static string EstablecimientoPrueba() => "9" + Random.Shared.Next(10, 99);

    private const string CrearCai =
        """
        SELECT cfg.fn_cai_crear(@suc, @cai, @est, '001', '01', @inicial, @final,
                                (cfg.fn_ahora()::date + @dias), NULL, NULL)
        """;

    /// <summary>CAI en la sucursal de prueba con ese establecimiento (el CAI lleva el de su sucursal).</summary>
    private static async Task<int> CrearCaiAsync(DbPrueba db, string est, int inicial, int final, int dias = 60, string? cai = null) =>
        await db.ScalarAsync<int>(CrearCai,
            new { suc = await db.SucursalConEstablecimientoAsync(est), cai = cai ?? CaiAleatorio(), est, inicial, final, dias });

    // ---------- Formatos ----------

    [Fact]
    public async Task Formatos_de_numero_SAR_y_de_recibo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        Assert.Equal("000-001-01-00000001", await db.ScalarAsync<string>("SELECT cfg.fn_numero_sar('000', '001', '01', 1)"));
        Assert.Equal("001-002-01-12345678", await db.ScalarAsync<string>("SELECT cfg.fn_numero_sar('001', '002', '01', 12345678)"));
        Assert.Equal("RI-000001", await db.ScalarAsync<string>("SELECT cfg.fn_numero_recibo('RI-', 1)"));
        Assert.Equal("RI-999999", await db.ScalarAsync<string>("SELECT cfg.fn_numero_recibo('RI-', 999999)"));
    }

    // ---------- CAI ----------

    [Fact]
    public async Task Un_CAI_nuevo_queda_activo_en_mayusculas_e_inactiva_al_anterior_que_se_conserva()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var est = EstablecimientoPrueba();
        var primero = await CrearCaiAsync(db, est, 1, 100);
        var cai = CaiAleatorio();

        var segundo = await CrearCaiAsync(db, est, 101, 200, cai: cai);

        var filas = await db.QueryAsync<(int Id, bool Activo, string Cai, int Siguiente)>(
            "SELECT cai_id, activo, cai, numero_siguiente FROM cfg.cai WHERE cai_id IN (@primero, @segundo) ORDER BY cai_id",
            new { primero, segundo });
        Assert.Equal([(primero, false), (segundo, true)], filas.Select(f => (f.Id, f.Activo)));
        Assert.Equal(cai.ToUpperInvariant(), filas[1].Cai);
        Assert.Equal(101, filas[1].Siguiente); // arranca en el inicial
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM cfg.cai WHERE activo AND sucursal_id = @suc",
            new { suc = await db.SucursalConEstablecimientoAsync(est) }));
        Assert.Equal(1, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'CFG-02' AND accion = 'CREAR' AND entidad_id = @segundo",
            new { segundo }));
    }

    [Fact]
    public async Task Los_rangos_no_se_cruzan_en_el_mismo_establecimiento_punto_y_tipo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var est = EstablecimientoPrueba();
        await CrearCaiAsync(db, est, 1, 100);

        var cruce = await Assert.ThrowsAsync<PostgresException>(() => CrearCaiAsync(db, est, 100, 150));
        Assert.Equal("51115", cruce.SqlState);
        Assert.Contains($"{est}-001-01-00000001 a {est}-001-01-00000100", cruce.MessageText);

        // Otro punto de emisión: el mismo rango sí se permite
        await db.ExecuteAsync(
            "SELECT cfg.fn_cai_crear(@suc, @cai, @est, '002', '01', 1, 100, cfg.fn_ahora()::date + 30, NULL, NULL)",
            new { suc = await db.SucursalConEstablecimientoAsync(est), cai = CaiAleatorio(), est });
    }

    [Theory]
    [InlineData("ABCDEF-123456-ABCDEF-123456-ABCDEF", "51105")]   // le falta el último grupo
    [InlineData("GGGGGG-123456-ABCDEF-123456-ABCDEF-12", "51105")] // no hexadecimal
    [InlineData("ABCDEF123456ABCDEF123456ABCDEF12", "51105")]      // sin guiones
    public async Task El_CAI_debe_tener_el_formato_SAR(string cai, string codigo)
    {
        await using var db = await DbPrueba.AbrirAsync();
        var ex = await Assert.ThrowsAsync<PostgresException>(() => CrearCaiAsync(db, EstablecimientoPrueba(), 1, 10, cai: cai));
        Assert.Equal(codigo, ex.SqlState);
    }

    [Fact]
    public async Task Rango_invertido_fecha_limite_pasada_o_establecimiento_mal_formado_se_rechazan()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var est = EstablecimientoPrueba();

        Assert.Equal("51107", (await Assert.ThrowsAsync<PostgresException>(() => CrearCaiAsync(db, est, 10, 5))).SqlState);
        Assert.Equal("51109", (await Assert.ThrowsAsync<PostgresException>(() => CrearCaiAsync(db, est, 1, 5, dias: -1))).SqlState);
        Assert.Equal("51106", (await FallaAsync(db,
            "SELECT cfg.fn_cai_crear(@suc, @cai, '1', '001', '01', 1, 5, cfg.fn_ahora()::date, NULL, NULL)",
            new { suc = await db.SucursalConEstablecimientoAsync(est), cai = CaiAleatorio() })).SqlState);
        // Fecha límite hoy sí se permite
        await CrearCaiAsync(db, est, 1, 5, dias: 0);
    }

    [Fact]
    public async Task Solo_se_corrige_el_CAI_activo_y_sin_facturas()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var est = EstablecimientoPrueba();
        var anterior = await CrearCaiAsync(db, est, 1, 100);
        var activo = await CrearCaiAsync(db, est, 101, 200);
        const string corregir =
            """
            SELECT cfg.fn_cai_corregir(@suc, @id, @cai, @est, '001', '01', @inicial, 300, @siguiente,
                                       cfg.fn_ahora()::date + 10, NULL, NULL)
            """;
        var suc = await db.SucursalConEstablecimientoAsync(est);

        // El inactivo no se corrige
        Assert.Equal("51118", (await FallaAsync(db, corregir,
            new { suc, id = anterior, cai = CaiAleatorio(), est, inicial = 1, siguiente = 1 })).SqlState);

        // El activo sí: rango y número siguiente dentro del rango
        await db.ExecuteAsync(corregir, new { suc, id = activo, cai = CaiAleatorio(), est, inicial = 101, siguiente = 150 });
        Assert.Equal((300, 150), await db.QueryFirstOrDefaultAsync<(int, int)>(
            "SELECT rango_final, numero_siguiente FROM cfg.cai WHERE cai_id = @activo", new { activo }));

        // Número siguiente fuera del rango
        Assert.Equal("51108", (await FallaAsync(db, corregir,
            new { suc, id = activo, cai = CaiAleatorio(), est, inicial = 101, siguiente = 99 })).SqlState);

        // Con facturas emitidas ya no (la emisión de la Fase 6 sube este contador)
        await db.ExecuteAsync("UPDATE cfg.cai SET facturas_emitidas = 1 WHERE cai_id = @activo", new { activo });
        Assert.Equal("51119", (await FallaAsync(db, corregir,
            new { suc, id = activo, cai = CaiAleatorio(), est, inicial = 101, siguiente = 150 })).SqlState);
    }

    [Fact]
    public async Task Al_corregir_el_rango_tampoco_se_cruza_con_otro_CAI()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var est = EstablecimientoPrueba();
        await CrearCaiAsync(db, est, 1, 100);
        var activo = await CrearCaiAsync(db, est, 101, 200);

        var ex = await FallaAsync(db,
            "SELECT cfg.fn_cai_corregir(@suc, @activo, @cai, @est, '001', '01', 50, 200, 101, cfg.fn_ahora()::date + 10, NULL, NULL)",
            new { suc = await db.SucursalConEstablecimientoAsync(est), activo, cai = CaiAleatorio(), est });

        Assert.Equal("51115", ex.SqlState);
    }

    // ---------- Tipos de documento ----------

    private static Task<int> ReciboAsync(DbPrueba db) =>
        db.ScalarAsync<int>("SELECT tipo_documento_id FROM cfg.tipo_documento WHERE codigo = 'RECIBO'");

    [Fact]
    public async Task El_correlativo_del_recibo_solo_sube_y_cada_cambio_queda_registrado()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var recibo = await ReciboAsync(db);
        var actual = await db.ScalarAsync<int>("SELECT numero_siguiente FROM cfg.tipo_documento WHERE tipo_documento_id = @recibo", new { recibo });
        const string editar = "SELECT cfg.fn_tipo_documento_editar(@recibo, 'Recibo interno', @prefijo, @numero, NULL, '10.0.0.1')";

        await db.ExecuteAsync(editar, new { recibo, prefijo = (string?)null, numero = actual + 10 });
        var baja = await FallaAsync(db, editar, new { recibo, prefijo = (string?)null, numero = actual + 5 });
        Assert.Equal("51114", baja.SqlState);

        await db.ExecuteAsync(editar, new { recibo, prefijo = "rx-", numero = (int?)null });

        var cambios = await db.QueryAsync<(string Campo, string Antes, string Despues)>(
            "SELECT campo, valor_anterior, valor_nuevo FROM cfg.tipo_documento_cambio WHERE tipo_documento_id = @recibo ORDER BY tipo_documento_cambio_id",
            new { recibo });
        Assert.Equal([("NUMERO_SIGUIENTE", actual.ToString(), (actual + 10).ToString()), ("PREFIJO", "RI-", "RX-")], cambios);
        Assert.Equal(2, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'CFG-03' AND entidad_id = @recibo AND direccion_ip = '10.0.0.1'",
            new { recibo }));
        Assert.Equal($"RX-{actual + 10:000000}", await db.ScalarAsync<string>(
            "SELECT proximo_numero FROM cfg.fn_tipo_documento_listar(@suc) WHERE codigo = 'RECIBO'",
            new { suc = await db.SucursalPrincipalAsync() }));
    }

    [Fact]
    public async Task La_factura_numera_con_su_CAI_y_ningun_tipo_queda_sin_nombre()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var factura = await db.ScalarAsync<int>("SELECT tipo_documento_id FROM cfg.tipo_documento WHERE codigo = 'FACTURA'");

        Assert.Equal("51112", (await FallaAsync(db,
            "SELECT cfg.fn_tipo_documento_editar(@factura, 'Factura', 'FA-', NULL, NULL, NULL)", new { factura })).SqlState);
        Assert.Equal("51111", (await FallaAsync(db,
            "SELECT cfg.fn_tipo_documento_editar(@factura, '  ', NULL, NULL, NULL, NULL)", new { factura })).SqlState);
        Assert.Equal("51113", (await FallaAsync(db,
            "SELECT cfg.fn_tipo_documento_editar(@recibo, 'Recibo', 'R I', NULL, NULL, NULL)", new { recibo = await ReciboAsync(db) })).SqlState);
    }

    [Fact]
    public async Task La_factura_muestra_el_proximo_numero_del_CAI_activo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var est = EstablecimientoPrueba();
        await CrearCaiAsync(db, est, 501, 600);
        var suc = await db.SucursalConEstablecimientoAsync(est);

        Assert.Equal($"{est}-001-01-00000501", await db.ScalarAsync<string>(
            "SELECT proximo_numero FROM cfg.fn_tipo_documento_listar(@suc) WHERE codigo = 'FACTURA'", new { suc }));
        // Otra sucursal sin CAI no tiene número de factura; el recibo es una sola serie para todas
        var otra = await db.CrearSucursalAsync();
        Assert.Null(await db.QueryFirstOrDefaultAsync<string>(
            "SELECT proximo_numero FROM cfg.fn_tipo_documento_listar(@otra) WHERE codigo = 'FACTURA'", new { otra }));
        Assert.Equal(
            await db.ScalarAsync<string>("SELECT proximo_numero FROM cfg.fn_tipo_documento_listar(@suc) WHERE codigo = 'RECIBO'", new { suc }),
            await db.ScalarAsync<string>("SELECT proximo_numero FROM cfg.fn_tipo_documento_listar(@otra) WHERE codigo = 'RECIBO'", new { otra }));
    }

    // ---------- CAI por sucursal (Fase 4C) ----------

    [Fact]
    public async Task Cada_sucursal_tiene_su_CAI_activo_con_su_establecimiento()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var estA = EstablecimientoPrueba();
        string estB;
        do estB = EstablecimientoPrueba(); while (estB == estA);
        var a = await CrearCaiAsync(db, estA, 1, 100);
        var b = await CrearCaiAsync(db, estB, 1, 100);

        // Registrar un CAI en B no inactiva el de A
        Assert.Equal([(a, true), (b, true)], await db.QueryAsync<(int, bool)>(
            "SELECT cai_id, activo FROM cfg.cai WHERE cai_id IN (@a, @b) ORDER BY cai_id", new { a, b }));

        // El establecimiento del CAI es el de su sucursal
        var ex = await FallaAsync(db,
            "SELECT cfg.fn_cai_crear(@suc, @cai, @est, '001', '01', 101, 105, cfg.fn_ahora()::date, NULL, NULL)",
            new { suc = await db.SucursalConEstablecimientoAsync(estA), cai = CaiAleatorio(), est = estB });
        Assert.Equal("51124", ex.SqlState);

        // Desde otra sucursal, el CAI de A no existe: no se corrige
        ex = await FallaAsync(db,
            "SELECT cfg.fn_cai_corregir(@suc, @a, @cai, @est, '001', '01', 1, 100, 1, cfg.fn_ahora()::date + 10, NULL, NULL)",
            new { suc = await db.SucursalConEstablecimientoAsync(estB), a, cai = CaiAleatorio(), est = estA });
        Assert.Equal("51117", ex.SqlState);

        // Cada sucursal lista solo sus CAI
        Assert.Equal([a], await db.QueryAsync<int>("SELECT cai_id FROM cfg.fn_cai_listar(@suc, 100)",
            new { suc = await db.SucursalConEstablecimientoAsync(estA) }));
    }

    [Fact]
    public async Task No_se_registra_un_CAI_en_una_sucursal_inactiva()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var est = EstablecimientoPrueba();
        var suc = await db.SucursalConEstablecimientoAsync(est);
        await db.ExecuteAsync("UPDATE cfg.sucursal SET activo = false WHERE sucursal_id = @suc", new { suc });

        Assert.Equal("51139", (await Assert.ThrowsAsync<PostgresException>(() => CrearCaiAsync(db, est, 1, 10))).SqlState);
    }

    // ---------- Parámetros ----------

    private static Task GuardarParametrosAsync(DbPrueba db, params (string Codigo, string Valor)[] p) =>
        db.ExecuteAsync("SELECT cfg.fn_parametros_guardar(@json::jsonb, NULL, NULL)",
            new { json = JsonSerializer.Serialize(p.Select(x => new { codigo = x.Codigo, valor = x.Valor })) });

    [Theory]
    [InlineData("FACTURAR_SIN_STOCK", "PERMITIR", "51121")]
    [InlineData("CAI_ALERTA_DIAS", "0", "51121")]
    [InlineData("CAI_ALERTA_DIAS", "abc", "51121")]
    [InlineData("AGENDA_HORA_INICIO", "25:00", "51121")]
    [InlineData("AGENDA_HORA_INICIO", "17:00", "51122")] // no antes del fin
    [InlineData("NO_EXISTE", "SI", "51120")]
    public async Task Los_parametros_rechazan_valores_invalidos(string codigo, string valor, string sqlState)
    {
        await using var db = await DbPrueba.AbrirAsync();
        var ex = await Assert.ThrowsAsync<PostgresException>(() => GuardarParametrosAsync(db, (codigo, valor)));
        Assert.Equal(sqlState, ex.SqlState);
    }

    [Fact]
    public async Task Guardar_parametros_normaliza_y_registra_solo_lo_que_cambio()
    {
        await using var db = await DbPrueba.AbrirAsync();

        await GuardarParametrosAsync(db, ("FACTURAR_SIN_STOCK", "bloquear"), ("CAI_ALERTA_DIAS", "045"),
            ("CAJA_OBLIGATORIA", await db.ScalarAsync<string>("SELECT valor FROM cfg.parametro WHERE codigo = 'CAJA_OBLIGATORIA'")));

        Assert.Equal("BLOQUEAR", await db.ScalarAsync<string>("SELECT cfg.fn_parametro_valor('FACTURAR_SIN_STOCK')"));
        Assert.Equal("45", await db.ScalarAsync<string>("SELECT cfg.fn_parametro_valor('CAI_ALERTA_DIAS')"));
        var detalle = JsonDocument.Parse(await db.ScalarAsync<string>(
            "SELECT detalle::text FROM seg.bitacora WHERE pantalla_codigo = 'CFG-04' ORDER BY bitacora_id DESC LIMIT 1")).RootElement;
        Assert.Equal(["CAI_ALERTA_DIAS", "FACTURAR_SIN_STOCK"],
            detalle.GetProperty("despues").EnumerateObject().Select(p => p.Name).Order());
    }

    // ---------- CFG-01 ----------

    [Fact]
    public async Task Colores_en_RRGGBB_mayusculas_restaurar_y_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();

        Assert.Equal("51104", (await FallaAsync(db,
            "SELECT cfg.fn_consultorio_colores_guardar('#12345', '#2A9D8F', NULL, NULL)")).SqlState);
        Assert.Equal("51104", (await FallaAsync(db,
            "SELECT cfg.fn_consultorio_colores_guardar('#1F5F8B', 'teal', NULL, NULL)")).SqlState);

        await db.ExecuteAsync("SELECT cfg.fn_consultorio_colores_guardar('#aa00ff', '#00ccaa', NULL, '10.0.0.2')");
        Assert.Equal(("#AA00FF", "#00CCAA"), await db.QueryFirstOrDefaultAsync<(string, string)>(
            "SELECT color_primario, color_secundario FROM cfg.consultorio"));

        await db.ExecuteAsync("SELECT cfg.fn_consultorio_colores_restaurar(NULL, NULL)");
        Assert.Equal((ConsultorioService.ColorPrimarioPredeterminado, ConsultorioService.ColorSecundarioPredeterminado),
            await db.QueryFirstOrDefaultAsync<(string, string)>("SELECT color_primario, color_secundario FROM cfg.consultorio"));

        var detalle = JsonDocument.Parse(await db.ScalarAsync<string>(
            "SELECT detalle::text FROM seg.bitacora WHERE pantalla_codigo = 'CFG-01' AND direccion_ip = '10.0.0.2'")).RootElement;
        Assert.Equal("#AA00FF", detalle.GetProperty("despues").GetProperty("colorPrimario").GetString());
    }

    [Fact]
    public async Task Los_predeterminados_de_la_API_son_los_de_la_base()
    {
        await using var db = await DbPrueba.AbrirAsync();
        Assert.Equal((ConsultorioService.ColorPrimarioPredeterminado, ConsultorioService.ColorSecundarioPredeterminado),
            await db.QueryFirstOrDefaultAsync<(string, string)>("SELECT * FROM cfg.fn_colores_predeterminados()"));
    }

    [Fact]
    public async Task Datos_del_consultorio_RTN_de_14_digitos_y_nombre_obligatorio()
    {
        await using var db = await DbPrueba.AbrirAsync();
        const string editar = "SELECT cfg.fn_consultorio_editar(@nombre, 'Col. Centro', '2222-0000', NULL, @rtn, NULL, NULL, NULL, NULL)";

        Assert.Equal("51102", (await FallaAsync(db, editar, new { nombre = "Clínica", rtn = "0801-1990-12345" })).SqlState);
        Assert.Equal("51101", (await FallaAsync(db, editar, new { nombre = " ", rtn = (string?)null })).SqlState);

        await db.ExecuteAsync(editar, new { nombre = "  Clínica San José  ", rtn = "08011990123456" });
        Assert.Equal(("Clínica San José", "08011990123456"), await db.QueryFirstOrDefaultAsync<(string, string)>(
            "SELECT nombre, rtn FROM cfg.consultorio"));
    }

    [Fact]
    public async Task La_bitacora_de_logos_no_guarda_los_bytes()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var png = Unitarias.ImagenesTests.Png;

        await db.ExecuteAsync("SELECT cfg.fn_consultorio_logo_guardar('FACTURA', @png, 'image/png', NULL, '10.0.0.3')", new { png });

        var detalle = await db.ScalarAsync<string>(
            "SELECT detalle::text FROM seg.bitacora WHERE pantalla_codigo = 'CFG-01' AND direccion_ip = '10.0.0.3'");
        Assert.Contains("\"bytes\": 12", detalle);
        Assert.DoesNotContain(Convert.ToBase64String(png), detalle);
        Assert.Equal("51103", (await FallaAsync(db,
            "SELECT cfg.fn_consultorio_logo_guardar('FACTURA', @png, 'image/gif', NULL, NULL)", new { png })).SqlState);
    }

    // ---------- Período abierto ----------

    [Fact]
    public async Task Periodo_abierto_pasa_y_cerrado_rechaza_con_51123()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await db.ExecuteAsync("SELECT cfg.fn_periodo_verificar_abierto(DATE '2030-03-15')");

        await db.ExecuteAsync(
            "INSERT INTO cfg.cierre_mes (anio, mes, estado, fecha_cierre) VALUES (2030, 3, 'CERRADO', cfg.fn_ahora())");
        var ex = await FallaAsync(db, "SELECT cfg.fn_periodo_verificar_abierto(DATE '2030-03-31')");
        Assert.Equal("51123", ex.SqlState);
        Assert.Contains("03/2030", ex.MessageText);

        // Otro mes sigue abierto; reabierto también pasa
        await db.ExecuteAsync("SELECT cfg.fn_periodo_verificar_abierto(DATE '2030-04-01')");
        await db.ExecuteAsync("UPDATE cfg.cierre_mes SET estado = 'REABIERTO' WHERE anio = 2030 AND mes = 3");
        await db.ExecuteAsync("SELECT cfg.fn_periodo_verificar_abierto(DATE '2030-03-31')");
    }

    [Fact]
    public async Task La_verificacion_toma_un_bloqueo_compartido_del_mes()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await db.ExecuteAsync("SELECT cfg.fn_periodo_verificar_abierto(DATE '2030-05-10')");

        var bloqueos = await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_locks
            WHERE locktype = 'advisory' AND mode = 'ShareLock' AND pid = pg_backend_pid()
              AND classid = hashtext('cfg.cierre_mes')::oid AND objid = 203005
            """);
        Assert.Equal(1, bloqueos);
    }
}
