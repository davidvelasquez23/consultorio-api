using System.Globalization;
using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Ayudas de las pruebas de facturación (Fase 6A). Los CAI, servicios y artículos se crean dentro de la transacción
/// de la prueba, en sucursales de prueba: no queda nada en la base.
/// </summary>
internal static class Fac
{
    public const string Emitir =
        """
        SELECT fac.fn_documento_emitir(@sucursal, @tipo, @paciente, @cliente, @rtn, @medico, @atencion, @lineas::jsonb,
                                       @pagos::jsonb, @confirmar, @usuario, NULL)
        """;

    public static string CaiAleatorio()
    {
        var h = (Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")).ToUpperInvariant();
        return $"{h[..6]}-{h[6..12]}-{h[12..18]}-{h[18..24]}-{h[24..30]}-{h[30..32]}";
    }

    /// <summary>CAI activo de factura en la sucursal (inserción directa, dentro de la transacción).</summary>
    public static async Task<int> CaiAsync(DbPrueba db, int sucursal, int inicial = 1, int final = 100, int? siguiente = null,
        int diasParaVencer = 30) =>
        await db.ScalarAsync<int>(
            """
            INSERT INTO cfg.cai (sucursal_id, tipo_documento_id, cai, establecimiento, punto_emision, tipo, rango_inicial,
                                 rango_final, numero_siguiente, fecha_limite, usuario_creacion_id)
            SELECT @sucursal, t.tipo_documento_id, @cai, s.establecimiento, '001', '01', @inicial, @final, @siguiente,
                   cfg.fn_ahora()::date + @dias, (SELECT usuario_id FROM seg.usuario WHERE nombre_usuario = 'admin')
            FROM cfg.tipo_documento t, cfg.sucursal s
            WHERE t.codigo = 'FACTURA' AND s.sucursal_id = @sucursal
            RETURNING cai_id
            """, new { sucursal, cai = CaiAleatorio(), inicial, final, siguiente = siguiente ?? inicial, dias = diasParaVencer });

    public static Task<int> ServicioAsync(DbPrueba db, decimal precio, string impuesto = "EXENTO") =>
        db.ScalarAsync<int>(
            """
            INSERT INTO cat.servicio (nombre, precio, impuesto_id)
            VALUES (@n, @precio, (SELECT impuesto_id FROM cat.impuesto WHERE codigo = @impuesto)) RETURNING servicio_id
            """, new { n = "[PRUEBA] " + DbPrueba.NombreUnico("serv"), precio, impuesto });

    public static Task<int> ArticuloAsync(DbPrueba db, decimal precio = 10m, string impuesto = "ISV15", decimal costo = 4m,
        bool controla = true) =>
        db.ScalarAsync<int>(
            """
            WITH c AS (INSERT INTO cat.categoria_articulo (nombre) VALUES (@n) RETURNING categoria_articulo_id)
            INSERT INTO cat.articulo (nombre, presentacion, categoria_articulo_id, impuesto_id, precio, costo_promedio,
                                      controla_inventario)
            SELECT @n, 'Unidad', c.categoria_articulo_id, (SELECT impuesto_id FROM cat.impuesto WHERE codigo = @impuesto),
                   @precio, @costo, @controla
            FROM c RETURNING articulo_id
            """, new { n = "[PRUEBA] " + DbPrueba.NombreUnico("art"), precio, impuesto, costo, controla });

    public static Task<int> EfectivoAsync(DbPrueba db) =>
        db.ScalarAsync<int>("SELECT forma_pago_id FROM cat.forma_pago WHERE es_efectivo");

    public static Dictionary<string, object?> S(int servicio, int cantidad = 1, decimal descuento = 0) =>
        new() { ["servicio_id"] = servicio, ["cantidad"] = cantidad, ["descuento"] = descuento };

    public static Dictionary<string, object?> A(int articulo, int cantidad = 1, decimal descuento = 0, bool noCobrado = false) =>
        new() { ["articulo_id"] = articulo, ["cantidad"] = cantidad, ["descuento"] = descuento, ["no_cobrado"] = noCobrado };

    public static string Json(params Dictionary<string, object?>[] lineas) => JsonSerializer.Serialize(lineas);

    public static string Pagos(params (int Forma, decimal Monto)[] pagos) =>
        JsonSerializer.Serialize(pagos.Select(p => new { forma_pago_id = p.Forma, monto = p.Monto }));

    public static async Task<object> ParametrosAsync(DbPrueba db, int sucursal, string tipo, string lineas, string pagos,
        bool confirmar = false, int? usuario = null, int? paciente = null, int? medico = null, int? atencion = null,
        string cliente = "Consumidor final", string? rtn = null) =>
        new
        {
            sucursal, tipo, paciente, cliente, rtn, medico, atencion, lineas, pagos, confirmar,
            usuario = usuario ?? await InventarioBaseTests.UsuarioAdminAsync(db)
        };

    /// <summary>Emite y devuelve el id; el total se paga en efectivo si no se indican los pagos.</summary>
    public static async Task<int> EmitirAsync(DbPrueba db, int sucursal, string tipo, string lineas, decimal total,
        bool confirmar = false, int? usuario = null, int? paciente = null, int? medico = null, int? atencion = null) =>
        await db.ScalarAsync<int>(Emitir, await ParametrosAsync(db, sucursal, tipo, lineas,
            Pagos((await EfectivoAsync(db), total)), confirmar, usuario, paciente, medico, atencion));

    public static async Task<PostgresException> ErrorAsync(DbPrueba db, object parametros) =>
        await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<int>(Emitir, parametros));

