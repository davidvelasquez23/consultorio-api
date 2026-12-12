using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// FAC-03 y FAC-04 en la base (Fase 6B): anulación (inventario, egreso, mes de emisión, mes cerrado, sucursal,
/// motivo, ya anulado, bitácora), consulta con filtros y tope, detalle, reimpresión en matricial o carta con
/// bitácora, formato de la emisión (FORMATO_FACTURA) y facturas con sus pagos en el historial (CLI-05). Todo se revierte.
///
/// Concurrencia: dos anulaciones simultáneas del mismo documento no se prueban con dos conexiones, porque el
/// documento tendría que quedar confirmado y fac.documento no se borra (51629). Lo cubren el diseño (documento
/// FOR UPDATE y el estado leído de nuevo después del bloqueo) y la prueba de "ya anulado" (decisión del usuario).
/// </summary>
public sealed class FacturacionAnulacionBaseTests
{
    private const string Anular = "SELECT fac.fn_documento_anular(@suc, @id, @motivo, @usuario, NULL)::text";

    private static Task<int> AdminAsync(DbPrueba db) => InventarioBaseTests.UsuarioAdminAsync(db);

    private static async Task<JsonElement> AnularAsync(DbPrueba db, int suc, int id, string motivo = "Error en el cliente") =>
        JsonDocument.Parse(await db.ScalarAsync<string>(Anular, new { suc, id, motivo, usuario = await AdminAsync(db) }))
            .RootElement.Clone();

    private static async Task<string> ErrorAnularAsync(DbPrueba db, int suc, int id, string? motivo = "Motivo") =>
        (await Assert.ThrowsAsync<PostgresException>(async () =>
            await db.ScalarAsync<string>(Anular, new { suc, id, motivo, usuario = await AdminAsync(db) }))).SqlState;

    private static async Task<JsonElement> JsonAsync(DbPrueba db, string sql, object parametros) =>
        JsonDocument.Parse(await db.ScalarAsync<string>(sql, parametros)).RootElement.Clone();

    /// <summary>
    /// Documento con la fecha que se indique (por ejemplo, del mes pasado), insertado directo con una línea de
    /// servicio exento de L 10 pagada en efectivo. La emisión real siempre usa la hora de hoy.
    /// </summary>
    private static async Task<int> DocumentoConFechaAsync(DbPrueba db, int suc, string tipo, string fechaSql)
    {
        var s = await Fac.ServicioAsync(db, 10m);
        int? cai = tipo == "FACTURA" ? await Fac.CaiAsync(db, suc) : null;
        var id = await db.ScalarAsync<int>(
            $"""
            INSERT INTO fac.documento (sucursal_id, tipo, tipo_documento_id, cai_id, numero, numero_documento, fecha,
                                       cliente_nombre, calcula_isv, porcentaje_isv_15, porcentaje_isv_18, subtotal, descuento,
                                       exento, gravado_15, gravado_18, isv_15, isv_18, total, usuario_creacion_id)
            SELECT @suc, @tipo, t.tipo_documento_id, @cai, @numero, @numeroDocumento, {fechaSql}, 'Consumidor final', true,
                   15, 18, 10, 0, 10, 0, 0, 0, 0, 10, (SELECT usuario_id FROM seg.usuario WHERE nombre_usuario = 'admin')
            FROM cfg.tipo_documento t WHERE t.codigo = @tipo
            RETURNING documento_id
            """,
            new
            {
                suc, tipo, cai,
                numero = tipo == "FACTURA" ? 99 : 900000 + Random.Shared.Next(0, 99999),
                numeroDocumento = DbPrueba.NombreUnico("PR")
            });
        await db.ExecuteAsync(
            """
            INSERT INTO fac.documento_linea (documento_id, orden, servicio_id, descripcion, cantidad, precio, subtotal, descuento,
                                             importe, impuesto_id, impuesto_codigo, impuesto_porcentaje, no_cobrado,
                                             controla_inventario)
            SELECT @id, 1, @s, 'Servicio', 1, 10, 10, 0, 10, i.impuesto_id, 'EXENTO', 0, false, false
            FROM cat.impuesto i WHERE i.codigo = 'EXENTO';
            INSERT INTO fac.documento_pago (documento_id, orden, forma_pago_id, monto)
            SELECT @id, 1, forma_pago_id, 10 FROM cat.forma_pago WHERE es_efectivo;
            """, new { id, s });
        return id;
    }