    public static async Task<PostgresException> ErrorEmitirAsync(DbPrueba db, int sucursal, string tipo, string lineas,
        decimal total, bool confirmar = false, int? usuario = null) =>
        await ErrorAsync(db, await ParametrosAsync(db, sucursal, tipo, lineas, Pagos((await EfectivoAsync(db), total)),
            confirmar, usuario));

    public static Task FijarParametroAsync(DbPrueba db, string codigo, string valor) =>
        db.ExecuteAsync("UPDATE cfg.parametro SET valor = @valor WHERE codigo = @codigo", new { codigo, valor });

    public static Task<int> ExistenciaAsync(DbPrueba db, int sucursal, int articulo) =>
        db.ScalarAsync<int>(
            "SELECT coalesce((SELECT cantidad FROM inv.existencia WHERE sucursal_id = @sucursal AND articulo_id = @articulo), 0)",
            new { sucursal, articulo });

    public static Task<int> AjusteAsync(DbPrueba db, int sucursal, int articulo, int cantidad) =>
        InventarioBaseTests.AjusteAsync(db, sucursal, "CONTEO_FISICO", (articulo, cantidad));
}

/// <summary>
/// Modelo de referencia del cálculo (especificación §4.7 y decisiones 4 y 5 de la Fase 6): descuento en monto antes
/// del ISV; ISV por ítem; un redondeo por tasa sobre la suma gravada; las líneas no cobradas no suman; con
/// <c>calculaIsv = false</c> todo va a exento. La base (fac.fn_documento_emitir) debe dar lo mismo.
/// </summary>
internal static class CalculoReferencia
{
    public sealed record Linea(decimal Precio, int Cantidad, decimal Descuento, string Impuesto, bool NoCobrado);

    public sealed record Totales(decimal Subtotal, decimal Descuento, decimal Exento, decimal Gravado15, decimal Gravado18,
        decimal Isv15, decimal Isv18, decimal Total);

    private static decimal R(decimal x) => Math.Round(x, 2, MidpointRounding.AwayFromZero);

    public static Totales Calcular(IEnumerable<Linea> lineas, bool calculaIsv, decimal p15 = 15m, decimal p18 = 18m)
    {
        decimal sub = 0, desc = 0, ex = 0, g15 = 0, g18 = 0;
        foreach (var l in lineas.Where(l => !l.NoCobrado))
        {
            var s = R(l.Cantidad * l.Precio);
            sub += s;
            desc += l.Descuento;
            var importe = s - l.Descuento;
            if (!calculaIsv || l.Impuesto == "EXENTO") ex += importe;
            else if (l.Impuesto == "ISV15") g15 += importe;
            else g18 += importe;
        }

        var i15 = R(g15 * p15 / 100);
        var i18 = R(g18 * p18 / 100);
        return new Totales(sub, desc, ex, g15, g18, i15, i18, ex + g15 + g18 + i15 + i18);
    }

    /// <summary>"precio|cantidad|descuento|impuesto[|nc]" separadas por ';'.</summary>
    public static IReadOnlyList<Linea> Parse(string texto) =>
        texto.Split(';').Select(t =>
        {
            var p = t.Split('|');
            return new Linea(decimal.Parse(p[0], CultureInfo.InvariantCulture), int.Parse(p[1], CultureInfo.InvariantCulture),
                decimal.Parse(p[2], CultureInfo.InvariantCulture), p[3], p.Length > 4 && p[4] == "nc");
        }).ToList();
}

/// <summary>FAC-01 en la base (Fase 6A): correlativos, CAI, cálculo, existencia, no cobradas, egreso, permisos,
/// mes cerrado, sucursal, eliminación del historial, inmutabilidad y hoja. Todo se revierte.</summary>
public sealed class FacturacionBaseTests
{
    private static Task<int> AdminAsync(DbPrueba db) => InventarioBaseTests.UsuarioAdminAsync(db);

    private static Task<(int Siguiente, int Emitidas)> CaiEstadoAsync(DbPrueba db, int cai) =>
        db.QueryFirstOrDefaultAsync<(int, int)>("SELECT numero_siguiente, facturas_emitidas FROM cfg.cai WHERE cai_id = @cai", new { cai });

    private static Task<int> ReciboSiguienteAsync(DbPrueba db) =>
        db.ScalarAsync<int>("SELECT numero_siguiente FROM cfg.tipo_documento WHERE codigo = 'RECIBO'");

    private static Task<string> NumeroAsync(DbPrueba db, int documento) =>
        db.ScalarAsync<string>("SELECT numero_documento FROM fac.documento WHERE documento_id = @documento", new { documento });

    /// <summary>Usuario con un rol que tiene solo esas acciones de FAC-01.</summary>
    private static async Task<int> UsuarioConAsync(DbPrueba db, params string[] acciones)
    {
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, acciones.Select(a => ("FAC-01", a)).ToArray());
        return await db.CrearUsuarioAsync(DbPrueba.NombreUnico("fac"), "Correcta123", rol, false);
    }

    // ---------- Correlativos y CAI ----------

    [Fact]
    public async Task La_factura_toma_el_correlativo_del_CAI_de_su_sucursal_y_suma_facturas_emitidas_sin_tocar_el_recibo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        var cai = await Fac.CaiAsync(db, suc, inicial: 41, final: 50);
        var caiOtra = await Fac.CaiAsync(db, otra, inicial: 1, final: 50);
        var s = await Fac.ServicioAsync(db, 100m);
        var est = await db.ScalarAsync<string>("SELECT establecimiento FROM cfg.sucursal WHERE sucursal_id = @suc", new { suc });
        var recibo = await ReciboSiguienteAsync(db);

        var f1 = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)), 100m);
        var f2 = await Fac.EmitirAsync(db, suc, "factura", Fac.Json(Fac.S(s)), 100m);

        Assert.Equal($"{est}-001-01-00000041", await NumeroAsync(db, f1));
        Assert.Equal($"{est}-001-01-00000042", await NumeroAsync(db, f2));
        Assert.Equal((43, 2), await CaiEstadoAsync(db, cai));
        Assert.Equal((1, 0), await CaiEstadoAsync(db, caiOtra));
        Assert.Equal(recibo, await ReciboSiguienteAsync(db));
        Assert.Equal(suc, await db.ScalarAsync<int>("SELECT sucursal_id FROM fac.documento WHERE documento_id = @f1", new { f1 }));

        // Después, CFG-02 ya no corrige ese CAI (51119)
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(
            """
            SELECT cfg.fn_cai_corregir(@suc, @cai, c.cai, c.establecimiento, '001', '01', 41, 60, 43, cfg.fn_ahora()::date + 10, NULL, NULL)
            FROM cfg.cai c WHERE c.cai_id = @cai
            """, new { suc, cai }));
        Assert.Equal("51119", ex.SqlState);
    }

    [Fact]
    public async Task El_recibo_usa_su_propia_serie_y_nunca_consume_numeros_SAR()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var cai = await Fac.CaiAsync(db, suc);
        var s = await Fac.ServicioAsync(db, 80m, "ISV15");
        var antes = await ReciboSiguienteAsync(db);

        var r1 = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(s)), 92m);
        var r2 = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(s)), 92m);

        Assert.Equal($"RI-{antes:000000}", await NumeroAsync(db, r1));
        Assert.Equal($"RI-{antes + 1:000000}", await NumeroAsync(db, r2));
        Assert.Equal(antes + 2, await ReciboSiguienteAsync(db));
        Assert.Equal((1, 0), await CaiEstadoAsync(db, cai));
        Assert.Null(await db.QueryFirstOrDefaultAsync<int?>("SELECT cai_id FROM fac.documento WHERE documento_id = @r1", new { r1 }));
    }

    [Fact]
    public async Task Una_emision_que_falla_no_mueve_el_correlativo_ni_facturas_emitidas()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var cai = await Fac.CaiAsync(db, suc);
        var s = await Fac.ServicioAsync(db, 100m);
        var recibo = await ReciboSiguienteAsync(db);

        Assert.Equal("51628", (await Fac.ErrorEmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)), 99m)).SqlState);
        Assert.Equal("51628", (await Fac.ErrorEmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(s)), 101m)).SqlState);

        Assert.Equal((1, 0), await CaiEstadoAsync(db, cai));
        Assert.Equal(recibo, await ReciboSiguienteAsync(db));
        var f = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)), 100m);
        Assert.EndsWith("-00000001", await NumeroAsync(db, f));
    }

    [Fact]
    public async Task No_se_emite_factura_sin_CAI_activo_con_el_CAI_vencido_o_con_el_rango_agotado()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var s = await Fac.ServicioAsync(db, 50m);
        var lineas = Fac.Json(Fac.S(s));

        var sinCai = await db.CrearSucursalAsync();
        Assert.Equal("51618", (await Fac.ErrorEmitirAsync(db, sinCai, "FACTURA", lineas, 50m)).SqlState);
        await Fac.EmitirAsync(db, sinCai, "RECIBO", lineas, 50m); // sin CAI, el recibo sí

        var vencido = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, vencido, diasParaVencer: -1);
        Assert.Equal("51619", (await Fac.ErrorEmitirAsync(db, vencido, "FACTURA", lineas, 50m)).SqlState);

        var hoy = await db.CrearSucursalAsync();
        var caiHoy = await Fac.CaiAsync(db, hoy, diasParaVencer: 0); // vence hoy: todavía se emite
        await Fac.EmitirAsync(db, hoy, "FACTURA", lineas, 50m);

        var agotado = await db.CrearSucursalAsync();
        var caiAgotado = await Fac.CaiAsync(db, agotado, inicial: 1, final: 2, siguiente: 2);
        await Fac.EmitirAsync(db, agotado, "FACTURA", lineas, 50m); // el último número del rango
        Assert.Equal("51620", (await Fac.ErrorEmitirAsync(db, agotado, "FACTURA", lineas, 50m)).SqlState);
        Assert.Equal((3, 1), await CaiEstadoAsync(db, caiAgotado));
        Assert.Equal((2, 1), await CaiEstadoAsync(db, caiHoy));
    }

    // ---------- Cálculo ----------

    [Theory]
    [InlineData("500|1|50|EXENTO;10|3|0.33|ISV15", true)]                // descuento antes del ISV
    [InlineData("100|1|100|EXENTO;20|1|0|ISV18", true)]                  // servicio gratis: 100 % de descuento
    [InlineData("0.03|1|0|ISV15;0.05|1|0|ISV15;0.02|1|0|ISV15", true)]   // un redondeo por tasa: 0.10 × 15 % = 0.02
    [InlineData("15|2|0|ISV15;8|1|0|ISV18|nc;12.5|3|1.5|ISV18", true)]   // la no cobrada no suma
    [InlineData("33.33|3|0.01|ISV15;19.99|7|0|ISV18;45|1|0|EXENTO", true)]
    [InlineData("80|1|0|ISV15;50|2|10|ISV18", false)]                    // recibo con RECIBO_CALCULA_ISV = NO: todo exento
    public async Task Los_totales_de_la_base_coinciden_con_el_calculo_de_referencia(string lineasTexto, bool calculaIsv)
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        await Fac.FijarParametroAsync(db, "RECIBO_CALCULA_ISV", calculaIsv ? "SI" : "NO");
        var p15 = await db.ScalarAsync<decimal>("SELECT porcentaje FROM cat.impuesto WHERE codigo = 'ISV15'");
        var p18 = await db.ScalarAsync<decimal>("SELECT porcentaje FROM cat.impuesto WHERE codigo = 'ISV18'");
        var lineas = CalculoReferencia.Parse(lineasTexto);
        var esperado = CalculoReferencia.Calcular(lineas, calculaIsv, p15, p18);

        var json = new List<Dictionary<string, object?>>();
        foreach (var l in lineas)
            json.Add(l.NoCobrado
                ? Fac.A(await Fac.ArticuloAsync(db, l.Precio, l.Impuesto, controla: false), l.Cantidad, noCobrado: true)
                : Fac.S(await Fac.ServicioAsync(db, l.Precio, l.Impuesto), l.Cantidad, l.Descuento));

        var id = await Fac.EmitirAsync(db, suc, calculaIsv ? "FACTURA" : "RECIBO", Fac.Json(json.ToArray()), esperado.Total);

        var t = await db.QueryFirstOrDefaultAsync<CalculoReferencia.Totales>(
            """
            SELECT subtotal, descuento, exento, gravado_15 AS gravado15, gravado_18 AS gravado18, isv_15 AS isv15,
                   isv_18 AS isv18, total
            FROM fac.documento WHERE documento_id = @id
            """, new { id });
        Assert.Equal(esperado, t);
        Assert.Equal(calculaIsv, await db.ScalarAsync<bool>("SELECT calcula_isv FROM fac.documento WHERE documento_id = @id", new { id }));
    }

    [Fact]
    public async Task El_precio_y_el_impuesto_salen_del_catalogo_y_se_guardan_con_su_porcentaje_del_momento()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        var s = await Fac.ServicioAsync(db, 200m, "ISV18");
        var p18 = await db.ScalarAsync<decimal>("SELECT porcentaje FROM cat.impuesto WHERE codigo = 'ISV18'");
        var total = 200m + Math.Round(200m * p18 / 100, 2, MidpointRounding.AwayFromZero);

        // El cliente no envía precio: si lo envía, se ignora
        var lineas = JsonSerializer.Serialize(new[] { new { servicio_id = s, cantidad = 1, precio = 1m } });
        var id = await Fac.EmitirAsync(db, suc, "FACTURA", lineas, total);

        var l = await db.QueryFirstOrDefaultAsync<(decimal Precio, string Codigo, decimal Porcentaje, string Descripcion)>(
            "SELECT precio, impuesto_codigo, impuesto_porcentaje, descripcion FROM fac.documento_linea WHERE documento_id = @id", new { id });
        Assert.Equal(200m, l.Precio);
        Assert.Equal("ISV18", l.Codigo);
        Assert.Equal(p18, l.Porcentaje);
        Assert.StartsWith("[PRUEBA] serv", l.Descripcion);
    }

    [Fact]
    public async Task Validaciones_de_lineas_pagos_cliente_y_total_cero()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        var s = await Fac.ServicioAsync(db, 10m);
        var a = await Fac.ArticuloAsync(db, controla: false);
        var ef = await Fac.EfectivoAsync(db);
        var inactivo = await Fac.ServicioAsync(db, 10m);
        await db.ExecuteAsync("UPDATE cat.servicio SET activo = false WHERE servicio_id = @inactivo", new { inactivo });
        async Task<string> Codigo(string lineas, decimal total = 10m, string tipo = "FACTURA", string cliente = "Consumidor final",
            string? rtn = null, string? pagos = null) =>
            (await Fac.ErrorAsync(db, await Fac.ParametrosAsync(db, suc, tipo, lineas, pagos ?? Fac.Pagos((ef, total)),
                cliente: cliente, rtn: rtn))).SqlState;

        Assert.Equal("51601", await Codigo(Fac.Json(Fac.S(s)), tipo: "NOTA"));
        Assert.Equal("51603", await Codigo(Fac.Json(Fac.S(s)), cliente: "   "));
        Assert.Equal("51604", await Codigo(Fac.Json(Fac.S(s)), rtn: "0801-1990"));
        Assert.Equal("51606", await Codigo("[]"));
        Assert.Equal("51606", await Codigo(Fac.Json(Enumerable.Range(0, 101).Select(_ => Fac.S(s)).ToArray())));
        Assert.Equal("51607", await Codigo("""[{"cantidad":1}]"""));
        Assert.Equal("51607", await Codigo(JsonSerializer.Serialize(new[] { new { servicio_id = s, articulo_id = a, cantidad = 1 } })));
        Assert.Equal("51608", await Codigo(Fac.Json(Fac.S(s, 0))));
        Assert.Equal("51608", await Codigo(Fac.Json(Fac.S(s, 10000))));
        Assert.Equal("51609", await Codigo(Fac.Json(Fac.S(s, 1, -1))));
        Assert.Equal("51609", await Codigo(Fac.Json(Fac.S(s, 1, 10.01m))));           // descuento mayor que el subtotal
        Assert.Equal("51610", await Codigo(JsonSerializer.Serialize(new[] { new { servicio_id = s, cantidad = 1, no_cobrado = true } })));
        Assert.Equal("51610", await Codigo(Fac.Json(Fac.A(a, 1, 1m, noCobrado: true)))); // no cobrada sin descuento
        Assert.Equal("51611", await Codigo(Fac.Json(Fac.S(s), Fac.S(s)), 20m));
        Assert.Equal("51622", await Codigo(Fac.Json(Fac.S(inactivo))));
        Assert.Equal("51623", await Codigo(Fac.Json(Fac.A(int.MaxValue))));
        Assert.Equal("51627", await Codigo(Fac.Json(Fac.S(s, 1, 10m)), 0m, pagos: "[]"));   // total 0 (pendiente con el contador)
        Assert.Equal("51627", await Codigo(Fac.Json(Fac.A(a, 1, noCobrado: true)), 0m, pagos: "[]"));
        Assert.Equal("51628", await Codigo(Fac.Json(Fac.S(s)), 9.99m));
        Assert.Equal("51612", await Codigo(Fac.Json(Fac.S(s)), pagos: Fac.Pagos((ef, 5m), (ef, 5m))));
        Assert.Equal("51613", await Codigo(Fac.Json(Fac.S(s)), pagos: Fac.Pagos((ef, 10m), (ef + 1000, 0m))));
        Assert.Equal("51617", await Codigo(Fac.Json(Fac.S(s)), pagos: Fac.Pagos((int.MaxValue, 10m))));

        // Varios pagos que suman exactamente el total
        var tarjeta = await db.ScalarAsync<int>("SELECT min(forma_pago_id) FROM cat.forma_pago WHERE NOT es_efectivo AND activo");
        await db.ScalarAsync<int>(Fac.Emitir, await Fac.ParametrosAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s, 3)),
            Fac.Pagos((ef, 12.5m), (tarjeta, 17.5m)), rtn: "08011990123456"));
    }

    // ---------- Existencia ----------

    [Fact]
    public async Task Sin_existencia_ADVERTIR_pide_confirmacion_y_al_confirmar_exige_SIN_STOCK()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        await Fac.FijarParametroAsync(db, "FACTURAR_SIN_STOCK", "ADVERTIR");
        var a = await Fac.ArticuloAsync(db, precio: 10m, impuesto: "EXENTO");
        await Fac.AjusteAsync(db, suc, a, 2);
        var lineas = Fac.Json(Fac.A(a, 3));

        var ex = await Fac.ErrorEmitirAsync(db, suc, "FACTURA", lineas, 30m);
        Assert.Equal("51625", ex.SqlState);
        Assert.Equal("CONFIRMAR:SIN_STOCK", ex.Hint);
        Assert.Contains("(hay 2, se necesitan 3)", ex.MessageText);

        var sinPermiso = await UsuarioConAsync(db, "VER", "CREAR");
        var ex2 = await Fac.ErrorEmitirAsync(db, suc, "FACTURA", lineas, 30m, confirmar: true, usuario: sinPermiso);
        Assert.Equal("51626", ex2.SqlState);
        Assert.Equal("NO_AUTORIZADO", ex2.Hint);

        var conPermiso = await UsuarioConAsync(db, "VER", "CREAR", "SIN_STOCK");
        var id = await Fac.EmitirAsync(db, suc, "FACTURA", lineas, 30m, confirmar: true, usuario: conPermiso);
        Assert.Equal(-1, await Fac.ExistenciaAsync(db, suc, a));
        Assert.True(await db.ScalarAsync<bool>("SELECT sin_stock FROM fac.documento WHERE documento_id = @id", new { id }));

        // Con existencia suficiente no pide nada y no queda marcado
        await Fac.AjusteAsync(db, suc, a, 5);
        var id2 = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.A(a, 4)), 40m);
        Assert.False(await db.ScalarAsync<bool>("SELECT sin_stock FROM fac.documento WHERE documento_id = @id2", new { id2 }));
        Assert.Equal(0, await Fac.ExistenciaAsync(db, suc, a));
    }

    [Fact]
    public async Task Sin_existencia_BLOQUEAR_rechaza_aunque_se_confirme_y_cuenta_tambien_las_no_cobradas()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        await Fac.FijarParametroAsync(db, "FACTURAR_SIN_STOCK", "BLOQUEAR");
        var a = await Fac.ArticuloAsync(db, precio: 10m, impuesto: "EXENTO");
        await Fac.AjusteAsync(db, suc, a, 3);

        // 2 cobradas + 2 no cobradas = 4 > 3
        var lineas = Fac.Json(Fac.A(a, 2), Fac.A(a, 2, noCobrado: true));
        Assert.Equal("51624", (await Fac.ErrorEmitirAsync(db, suc, "FACTURA", lineas, 20m)).SqlState);
        Assert.Equal("51624", (await Fac.ErrorEmitirAsync(db, suc, "FACTURA", lineas, 20m, confirmar: true)).SqlState);
        Assert.Equal(3, await Fac.ExistenciaAsync(db, suc, a));
    }

    [Fact]
    public async Task La_existencia_es_la_de_la_sucursal_de_la_sesion()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var otra = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        await Fac.FijarParametroAsync(db, "FACTURAR_SIN_STOCK", "BLOQUEAR");
        var a = await Fac.ArticuloAsync(db, precio: 10m, impuesto: "EXENTO");
        await Fac.AjusteAsync(db, otra, a, 10);

        Assert.Equal("51624", (await Fac.ErrorEmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.A(a)), 10m)).SqlState);
        await Fac.AjusteAsync(db, suc, a, 1);
        await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.A(a)), 10m);
        Assert.Equal(0, await Fac.ExistenciaAsync(db, suc, a));
        Assert.Equal(10, await Fac.ExistenciaAsync(db, otra, a));
    }

    // ---------- Líneas no cobradas, movimientos y egreso ----------

    [Fact]
    public async Task Las_no_cobradas_no_suman_descuentan_inventario_como_CONSUMO_y_generan_un_egreso_al_costo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        var vendido = await Fac.ArticuloAsync(db, precio: 10m, impuesto: "EXENTO", costo: 4m);
        var regalado = await Fac.ArticuloAsync(db, precio: 50m, impuesto: "ISV15", costo: 3.333333m);
        var sinControl = await Fac.ArticuloAsync(db, precio: 5m, impuesto: "EXENTO", costo: 1.25m, controla: false);
        await Fac.AjusteAsync(db, suc, vendido, 10);
        await Fac.AjusteAsync(db, suc, regalado, 10);

        var id = await Fac.EmitirAsync(db, suc, "FACTURA",
            Fac.Json(Fac.A(vendido, 2), Fac.A(regalado, 3, noCobrado: true), Fac.A(sinControl, 2, noCobrado: true)), 20m);

        Assert.Equal(20m, await db.ScalarAsync<decimal>("SELECT total FROM fac.documento WHERE documento_id = @id", new { id }));
        Assert.Equal(8, await Fac.ExistenciaAsync(db, suc, vendido));
        Assert.Equal(7, await Fac.ExistenciaAsync(db, suc, regalado));

        var movs = await db.QueryAsync<(string Tipo, int Articulo, int Cantidad, decimal Costo, string Documento)>(
            """
            SELECT tipo, articulo_id, cantidad, costo_unitario, inv.fn_movimiento_documento(origen_tabla, origen_id)
            FROM inv.movimiento WHERE origen_tabla = 'fac.documento' AND origen_id = @id ORDER BY movimiento_id
            """, new { id });
        var numero = await NumeroAsync(db, id);
        Assert.Equal(
            new[] { ("VENTA", vendido, -2, 4m, "Factura " + numero), ("CONSUMO", regalado, -3, 3.333333m, "Factura " + numero) },
            movs);

        // Egreso: 3 × 3.333333 = 10.00 + 2 × 1.25 = 2.50 → 12.50, con la fecha de hoy, en "Consumo de insumos"
        var e = await db.QueryFirstOrDefaultAsync<(string Origen, decimal Monto, string Categoria, DateTime Fecha, string Descripcion)>(
            """
            SELECT e.origen, e.monto, g.codigo, e.fecha, e.descripcion FROM egr.egreso e
            JOIN cat.categoria_gasto g ON g.categoria_gasto_id = e.categoria_gasto_id
            WHERE e.origen = 'DOCUMENTO' AND e.origen_id = @id
            """, new { id });
        Assert.Equal(("DOCUMENTO", 12.50m, "CONSUMO", await db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()::date"),
            "Insumos no cobrados · Factura " + numero), e);
    }

    [Fact]
    public async Task Sin_lineas_no_cobradas_o_con_costo_cero_no_hay_egreso()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        var s = await Fac.ServicioAsync(db, 10m);
        var muestra = await Fac.ArticuloAsync(db, costo: 0m, controla: false);

        var a = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)), 10m);
        var b = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s), Fac.A(muestra, 5, noCobrado: true)), 10m);
        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM egr.egreso WHERE origen = 'DOCUMENTO' AND origen_id IN (@a, @b)", new { a, b }));
    }

    // ---------- Permisos, parámetros, mes y sucursal ----------

    [Fact]
    public async Task El_recibo_requiere_el_permiso_RECIBO_validado_en_la_base()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var s = await Fac.ServicioAsync(db, 10m);
        var sinRecibo = await UsuarioConAsync(db, "VER", "CREAR");
        var conRecibo = await UsuarioConAsync(db, "VER", "CREAR", "RECIBO");

        var ex = await Fac.ErrorEmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(s)), 10m, usuario: sinRecibo);
        Assert.Equal(("51602", "NO_AUTORIZADO"), (ex.SqlState, ex.Hint));
        await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(s)), 10m, usuario: conRecibo);
    }

    [Fact]
    public async Task Con_caja_obligatoria_no_se_emite_mientras_no_exista_la_caja_y_sin_ella_queda_sin_sesion_de_caja()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        var s = await Fac.ServicioAsync(db, 10m);

        await Fac.FijarParametroAsync(db, "CAJA_OBLIGATORIA", "NO");
        var id = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)), 10m);
        Assert.Null(await db.QueryFirstOrDefaultAsync<int?>("SELECT caja_sesion_id FROM fac.documento WHERE documento_id = @id", new { id }));

        await Fac.FijarParametroAsync(db, "CAJA_OBLIGATORIA", "SI");
        Assert.Equal("51605", (await Fac.ErrorEmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)), 10m)).SqlState);
    }

    [Fact]
    public async Task Respeta_el_mes_cerrado_y_la_sucursal_inactiva()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        var s = await Fac.ServicioAsync(db, 10m);

        await db.ExecuteAsync("UPDATE cfg.sucursal SET activo = false WHERE sucursal_id = @suc", new { suc });
        Assert.Equal("51139", (await Fac.ErrorEmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)), 10m)).SqlState);
        await db.ExecuteAsync("UPDATE cfg.sucursal SET activo = true WHERE sucursal_id = @suc", new { suc });

        await db.ExecuteAsync(
            """
            INSERT INTO cfg.cierre_mes (anio, mes, estado, fecha_cierre)
            VALUES (extract(year FROM cfg.fn_ahora()), extract(month FROM cfg.fn_ahora()), 'CERRADO', cfg.fn_ahora())
            ON CONFLICT (anio, mes) DO UPDATE SET estado = 'CERRADO'
            """);
        Assert.Equal("51123", (await Fac.ErrorEmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)), 10m)).SqlState);
    }

    [Fact]
    public async Task La_fecha_es_la_hora_de_Honduras_y_la_emision_queda_en_la_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        var s = await Fac.ServicioAsync(db, 10m);
        var f = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)), 10m);
        var r = await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(s)), 10m);

        // now() es fijo en la transacción: la fecha es la de Tegucigalpa (UTC−6), no la del servidor (UTC)
        Assert.True(await db.ScalarAsync<bool>(
            "SELECT fecha = (now() AT TIME ZONE 'America/Tegucigalpa')::timestamp(0) FROM fac.documento WHERE documento_id = @f", new { f }));

        var bit = await db.QueryAsync<(string Accion, long Id)>(
            """
            SELECT accion, entidad_id FROM seg.bitacora
            WHERE pantalla_codigo = 'FAC-01' AND entidad = 'fac.documento' AND entidad_id IN (@f, @r) ORDER BY entidad_id
            """, new { f, r });
        Assert.Equal(new[] { ("CREAR", (long)f), ("RECIBO", (long)r) }, bit);
    }

    // ---------- Atención y eliminación del historial ----------

    [Fact]
    public async Task Desde_una_atencion_el_paciente_y_el_medico_salen_de_ella_y_al_eliminar_el_historial_la_factura_se_conserva()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        var s = await Fac.ServicioAsync(db, 300m);
        var nombres = "[PRUEBA] " + DbPrueba.NombreUnico("pac");
        var paciente = await db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES (@nombres, 'Prueba', DATE '1990-05-10', 'F') RETURNING paciente_id",
            new { nombres });
        var otroPaciente = await db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES ('[PRUEBA] Otro', 'Prueba', DATE '1991-05-10', 'M') RETURNING paciente_id");
        var medico = await db.ScalarAsync<int>("INSERT INTO cat.medico (nombre) VALUES ('[PRUEBA] Médico') RETURNING medico_id");
        var admin = await AdminAsync(db);
        var atencion = await db.ScalarAsync<int>(
            "SELECT cli.fn_atencion_crear(@suc, @paciente, @medico, NULL, 'Control', NULL, NULL, NULL, NULL, @admin, NULL)",
            new { suc, paciente, medico, admin });

        var ef = await Fac.EfectivoAsync(db);
        Assert.Equal("51614", (await Fac.ErrorAsync(db, await Fac.ParametrosAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)),
            Fac.Pagos((ef, 300m)), paciente: otroPaciente, atencion: atencion))).SqlState);
        Assert.Equal("51614", (await Fac.ErrorAsync(db, await Fac.ParametrosAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)),
            Fac.Pagos((ef, 300m)), atencion: int.MaxValue))).SqlState);

        var id = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)), 300m, atencion: atencion);
        Assert.Equal((paciente, medico, atencion), await db.QueryFirstOrDefaultAsync<(int, int, int)>(
            "SELECT paciente_id, medico_id, atencion_id FROM fac.documento WHERE documento_id = @id", new { id }));

        await db.ExecuteAsync("SELECT cli.fn_historial_eliminar(@paciente, 'Pedido del paciente', @nombre, @admin, NULL)",
            new { paciente, nombre = nombres + " Prueba", admin });

        var d = await db.QueryFirstOrDefaultAsync<(int? Atencion, int Paciente, int Medico, decimal Total, string Estado)>(
            "SELECT atencion_id, paciente_id, medico_id, total, estado FROM fac.documento WHERE documento_id = @id", new { id });
        Assert.Equal(((int?)null, paciente, medico, 300m, "VIGENTE"), d);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM cli.atencion WHERE atencion_id = @atencion", new { atencion }));
    }

    [Fact]
    public async Task Medico_manual_activo_y_paciente_existente()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        var s = await Fac.ServicioAsync(db, 10m);
        var inactivo = await db.ScalarAsync<int>("INSERT INTO cat.medico (nombre, activo) VALUES ('[PRUEBA] Inactivo', false) RETURNING medico_id");
        var ef = await Fac.EfectivoAsync(db);

        Assert.Equal("51615", (await Fac.ErrorAsync(db, await Fac.ParametrosAsync(db, suc, "RECIBO", Fac.Json(Fac.S(s)),
            Fac.Pagos((ef, 10m)), medico: inactivo))).SqlState);
        Assert.Equal("51616", (await Fac.ErrorAsync(db, await Fac.ParametrosAsync(db, suc, "RECIBO", Fac.Json(Fac.S(s)),
            Fac.Pagos((ef, 10m)), paciente: int.MaxValue))).SqlState);
    }

    // ---------- Inmutabilidad ----------

    [Fact]
    public async Task El_documento_sus_lineas_y_sus_pagos_no_se_modifican_ni_se_borran()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        var s = await Fac.ServicioAsync(db, 10m);
        var id = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)), 10m);

        foreach (var sql in new[]
                 {
                     "UPDATE fac.documento SET cliente_nombre = 'Otro' WHERE documento_id = @id",
                     "DELETE FROM fac.documento WHERE documento_id = @id",
                     "UPDATE fac.documento_linea SET cantidad = 2 WHERE documento_id = @id",
                     "DELETE FROM fac.documento_linea WHERE documento_id = @id",
                     "UPDATE fac.documento_pago SET monto = 1 WHERE documento_id = @id",
                     "DELETE FROM fac.documento_pago WHERE documento_id = @id"
                 })
            Assert.Equal("51629", (await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, new { id }))).SqlState);
    }

    // ---------- FAC-02 Hoja ----------

    [Fact]
    public async Task La_hoja_lleva_CAI_rango_y_leyenda_y_el_logo_de_factura_solo_con_MOSTRAR_LOGO_FACTURA()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var suc = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc, inicial: 1, final: 500);
        var s = await Fac.ServicioAsync(db, 10m);
        var admin = await AdminAsync(db);
        var id = await Fac.EmitirAsync(db, suc, "FACTURA", Fac.Json(Fac.S(s)), 10m);
        // PNG mínimo (firma de 8 bytes) como logo de factura; el de login, distinto
        await db.ExecuteAsync(
            """
            UPDATE cfg.consultorio SET logo_factura = '\x89504e470d0a1a0a00'::bytea, logo_factura_tipo_mime = 'image/png',
                                       leyenda_factura = 'La factura es beneficio de todos'
            WHERE consultorio_id = (SELECT min(consultorio_id) FROM cfg.consultorio)
            """);

        await Fac.FijarParametroAsync(db, "MOSTRAR_LOGO_FACTURA", "NO");
        var hoja = JsonDocument.Parse(await db.ScalarAsync<string>("SELECT fac.fn_documento_hoja(@id)::text", new { id })).RootElement;
        Assert.Equal(JsonValueKind.Null, hoja.GetProperty("consultorio").GetProperty("logo").ValueKind);
        Assert.Equal("La factura es beneficio de todos", hoja.GetProperty("leyenda").GetString());
        var est = await db.ScalarAsync<string>("SELECT establecimiento FROM cfg.sucursal WHERE sucursal_id = @suc", new { suc });
        Assert.Equal($"{est}-001-01-00000001", hoja.GetProperty("cai").GetProperty("rangoDesde").GetString());
        Assert.Equal($"{est}-001-01-00000500", hoja.GetProperty("cai").GetProperty("rangoHasta").GetString());
        Assert.Equal("Consumidor final", hoja.GetProperty("documento").GetProperty("clienteNombre").GetString());
        Assert.Equal(10m, hoja.GetProperty("totales").GetProperty("total").GetDecimal());

        await Fac.FijarParametroAsync(db, "MOSTRAR_LOGO_FACTURA", "SI");
        hoja = JsonDocument.Parse(await db.ScalarAsync<string>("SELECT fac.fn_documento_hoja(@id)::text", new { id })).RootElement;
        Assert.Equal(Convert.ToBase64String([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00]),
            hoja.GetProperty("consultorio").GetProperty("logo").GetProperty("base64").GetString());

        // La hoja de la emisión: solo el emisor, hoy y en su sucursal
        await db.ScalarAsync<string>("SELECT fac.fn_documento_hoja_emision(@suc, @id, @admin)::text", new { suc, id, admin });
        var otro = await UsuarioConAsync(db, "VER", "CREAR");
        Assert.Equal("51630", (await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync("SELECT fac.fn_documento_hoja_emision(@suc, @id, @otro)", new { suc, id, otro }))).SqlState);
        Assert.Equal("51630", (await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync("SELECT fac.fn_documento_hoja_emision(@otraSuc, @id, @admin)",
                new { otraSuc = -1, id, admin }))).SqlState);
    }
}