    private const string MesPasado = "date_trunc('month', cfg.fn_ahora()) - interval '1 day'";

    private static Task CerrarMesAsync(DbPrueba db, string fechaSql) =>
        db.ExecuteAsync(
            $"""
            INSERT INTO cfg.cierre_mes (anio, mes, estado, fecha_cierre)
            VALUES (extract(year FROM {fechaSql}), extract(month FROM {fechaSql}), 'CERRADO', cfg.fn_ahora())
            ON CONFLICT (anio, mes) DO UPDATE SET estado = 'CERRADO'
            """);

    // ---------- FAC-04 · Anulación ----------

    [Fact]
    public async Task Anular_una_factura_devuelve_los_articulos_anula_el_egreso_y_no_toca_el_CAI_ni_el_costo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var cai = await Fac.CaiAsync(db, suc);
        var s = await Fac.ServicioAsync(db, 100m);
        var a = await Fac.ArticuloAsync(db, precio: 10m, impuesto: "EXENTO", costo: 4m);
        var sinControl = await Fac.ArticuloAsync(db, precio: 10m, impuesto: "EXENTO", costo: 1m, controla: false);
        await Fac.AjusteAsync(db, suc, a, 10);
        var admin = await AdminAsync(db);

        // Cobradas: servicio 100 + 2 × 10 + 1 × 10 (sin control); no cobrada: 1 del artículo con control
        var id = await Fac.EmitirAsync(db, suc, "FACTURA",
            Fac.Json(Fac.S(s), Fac.A(a, 2), Fac.A(a, 1, noCobrado: true), Fac.A(sinControl)), 130m);
        Assert.Equal(7, await Fac.ExistenciaAsync(db, suc, a));
        var caiAntes = await db.QueryFirstOrDefaultAsync<(int, int)>(
            "SELECT numero_siguiente, facturas_emitidas FROM cfg.cai WHERE cai_id = @cai", new { cai });

        // El costo promedio cambia después de emitir (otra compra): la devolución usa el costo de la línea
        await db.ExecuteAsync("UPDATE cat.articulo SET costo_promedio = 9 WHERE articulo_id = @a", new { a });

        var r = await AnularAsync(db, suc, id, "  Cliente equivocado  ");
        Assert.Equal(130m, r.GetProperty("efectivo").GetDecimal());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("cajaSesionId").ValueKind);

        Assert.Equal(10, await Fac.ExistenciaAsync(db, suc, a));
        var movs = await db.QueryAsync<(int Articulo, int Cantidad, decimal Costo)>(
            """
            SELECT articulo_id, cantidad, costo_unitario FROM inv.movimiento
            WHERE origen_tabla = 'fac.documento' AND origen_id = @id AND tipo = 'DEV_ANULACION' ORDER BY movimiento_id
            """, new { id });
        Assert.Equal(new[] { (a, 2, 4m), (a, 1, 4m) }, movs);

        var d = await db.QueryFirstOrDefaultAsync<(string Estado, string Motivo, int Usuario, bool ConFecha)>(
            "SELECT estado, motivo_anulacion, usuario_anulacion_id, fecha_anulacion IS NOT NULL FROM fac.documento WHERE documento_id = @id",
            new { id });
        Assert.Equal(("ANULADO", "Cliente equivocado", admin, true), d);
        Assert.Equal(("ANULADO", "Cliente equivocado"), await db.QueryFirstOrDefaultAsync<(string, string)>(
            "SELECT estado, motivo_anulacion FROM egr.egreso WHERE origen = 'DOCUMENTO' AND origen_id = @id", new { id }));

        Assert.Equal(caiAntes, await db.QueryFirstOrDefaultAsync<(int, int)>(
            "SELECT numero_siguiente, facturas_emitidas FROM cfg.cai WHERE cai_id = @cai", new { cai }));
        Assert.Equal(9m, await db.ScalarAsync<decimal>("SELECT costo_promedio FROM cat.articulo WHERE articulo_id = @a", new { a }));

        var bit = await JsonAsync(db,
            """
            SELECT detalle::text FROM seg.bitacora
            WHERE pantalla_codigo = 'FAC-04' AND accion = 'ANULAR' AND entidad = 'fac.documento' AND entidad_id = @id
            """, new { id });
        Assert.Equal("VIGENTE", bit.GetProperty("antes").GetProperty("estado").GetString());
        Assert.Equal("ANULADO", bit.GetProperty("despues").GetProperty("estado").GetString());
        Assert.Equal("Cliente equivocado", bit.GetProperty("despues").GetProperty("motivoAnulacion").GetString());
    }

    [Fact]
    public async Task Motivo_sucursal_documento_inexistente_y_ya_anulado()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var s = await Fac.ServicioAsync(db, 10m);
        var id = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(s)), 10m);

        Assert.Equal("51631", await ErrorAnularAsync(db, suc, int.MaxValue));
        Assert.Equal("51632", await ErrorAnularAsync(db, otra, id));
        Assert.Equal("51633", await ErrorAnularAsync(db, suc, id, "   "));
        Assert.Equal("51633", await ErrorAnularAsync(db, suc, id, null));
        Assert.Equal("51633", await ErrorAnularAsync(db, suc, id, new string('x', 501)));

        await db.ExecuteAsync("UPDATE cfg.sucursal SET activo = false WHERE sucursal_id = @suc", new { suc });
        Assert.Equal("51139", await ErrorAnularAsync(db, suc, id));
        await db.ExecuteAsync("UPDATE cfg.sucursal SET activo = true WHERE sucursal_id = @suc", new { suc });

        await AnularAsync(db, suc, id);
        Assert.Equal("51634", await ErrorAnularAsync(db, suc, id));

        // El anulado no vuelve a VIGENTE ni cambia
        foreach (var sql in new[]
                 {
                     "UPDATE fac.documento SET estado = 'VIGENTE', motivo_anulacion = NULL, fecha_anulacion = NULL, usuario_anulacion_id = NULL WHERE documento_id = @id",
                     "UPDATE fac.documento SET motivo_anulacion = 'Otro' WHERE documento_id = @id"
                 })
            Assert.Equal("51629", (await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, new { id }))).SqlState);
    }

    [Fact]
    public async Task Factura_SAR_solo_en_su_mes_recibo_sin_limite_y_nada_en_un_mes_cerrado()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var facturaVieja = await DocumentoConFechaAsync(db, suc, "FACTURA", MesPasado);
        var reciboViejo = await DocumentoConFechaAsync(db, suc, "RECIBO", MesPasado);
        var otroReciboViejo = await DocumentoConFechaAsync(db, suc, "RECIBO", MesPasado);
        var reciboHoy = await DocumentoConFechaAsync(db, suc, "RECIBO", "cfg.fn_ahora()");

        Assert.Equal("51635", await ErrorAnularAsync(db, suc, facturaVieja));
        Assert.StartsWith("La factura es de ", await db.ScalarAsync<string>(
            "SELECT fac.fn_documento_impedimento_anular(@facturaVieja)", new { facturaVieja }));

        Assert.Null(await db.ScalarAsync<string?>("SELECT fac.fn_documento_impedimento_anular(@reciboViejo)", new { reciboViejo }));
        await AnularAsync(db, suc, reciboViejo);
        Assert.Equal("ANULADO", await db.ScalarAsync<string>("SELECT estado FROM fac.documento WHERE documento_id = @reciboViejo",
            new { reciboViejo }));

        // Mes del documento cerrado: el recibo ya no se anula
        await CerrarMesAsync(db, MesPasado);
        Assert.Equal("51123", await ErrorAnularAsync(db, suc, otroReciboViejo));
        Assert.Contains("cerrado", await db.ScalarAsync<string>(
            "SELECT fac.fn_documento_impedimento_anular(@otroReciboViejo)", new { otroReciboViejo }));

        // Mes en curso cerrado: tampoco el de hoy
        await CerrarMesAsync(db, "cfg.fn_ahora()");
        Assert.Equal("51123", await ErrorAnularAsync(db, suc, reciboHoy));
    }

    [Fact]
    public async Task Se_devuelve_un_articulo_desactivado_y_sin_egreso_cuando_el_costo_era_0()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var muestra = await Fac.ArticuloAsync(db, precio: 5m, impuesto: "EXENTO", costo: 0m);
        var s = await Fac.ServicioAsync(db, 20m);
        await Fac.AjusteAsync(db, suc, muestra, 3);
        var id = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(s), Fac.A(muestra, 1, noCobrado: true)), 20m);
        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM egr.egreso WHERE origen = 'DOCUMENTO' AND origen_id = @id", new { id }));

        await db.ExecuteAsync("UPDATE cat.articulo SET activo = false WHERE articulo_id = @muestra", new { muestra });
        await AnularAsync(db, suc, id);
        Assert.Equal(3, await Fac.ExistenciaAsync(db, suc, muestra));
    }

    // ---------- FAC-03 · Consulta y detalle ----------

    [Fact]
    public async Task La_consulta_es_de_la_sucursal_activa_con_filtros_y_tope()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        var s = await Fac.ServicioAsync(db, 10m);
        var marca = DbPrueba.NombreUnico("cli");
        var paciente = await db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES ('[PRUEBA] José', @marca, DATE '1990-01-01', 'M') RETURNING paciente_id",
            new { marca });
        var factura = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)), 10m, paciente: paciente);
        var recibo = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(s)), 10m, paciente: paciente);
        await Fac.EmitirAsync(db, otra, "RECIBO", Fac.Json(Fac.S(s)), 10m, paciente: paciente);
        await AnularAsync(db, suc, recibo);
        var numeroRecibo = await db.ScalarAsync<string>("SELECT numero_documento FROM fac.documento WHERE documento_id = @recibo", new { recibo });

        async Task<int[]> ListarAsync(string? numero = null, string? desde = null, string? hasta = null, string? cliente = null,
            string? estado = null, string? tipo = null, int limite = 200, int? sucursal = null) =>
            (await db.QueryAsync<int>(
                "SELECT documento_id FROM fac.fn_documento_listar(@suc, @numero, @desde::date, @hasta::date, @cliente, @estado, @tipo, @limite)",
                new { suc = sucursal ?? suc, numero, desde, hasta, cliente, estado, tipo, limite })).ToArray();

        var buscar = "jose " + marca.ToUpperInvariant(); // sin tilde, en mayúsculas: el nombre del paciente
        Assert.Equal(new[] { recibo, factura }, await ListarAsync(cliente: buscar));
        Assert.Equal(new[] { factura }, await ListarAsync(cliente: buscar, tipo: "FACTURA"));
        Assert.Equal(new[] { recibo }, await ListarAsync(cliente: buscar, estado: "ANULADO"));
        Assert.Equal(new[] { recibo }, await ListarAsync(numero: numeroRecibo));
        Assert.Empty(await ListarAsync(cliente: buscar, hasta: "2000-01-01"));
        var hoy = await db.ScalarAsync<string>("SELECT to_char(cfg.fn_ahora(), 'YYYY-MM-DD')");
        Assert.Equal(2, (await ListarAsync(cliente: buscar, desde: hoy, hasta: hoy)).Length);
        Assert.Single(await ListarAsync(cliente: buscar, sucursal: otra));

        // Tope: devuelve el límite y el total de filas
        var conTope = await db.QueryAsync<(int Id, long Total)>(
            "SELECT documento_id, total_filas FROM fac.fn_documento_listar(@suc, NULL, NULL, NULL, @buscar, NULL, NULL, 1)",
            new { suc, buscar });
        Assert.Equal(new[] { (recibo, 2L) }, conTope);
    }

    [Fact]
    public async Task El_detalle_trae_pagos_efectivo_egreso_y_por_que_no_se_puede_anular()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var a = await Fac.ArticuloAsync(db, precio: 10m, impuesto: "EXENTO", costo: 2m);
        var s = await Fac.ServicioAsync(db, 100m);
        await Fac.AjusteAsync(db, suc, a, 5);
        var ef = await Fac.EfectivoAsync(db);
        var tarjeta = await db.ScalarAsync<int>("SELECT forma_pago_id FROM cat.forma_pago WHERE NOT es_efectivo AND activo ORDER BY forma_pago_id LIMIT 1");
        var id = await db.ScalarAsync<int>(Fac.Emitir, await Fac.ParametrosAsync(db, suc, "RECIBO",
            Fac.Json(Fac.S(s), Fac.A(a, 1, noCobrado: true)), Fac.Pagos((ef, 60m), (tarjeta, 40m))));

        const string sql = "SELECT fac.fn_documento_detalle(@suc, @id)::text";
        var d = await JsonAsync(db, sql, new { suc, id });
        Assert.Equal(60m, d.GetProperty("efectivo").GetDecimal());
        Assert.Equal(2, d.GetProperty("pagos").GetArrayLength());
        Assert.Equal(2, d.GetProperty("lineas").GetArrayLength());
        Assert.Equal(2m, d.GetProperty("egreso").GetProperty("monto").GetDecimal());
        Assert.Equal(JsonValueKind.Null, d.GetProperty("impedimentoAnulacion").ValueKind);

        await AnularAsync(db, suc, id);
        d = await JsonAsync(db, sql, new { suc, id });
        Assert.Equal("El documento ya está anulado.", d.GetProperty("impedimentoAnulacion").GetString());
        Assert.Equal("ANULADO", d.GetProperty("egreso").GetProperty("estado").GetString());
        Assert.Equal("Error en el cliente", d.GetProperty("motivoAnulacion").GetString());

        var otra = await db.CrearSucursalAsync();
        Assert.Equal("51631", (await Assert.ThrowsAsync<PostgresException>(() =>
            db.ScalarAsync<string>(sql, new { suc = otra, id }))).SqlState);
    }

    // ---------- FAC-03 · Reimpresión y formato carta ----------

    [Fact]
    public async Task La_reimpresion_es_matricial_o_carta_queda_en_la_bitacora_y_marca_el_anulado()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        var s = await Fac.ServicioAsync(db, 10m);
        var id = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)), 10m);
        var admin = await AdminAsync(db);
        const string sql = "SELECT fac.fn_documento_reimprimir(@suc, @id, @formato, @admin, NULL)::text";

        // Logos: el de login existe y el de factura no → la carta usa el del login; la matricial, ninguno
        await db.ExecuteAsync(
            """
            UPDATE cfg.consultorio SET logo_login = '\x89504e470d0a1a0a01'::bytea, logo_login_tipo_mime = 'image/png',
                                       logo_factura = NULL, logo_factura_tipo_mime = NULL
            WHERE consultorio_id = (SELECT min(consultorio_id) FROM cfg.consultorio)
            """);
        await Fac.FijarParametroAsync(db, "MOSTRAR_LOGO_FACTURA", "SI");
        var carta = await JsonAsync(db, sql, new { suc, id, formato = "carta", admin });
        Assert.Equal("CARTA", carta.GetProperty("formato").GetString());
        Assert.Equal(Convert.ToBase64String([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x01]),
            carta.GetProperty("consultorio").GetProperty("logo").GetProperty("base64").GetString());
        Assert.NotEqual(JsonValueKind.Null, carta.GetProperty("cai").ValueKind);
        Assert.Equal(JsonValueKind.Null, carta.GetProperty("anulacion").ValueKind);
        var matricial = await JsonAsync(db, sql, new { suc, id, formato = "MATRICIAL", admin });
        Assert.Equal(JsonValueKind.Null, matricial.GetProperty("consultorio").GetProperty("logo").ValueKind);

        // Con logo de factura, la carta lo prefiere
        await db.ExecuteAsync(
            """
            UPDATE cfg.consultorio SET logo_factura = '\x89504e470d0a1a0a02'::bytea, logo_factura_tipo_mime = 'image/png'
            WHERE consultorio_id = (SELECT min(consultorio_id) FROM cfg.consultorio)
            """);
        carta = await JsonAsync(db, sql, new { suc, id, formato = "CARTA", admin });
        Assert.Equal(Convert.ToBase64String([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x02]),
            carta.GetProperty("consultorio").GetProperty("logo").GetProperty("base64").GetString());

        var bit = await db.QueryAsync<string>(
            """
            SELECT detalle ->> 'formato' FROM seg.bitacora
            WHERE pantalla_codigo = 'FAC-03' AND accion = 'IMPRIMIR' AND entidad = 'fac.documento' AND entidad_id = @id
              AND (detalle ->> 'copia')::boolean
            ORDER BY bitacora_id
            """, new { id });
        Assert.Equal(new[] { "CARTA", "MATRICIAL", "CARTA" }, bit);

        await AnularAsync(db, suc, id, "Duplicada");
        carta = await JsonAsync(db, sql, new { suc, id, formato = "CARTA", admin });
        Assert.Equal("ANULADO", carta.GetProperty("documento").GetProperty("estado").GetString());
        Assert.Equal("Duplicada", carta.GetProperty("anulacion").GetProperty("motivo").GetString());

        var otra = await db.CrearSucursalAsync();
        Assert.Equal("51631", (await Assert.ThrowsAsync<PostgresException>(() =>
            db.ScalarAsync<string>(sql, new { suc = otra, id, formato = "CARTA", admin }))).SqlState);
        Assert.Equal("51636", (await Assert.ThrowsAsync<PostgresException>(() =>
            db.ScalarAsync<string>(sql, new { suc, id, formato = "PDF", admin }))).SqlState);
    }

    [Fact]
    public async Task Al_emitir_se_abre_el_formato_de_FORMATO_FACTURA()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var s = await Fac.ServicioAsync(db, 10m);
        var id = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(s)), 10m);
        var admin = await AdminAsync(db);
        const string sql = "SELECT fac.fn_documento_hoja_emision(@suc, @id, @admin) ->> 'formato'";

        await Fac.FijarParametroAsync(db, "FORMATO_FACTURA", "CARTA");
        Assert.Equal("CARTA", await db.ScalarAsync<string>(sql, new { suc, id, admin }));
        await Fac.FijarParametroAsync(db, "FORMATO_FACTURA", "MATRICIAL");
        Assert.Equal("MATRICIAL", await db.ScalarAsync<string>(sql, new { suc, id, admin }));
    }

    // ---------- CLI-05 · Historial con facturas y pagos ----------

    [Fact]
    public async Task El_historial_suma_facturas_y_pagos_de_todas_las_sucursales_solo_con_permiso_y_el_expediente_no_lleva_montos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        var s = await Fac.ServicioAsync(db, 1234.5m);
        var paciente = await db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES ('[PRUEBA] Historial', 'Fac', DATE '1990-01-01', 'F') RETURNING paciente_id");
        var factura = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)), 1234.5m, paciente: paciente);
        var recibo = await Fac.EmitirAsync(db, otra, "RECIBO", Fac.Json(Fac.S(s)), 1234.5m, paciente: paciente);
        await AnularAsync(db, otra, recibo);

        const string sql =
            """
            SELECT tipo, referencia_id, titulo, detalle, estado, monto, sucursal
            FROM cli.fn_historial_listar(@paciente, DATE '2000-01-01', DATE '2100-01-01', 200, @documentos, false)
            """;
        var con = await db.QueryAsync<(string Tipo, int Id, string Titulo, string Detalle, string Estado, decimal Monto, string Sucursal)>(
            sql, new { paciente, documentos = true });
        var nombreSuc = await db.ScalarAsync<string>("SELECT nombre FROM cfg.sucursal WHERE sucursal_id = @suc", new { suc });
        var f = Assert.Single(con, e => e.Tipo == "FACTURA");
        Assert.Equal((factura, "Efectivo L 1,234.50", "VIGENTE", 1234.5m, nombreSuc), (f.Id, f.Detalle, f.Estado, f.Monto, f.Sucursal));
        Assert.StartsWith("Factura ", f.Titulo);
        var r = Assert.Single(con, e => e.Tipo == "RECIBO");
        Assert.Equal((recibo, "ANULADO"), (r.Id, r.Estado));

        Assert.Empty(await db.QueryAsync<(string, int, string, string, string, decimal, string)>(sql, new { paciente, documentos = false }));

        // IMP-03 (expediente): sin documentos ni montos
        var admin = await AdminAsync(db);
        var expediente = await db.ScalarAsync<string>(
            "SELECT cli.fn_expediente_imprimir(@paciente, DATE '2000-01-01', DATE '2100-01-01', @admin, NULL)::text",
            new { paciente, admin });
        var numero = await db.ScalarAsync<string>("SELECT numero_documento FROM fac.documento WHERE documento_id = @factura", new { factura });
        Assert.DoesNotContain(numero, expediente);
        Assert.DoesNotContain("1234.5", expediente);
    }
}
