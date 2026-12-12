using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>Ayudas de las pruebas de caja (Fase 9B). Todo dentro de la transacción de la prueba.</summary>
internal static class Caja
{
    public const string Abrir = "SELECT fac.fn_caja_abrir(@sucursal, @fondo, @usuario, NULL)";
    public const string Salida =
        "SELECT fac.fn_caja_salida_registrar(@sucursal, @monto, @concepto, @categoria, @proveedor, @numero, @usuario, NULL)";
    public const string AnularSalida = "SELECT fac.fn_caja_salida_anular(@sucursal, @id, @motivo, @usuario, NULL)";
    public const string Cerrar = "SELECT fac.fn_caja_cerrar(@sucursal, @id, @contado::jsonb, @observacion, @usuario, NULL)";
    public const string Anular = "SELECT fac.fn_documento_anular(@sucursal, @id, @motivo, @usuario, NULL)::text";

    public static async Task<string> CodigoAsync(DbPrueba db, string sql, object? p = null) =>
        (await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, p))).SqlState;

    public static Task<int> UsuarioAsync(DbPrueba db) =>
        db.CrearUsuarioAsync(DbPrueba.NombreUnico("caj"), "Correcta123", debeCambiarContrasena: false);

    public static async Task<int> AdminAsync(DbPrueba db) =>
        await db.CrearUsuarioAsync(DbPrueba.NombreUnico("adm"), "Correcta123", await db.RolAdministradorAsync(), false);

    /// <summary>Sucursal de prueba con CAI y un servicio exento de precio 1 (el total = la cantidad).</summary>
    public static async Task<(int Sucursal, int Servicio)> SucursalAsync(DbPrueba db)
    {
        var suc = await db.CrearSucursalAsync();
        await Fac.CaiAsync(db, suc);
        return (suc, await Fac.ServicioAsync(db, 1m));
    }

    public static Task<int> AbrirAsync(DbPrueba db, int sucursal, int usuario, decimal fondo = 100m) =>
        db.ScalarAsync<int>(Abrir, new { sucursal, fondo, usuario });

    public static Task<int> FormaAsync(DbPrueba db, bool efectivo) =>
        db.ScalarAsync<int>("SELECT forma_pago_id FROM cat.forma_pago WHERE es_efectivo = @efectivo AND activo ORDER BY forma_pago_id LIMIT 1",
            new { efectivo });

    /// <summary>Factura de <paramref name="efectivo"/> en efectivo más <paramref name="tarjeta"/> con otra forma.</summary>
    public static async Task<int> EmitirAsync(DbPrueba db, int sucursal, int servicio, int usuario, decimal efectivo,
        decimal tarjeta = 0)
    {
        var pagos = new List<(int, decimal)>();
        if (efectivo > 0) pagos.Add((await FormaAsync(db, true), efectivo));
        if (tarjeta > 0) pagos.Add((await FormaAsync(db, false), tarjeta));
        var total = (int)(efectivo + tarjeta);
        return await db.ScalarAsync<int>(Fac.Emitir, await Fac.ParametrosAsync(db, sucursal, "FACTURA",
            Fac.Json(Fac.S(servicio, total)), Fac.Pagos([.. pagos]), usuario: usuario));
    }

    public static Task<int> SalidaAsync(DbPrueba db, int sucursal, int usuario, decimal monto, int? categoria = null,
        int? proveedor = null, string? numero = null, string concepto = "Pago de agua") =>
        db.ScalarAsync<int>(Salida, new { sucursal, monto, concepto, categoria, proveedor, numero, usuario });

    public static Task<decimal> EsperadoAsync(DbPrueba db, int caja) =>
        db.ScalarAsync<decimal>("SELECT fac.fn_caja_efectivo_esperado(@caja)", new { caja });

    public static async Task<JsonElement> DetalleAsync(DbPrueba db, int sucursal, int caja, int usuario) =>
        JsonDocument.Parse(await db.ScalarAsync<string>("SELECT fac.fn_caja_detalle(@sucursal, @caja, @usuario)::text",
            new { sucursal, caja, usuario })).RootElement;

    public static string Contado(params (int Forma, decimal Monto)[] contado) =>
        JsonSerializer.Serialize(contado.Select(c => new { forma_pago_id = c.Forma, monto = c.Monto }));

    public static async Task CerrarAsync(DbPrueba db, int sucursal, int caja, int usuario, string contado,
        string? observacion = null) =>
        await db.ExecuteAsync(Cerrar, new { sucursal, id = caja, contado, observacion, usuario });

    public static async Task<JsonElement> AnularDocumentoAsync(DbPrueba db, int sucursal, int documento, int usuario) =>
        JsonDocument.Parse(await db.ScalarAsync<string>(Anular, new { sucursal, id = documento, motivo = "Error", usuario }))
            .RootElement;
}

/// <summary>
/// Fase 9B: FAC-05 Caja. Reglas que hace cumplir la base (todo se revierte): una caja abierta por usuario, esperado,
/// salidas con gasto, cierre con lo contado, emisión ligada a la caja, devolución al anular y CFG-06.
/// </summary>
public sealed class CajaBaseTests
{
    // ---------- Abrir ----------

    [Fact]
    public async Task Una_caja_abierta_por_usuario_en_total_con_fondo_de_0_o_mas()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, _) = await Caja.SucursalAsync(db);
        var (otra, _) = await Caja.SucursalAsync(db);
        var usuario = await Caja.UsuarioAsync(db);

        Assert.Equal("51640", await Caja.CodigoAsync(db, Caja.Abrir, new { sucursal = suc, fondo = -1m, usuario }));
        Assert.Equal("51640", await Caja.CodigoAsync(db, Caja.Abrir, new { sucursal = suc, fondo = 1.234m, usuario }));

        var caja = await Caja.AbrirAsync(db, suc, usuario, 0m);
        Assert.Equal(("ABIERTA", suc, 0m), await db.QueryFirstOrDefaultAsync<(string, int, decimal)>(
            "SELECT estado, sucursal_id, monto_apertura FROM fac.caja_sesion WHERE caja_sesion_id = @caja", new { caja }));
        // Tampoco en otra sucursal
        Assert.Equal("51641", await Caja.CodigoAsync(db, Caja.Abrir, new { sucursal = otra, fondo = 10m, usuario }));
        // Otro usuario sí abre la suya
        await Caja.AbrirAsync(db, suc, await Caja.UsuarioAsync(db));

        var actual = await db.ScalarAsync<string>("SELECT fac.fn_caja_actual(@otra, @usuario)::text", new { otra, usuario });
        Assert.Contains($"\"cajaSesionId\": {caja}", actual);
        Assert.Contains("\"enEstaSucursal\": false", actual);

        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'FAC-05' AND accion = 'CREAR' AND entidad = 'fac.caja_sesion' AND entidad_id = @caja",
            new { caja }));
    }

    // ---------- Esperado ----------

    [Fact]
    public async Task El_esperado_es_apertura_mas_efectivo_vigente_menos_salidas_vigentes()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, serv) = await Caja.SucursalAsync(db);
        var usuario = await Caja.UsuarioAsync(db);
        var caja = await Caja.AbrirAsync(db, suc, usuario, 100m);

        var doc1 = await Caja.EmitirAsync(db, suc, serv, usuario, efectivo: 50m, tarjeta: 30m);
        await Caja.EmitirAsync(db, suc, serv, usuario, efectivo: 20m);
        Assert.Equal(caja, await db.ScalarAsync<int>("SELECT caja_sesion_id FROM fac.documento WHERE documento_id = @doc1", new { doc1 }));
        Assert.Equal(170m, await Caja.EsperadoAsync(db, caja));

        var salida = await Caja.SalidaAsync(db, suc, usuario, 40m);
        Assert.Equal(130m, await Caja.EsperadoAsync(db, caja));

        // Anular un documento de la caja abierta: sin salida, el esperado baja solo
        var r = await Caja.AnularDocumentoAsync(db, suc, doc1, usuario);
        Assert.Equal("CAJA_ABIERTA", r.GetProperty("devolucion").GetProperty("modo").GetString());
        Assert.Equal(80m, await Caja.EsperadoAsync(db, caja));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM fac.caja_salida WHERE tipo = 'DEVOLUCION' AND documento_id = @doc1", new { doc1 }));

        await db.ExecuteAsync(Caja.AnularSalida, new { sucursal = suc, id = salida, motivo = "Se registró dos veces", usuario });
        Assert.Equal(120m, await Caja.EsperadoAsync(db, caja));

        // Las demás formas: sus cobros vigentes (la tarjeta del documento anulado ya no cuenta)
        var formas = (await Caja.DetalleAsync(db, suc, caja, usuario)).GetProperty("formas");
        Assert.Single(formas.EnumerateArray());
        Assert.True(formas[0].GetProperty("esEfectivo").GetBoolean());
    }

    // ---------- Salidas ----------

    [Fact]
    public async Task La_salida_es_del_dueno_en_su_caja_abierta_y_no_deja_el_esperado_en_negativo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, serv) = await Caja.SucursalAsync(db);
        var (otra, _) = await Caja.SucursalAsync(db);
        var usuario = await Caja.UsuarioAsync(db);
        object P(decimal monto, string concepto = "Pago", int? sucursal = null) =>
            new { sucursal = sucursal ?? suc, monto, concepto, categoria = (int?)null, proveedor = (int?)null, numero = (string?)null, usuario };

        Assert.Equal("51642", await Caja.CodigoAsync(db, Caja.Salida, P(10m)));
        var caja = await Caja.AbrirAsync(db, suc, usuario, 50m);
        await Caja.EmitirAsync(db, suc, serv, usuario, efectivo: 25m);

        Assert.Equal("51642", await Caja.CodigoAsync(db, Caja.Salida, P(10m, sucursal: otra)));
        Assert.Equal("51643", await Caja.CodigoAsync(db, Caja.Salida, P(0m)));
        Assert.Equal("51643", await Caja.CodigoAsync(db, Caja.Salida, P(1.001m)));
        Assert.Equal("51644", await Caja.CodigoAsync(db, Caja.Salida, P(10m, "  ")));
        Assert.Equal("51644", await Caja.CodigoAsync(db, Caja.Salida, P(10m, new string('a', 501))));
        Assert.Equal("51645", await Caja.CodigoAsync(db, Caja.Salida, P(75.01m)));
        // Proveedor o número sin categoría: falta la categoría del gasto
        Assert.Equal("51701", await Caja.CodigoAsync(db, Caja.Salida,
            new { sucursal = suc, monto = 5m, concepto = "x", categoria = (int?)null, proveedor = (int?)null, numero = "F-1", usuario }));

        // Justo lo que hay: el esperado queda en 0
        var salida = await Caja.SalidaAsync(db, suc, usuario, 75m, concepto: "  Depósito al banco  ");
        Assert.Equal(0m, await Caja.EsperadoAsync(db, caja));
        Assert.Equal(("SALIDA", "Depósito al banco", "VIGENTE"), await db.QueryFirstOrDefaultAsync<(string, string, string)>(
            "SELECT tipo, concepto, estado FROM fac.caja_salida WHERE caja_salida_id = @salida", new { salida }));
        Assert.Equal("51645", await Caja.CodigoAsync(db, Caja.Salida, P(0.01m)));
    }

    [Fact]
    public async Task La_salida_con_gasto_crea_el_gasto_manual_ligado_que_no_cambia_fecha_ni_monto_ni_se_anula_en_EGR01()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, _) = await Caja.SucursalAsync(db);
        var usuario = await Caja.UsuarioAsync(db);
        var categoria = await EgresosBaseTests.CategoriaAsync(db);
        var sistema = await EgresosBaseTests.CategoriaAsync(db, sistema: true);
        var proveedor = await ComprasBaseTests.ProveedorAsync(db);
        await Caja.AbrirAsync(db, suc, usuario, 500m);

        Assert.Equal("51702", await Caja.CodigoAsync(db, Caja.Salida,
            new { sucursal = suc, monto = 10m, concepto = "x", categoria = sistema, proveedor = (int?)null, numero = (string?)null, usuario }));
        Assert.Equal("51706", await Caja.CodigoAsync(db, Caja.Salida,
            new { sucursal = suc, monto = 10m, concepto = "x", categoria, proveedor = (int?)null, numero = "F-1", usuario }));

        var salida = await Caja.SalidaAsync(db, suc, usuario, 120m, categoria, proveedor, "F-77", "Compra de papelería");
        var e = await db.QueryFirstOrDefaultAsync<(int Id, string Origen, DateTime Fecha, decimal Monto, string Descripcion, string Numero, int Categoria)>(
            "SELECT egreso_id, origen, fecha, monto, descripcion, numero_documento, categoria_gasto_id FROM egr.egreso WHERE caja_salida_id = @salida",
            new { salida });
        Assert.Equal(("MANUAL", 120m, "Compra de papelería", "F-77", categoria), (e.Origen, e.Monto, e.Descripcion, e.Numero, e.Categoria));
        Assert.Equal(await db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()::date"), e.Fecha);

        // EGR-01: la descripción sí cambia; fecha y monto no; tampoco se anula ahí
        const string Editar = "SELECT egr.fn_gasto_editar(@suc, @id, @categoria, @fecha::date, @monto, @proveedor, 'F-77', @descripcion, @usuario, NULL)";
        await db.ExecuteAsync(Editar, new { suc, id = e.Id, categoria, fecha = e.Fecha, monto = 120m, proveedor, descripcion = "Papelería de oficina", usuario });
        Assert.Equal("51731", await Caja.CodigoAsync(db, Editar,
            new { suc, id = e.Id, categoria, fecha = e.Fecha, monto = 100m, proveedor, descripcion = "Papelería de oficina", usuario }));
        Assert.Equal("51732", await Caja.CodigoAsync(db, "SELECT egr.fn_gasto_anular(@suc, @id, 'No', @usuario, NULL)",
            new { suc, id = e.Id, usuario }));
        Assert.Equal("51715", await Caja.CodigoAsync(db, "UPDATE egr.egreso SET monto = 1 WHERE egreso_id = @id", new { id = e.Id }));

        // El listado de EGR-01 lo muestra como de la salida, sin editar fecha y monto
        var fila = await db.QueryFirstOrDefaultAsync<(string Referencia, bool Editable)>(
            "SELECT origen_referencia, editable_fecha_monto FROM egr.fn_egreso_listar(@suc, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 10, @id)",
            new { suc, id = e.Id });
        Assert.Equal(($"Salida de caja N.º {salida}", false), fila);

        // Anular la salida anula su gasto
        await db.ExecuteAsync(Caja.AnularSalida, new { sucursal = suc, id = salida, motivo = "Devolvieron el dinero", usuario });
        Assert.Equal(("ANULADO", "Devolvieron el dinero"), await db.QueryFirstOrDefaultAsync<(string, string)>(
            "SELECT estado, motivo_anulacion FROM egr.egreso WHERE egreso_id = @id", new { id = e.Id }));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'FAC-05' AND accion = 'ANULAR' AND entidad = 'egr.egreso' AND entidad_id = @id",
            new { id = e.Id }));
    }

    [Fact]
    public async Task Anula_la_salida_el_dueno_o_el_administrador_con_la_caja_abierta_y_con_motivo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, _) = await Caja.SucursalAsync(db);
        var (otra, _) = await Caja.SucursalAsync(db);
        var dueno = await Caja.UsuarioAsync(db);
        var otro = await Caja.UsuarioAsync(db);
        var admin = await Caja.AdminAsync(db);
        var caja = await Caja.AbrirAsync(db, suc, dueno, 100m);
        var s1 = await Caja.SalidaAsync(db, suc, dueno, 10m);
        var s2 = await Caja.SalidaAsync(db, suc, dueno, 10m);
        var s3 = await Caja.SalidaAsync(db, suc, dueno, 10m);
        object P(int id, int usuario, string motivo = "Error", int? sucursal = null) => new { sucursal = sucursal ?? suc, id, motivo, usuario };

        Assert.Equal("51646", await Caja.CodigoAsync(db, Caja.AnularSalida, P(s1, dueno, sucursal: otra)));
        Assert.Equal("51649", await Caja.CodigoAsync(db, Caja.AnularSalida, P(s1, otro)));
        Assert.Equal("51648", await Caja.CodigoAsync(db, Caja.AnularSalida, P(s1, dueno, " ")));
        // El administrador no registra salidas en cajas ajenas, pero sí las anula
        Assert.Equal("51642", await Caja.CodigoAsync(db, Caja.Salida,
            new { sucursal = suc, monto = 1m, concepto = "x", categoria = (int?)null, proveedor = (int?)null, numero = (string?)null, usuario = admin }));
        await db.ExecuteAsync(Caja.AnularSalida, P(s1, admin));
        await db.ExecuteAsync(Caja.AnularSalida, P(s2, dueno));
        Assert.Equal("51647", await Caja.CodigoAsync(db, Caja.AnularSalida, P(s2, dueno)));

        await Caja.CerrarAsync(db, suc, caja, dueno, Caja.Contado((await Caja.FormaAsync(db, true), 90m)));
        Assert.Equal("51650", await Caja.CodigoAsync(db, Caja.AnularSalida, P(s3, dueno)));
    }

    // ---------- Cierre ----------

    [Fact]
    public async Task El_cierre_lo_hace_el_dueno_o_el_administrador_con_lo_contado_y_observacion_si_hay_diferencia()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, serv) = await Caja.SucursalAsync(db);
        var (otra, _) = await Caja.SucursalAsync(db);
        var dueno = await Caja.UsuarioAsync(db);
        var otro = await Caja.UsuarioAsync(db);
        var efectivo = await Caja.FormaAsync(db, true);
        var tarjeta = await Caja.FormaAsync(db, false);
        var caja = await Caja.AbrirAsync(db, suc, dueno, 100m);
        await Caja.EmitirAsync(db, suc, serv, dueno, efectivo: 60m, tarjeta: 40m);
        await Caja.SalidaAsync(db, suc, dueno, 10m);
        // Esperado: efectivo 150, tarjeta 40
        object P(int usuario, string contado, string? observacion = null, int? sucursal = null) =>
            new { sucursal = sucursal ?? suc, id = caja, contado, observacion, usuario };

        Assert.Equal("51651", await Caja.CodigoAsync(db, Caja.Cerrar, P(dueno, Caja.Contado((efectivo, 150m), (tarjeta, 40m)), sucursal: otra)));
        Assert.Equal("51652", await Caja.CodigoAsync(db, Caja.Cerrar, P(otro, Caja.Contado((efectivo, 150m), (tarjeta, 40m)))));
        Assert.Equal("51654", await Caja.CodigoAsync(db, Caja.Cerrar, P(dueno, Caja.Contado((efectivo, 150m)))));
        Assert.Equal("51654", await Caja.CodigoAsync(db, Caja.Cerrar, P(dueno, Caja.Contado((efectivo, -1m), (tarjeta, 40m)))));
        Assert.Equal("51654", await Caja.CodigoAsync(db, Caja.Cerrar, P(dueno, Caja.Contado((efectivo, 150m), (efectivo, 150m)))));
        await Fac.FijarParametroAsync(db, "CAJA_OBLIGATORIA", "NO");
        var transferencia = await db.ScalarAsync<int>(
            "SELECT forma_pago_id FROM cat.forma_pago WHERE NOT es_efectivo AND forma_pago_id <> @tarjeta ORDER BY forma_pago_id LIMIT 1", new { tarjeta });
        Assert.Equal("51654", await Caja.CodigoAsync(db, Caja.Cerrar,
            P(dueno, Caja.Contado((efectivo, 150m), (tarjeta, 40m), (transferencia, 0m)))));
        Assert.Equal("51655", await Caja.CodigoAsync(db, Caja.Cerrar, P(dueno, Caja.Contado((efectivo, 145m), (tarjeta, 40m)))));

        await db.ExecuteAsync(Caja.Cerrar, P(dueno, Caja.Contado((efectivo, 145m), (tarjeta, 40m)), "  Faltan 5 de cambio  "));
        var d = await Caja.DetalleAsync(db, suc, caja, dueno);
        Assert.Equal(("CERRADA", "Faltan 5 de cambio"), (d.GetProperty("estado").GetString(), d.GetProperty("observacionCierre").GetString()));
        var formas = d.GetProperty("formas").EnumerateArray().ToDictionary(f => f.GetProperty("formaPagoId").GetInt32());
        Assert.Equal((150m, 145m, -5m), (formas[efectivo].GetProperty("esperado").GetDecimal(),
            formas[efectivo].GetProperty("contado").GetDecimal(), formas[efectivo].GetProperty("diferencia").GetDecimal()));
        Assert.Equal(0m, formas[tarjeta].GetProperty("diferencia").GetDecimal());

        Assert.Equal("51653", await Caja.CodigoAsync(db, Caja.Cerrar, P(dueno, Caja.Contado((efectivo, 145m), (tarjeta, 40m)), "x")));
        // Cerrada: lo nuevo ya no entra en ella
        Assert.Equal("51642", await Caja.CodigoAsync(db, Caja.Salida,
            new { sucursal = suc, monto = 1m, concepto = "x", categoria = (int?)null, proveedor = (int?)null, numero = (string?)null, usuario = dueno }));
        var nuevo = await Caja.EmitirAsync(db, suc, serv, dueno, efectivo: 5m);
        Assert.Null(await db.QueryFirstOrDefaultAsync<int?>("SELECT caja_sesion_id FROM fac.documento WHERE documento_id = @nuevo", new { nuevo }));

        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'FAC-05' AND accion = 'EDITAR' AND entidad_id = @caja AND detalle -> 'despues' ->> 'estado' = 'CERRADA'",
            new { caja }));
    }

    [Fact]
    public async Task El_administrador_cierra_una_caja_ajena_y_sin_diferencia_no_pide_observacion()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, _) = await Caja.SucursalAsync(db);
        var dueno = await Caja.UsuarioAsync(db);
        var admin = await Caja.AdminAsync(db);
        var caja = await Caja.AbrirAsync(db, suc, dueno, 80m);

        await Caja.CerrarAsync(db, suc, caja, admin, Caja.Contado((await Caja.FormaAsync(db, true), 80m)));
        Assert.Equal(("CERRADA", admin, (string?)null), await db.QueryFirstOrDefaultAsync<(string, int, string?)>(
            "SELECT estado, usuario_cierre_id, observacion_cierre FROM fac.caja_sesion WHERE caja_sesion_id = @caja", new { caja }));
        // Ya puede abrir otra
        await Caja.AbrirAsync(db, suc, dueno);
    }

    [Fact]
    public async Task El_cuadre_guardado_no_cambia_si_despues_se_anula_un_documento()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, serv) = await Caja.SucursalAsync(db);
        var dueno = await Caja.UsuarioAsync(db);
        var efectivo = await Caja.FormaAsync(db, true);
        var caja = await Caja.AbrirAsync(db, suc, dueno, 100m);
        var doc = await Caja.EmitirAsync(db, suc, serv, dueno, efectivo: 30m);
        await Caja.CerrarAsync(db, suc, caja, dueno, Caja.Contado((efectivo, 130m)));

        // Se anula después, desde la nueva caja (devuelve el efectivo ahí)
        var nueva = await Caja.AbrirAsync(db, suc, dueno, 50m);
        await Caja.AnularDocumentoAsync(db, suc, doc, dueno);

        var d = await Caja.DetalleAsync(db, suc, caja, dueno);
        Assert.Equal(130m, d.GetProperty("formas")[0].GetProperty("esperado").GetDecimal());
        Assert.Equal(130m, d.GetProperty("efectivo").GetProperty("esperado").GetDecimal());
        Assert.Equal(30m, d.GetProperty("efectivo").GetProperty("cobrado").GetDecimal());
        Assert.Equal("ANULADO", d.GetProperty("documentos")[0].GetProperty("estado").GetString());
        Assert.Equal(20m, await Caja.EsperadoAsync(db, nueva));
    }

    // ---------- Emisión ----------

    [Fact]
    public async Task Con_caja_obligatoria_no_se_emite_sin_caja_ni_con_la_caja_abierta_en_otra_sucursal()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, serv) = await Caja.SucursalAsync(db);
        var (otra, servOtra) = await Caja.SucursalAsync(db);
        var usuario = await Caja.UsuarioAsync(db);
        await Fac.FijarParametroAsync(db, "CAJA_OBLIGATORIA", "SI");

        Assert.Equal("51605", (await Assert.ThrowsAsync<PostgresException>(() => Caja.EmitirAsync(db, suc, serv, usuario, 10m))).SqlState);
        var caja = await Caja.AbrirAsync(db, suc, usuario);
        var doc = await Caja.EmitirAsync(db, suc, serv, usuario, 10m);
        Assert.Equal(caja, await db.ScalarAsync<int>("SELECT caja_sesion_id FROM fac.documento WHERE documento_id = @doc", new { doc }));
        var e = await Assert.ThrowsAsync<PostgresException>(() => Caja.EmitirAsync(db, otra, servOtra, usuario, 10m));
        Assert.Equal("51605", e.SqlState);
        Assert.Contains("está abierta en la sucursal", e.MessageText);
    }

    [Fact]
    public async Task Sin_caja_obligatoria_lo_emitido_en_otra_sucursal_va_sin_caja_y_el_cuadre_lo_advierte()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, _) = await Caja.SucursalAsync(db);
        var (otra, servOtra) = await Caja.SucursalAsync(db);
        var usuario = await Caja.UsuarioAsync(db);
        await Fac.FijarParametroAsync(db, "CAJA_OBLIGATORIA", "NO");
        var caja = await Caja.AbrirAsync(db, suc, usuario);

        var doc = await Caja.EmitirAsync(db, otra, servOtra, usuario, 15m);
        Assert.Null(await db.QueryFirstOrDefaultAsync<int?>("SELECT caja_sesion_id FROM fac.documento WHERE documento_id = @doc", new { doc }));
        // De otro usuario no se advierte
        await Caja.EmitirAsync(db, otra, servOtra, await Caja.UsuarioAsync(db), 7m);

        var sinCaja = (await Caja.DetalleAsync(db, suc, caja, usuario)).GetProperty("sinCaja");
        Assert.Single(sinCaja.EnumerateArray());
        Assert.Equal(doc, sinCaja[0].GetProperty("documentoId").GetInt32());
        Assert.False(string.IsNullOrEmpty(sinCaja[0].GetProperty("sucursal").GetString()));
    }

    // ---------- Devolución al anular ----------

    [Fact]
    public async Task Anular_un_documento_de_su_caja_abierta_que_dejaria_el_esperado_en_negativo_se_rechaza()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, serv) = await Caja.SucursalAsync(db);
        var usuario = await Caja.UsuarioAsync(db);
        var otro = await Caja.UsuarioAsync(db);
        var caja = await Caja.AbrirAsync(db, suc, usuario, 0m);
        var doc = await Caja.EmitirAsync(db, suc, serv, usuario, 50m);
        await Caja.SalidaAsync(db, suc, usuario, 30m);

        // Lo anule quien lo anule: es la caja del documento la que baja
        Assert.Equal("51659", await Caja.CodigoAsync(db, Caja.Anular, new { sucursal = suc, id = doc, motivo = "Error", usuario = otro }));
        var previa = await db.ScalarAsync<string>("SELECT fac.fn_documento_devolucion(@suc, @doc, @usuario)::text", new { suc, doc, usuario });
        Assert.Contains("51659", previa);
        Assert.Equal("VIGENTE", await db.ScalarAsync<string>("SELECT estado FROM fac.documento WHERE documento_id = @doc", new { doc }));
        Assert.Equal(20m, await Caja.EsperadoAsync(db, caja));
    }

    [Fact]
    public async Task Documento_de_una_caja_cerrada_se_devuelve_desde_la_caja_abierta_de_quien_anula()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, serv) = await Caja.SucursalAsync(db);
        var emisor = await Caja.UsuarioAsync(db);
        var anulador = await Caja.UsuarioAsync(db);
        var efectivo = await Caja.FormaAsync(db, true);
        var cajaEmisor = await Caja.AbrirAsync(db, suc, emisor, 0m);
        var doc = await Caja.EmitirAsync(db, suc, serv, emisor, efectivo: 40m, tarjeta: 10m);
        var doc2 = await Caja.EmitirAsync(db, suc, serv, emisor, efectivo: 60m);
        await Caja.CerrarAsync(db, suc, cajaEmisor, emisor,
            Caja.Contado((efectivo, 100m), (await Caja.FormaAsync(db, false), 10m)));

        // Su caja no alcanza: se rechaza
        var cajaAnulador = await Caja.AbrirAsync(db, suc, anulador, 30m);
        Assert.Equal("51658", await Caja.CodigoAsync(db, Caja.Anular, new { sucursal = suc, id = doc, motivo = "Error", usuario = anulador }));

        await Caja.AbrirAsync(db, suc, emisor, 100m);
        var previa = await db.ScalarAsync<string>("SELECT fac.fn_documento_devolucion(@suc, @doc, @emisor)::text", new { suc, doc, emisor });
        Assert.Contains("\"modo\": \"DEVOLUCION\"", previa);
        var r = await Caja.AnularDocumentoAsync(db, suc, doc, emisor);
        var dev = r.GetProperty("devolucion");
        Assert.Equal(("DEVOLUCION", 40m), (dev.GetProperty("modo").GetString(), dev.GetProperty("monto").GetDecimal()));
        var salida = dev.GetProperty("cajaSalidaId").GetInt32();
        Assert.Equal(("DEVOLUCION", 40m, doc, "VIGENTE"), await db.QueryFirstOrDefaultAsync<(string, decimal, int, string)>(
            "SELECT tipo, monto, documento_id, estado FROM fac.caja_salida WHERE caja_salida_id = @salida", new { salida }));
        Assert.Equal(60m, await Caja.EsperadoAsync(db, dev.GetProperty("cajaSesionId").GetInt32()));

        // La devolución no se anula
        Assert.Equal("51661", await Caja.CodigoAsync(db, Caja.AnularSalida, new { sucursal = suc, id = salida, motivo = "x", usuario = emisor }));
        // La caja del anulador no se tocó
        Assert.Equal(30m, await Caja.EsperadoAsync(db, cajaAnulador));
        _ = doc2;
    }

    [Fact]
    public async Task Sin_caja_abierta_quien_anula_con_caja_obligatoria_se_rechaza_y_sin_ella_se_anula_sin_salida()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, serv) = await Caja.SucursalAsync(db);
        var (otra, _) = await Caja.SucursalAsync(db);
        var usuario = await Caja.UsuarioAsync(db);
        await Fac.FijarParametroAsync(db, "CAJA_OBLIGATORIA", "NO");
        var doc = await Caja.EmitirAsync(db, suc, serv, usuario, 25m);
        var doc2 = await Caja.EmitirAsync(db, suc, serv, usuario, 25m);
        // Su caja abierta en otra sucursal no cuenta
        await Caja.AbrirAsync(db, otra, usuario, 500m);

        await Fac.FijarParametroAsync(db, "CAJA_OBLIGATORIA", "SI");
        Assert.Equal("51657", await Caja.CodigoAsync(db, Caja.Anular, new { sucursal = suc, id = doc, motivo = "Error", usuario }));

        await Fac.FijarParametroAsync(db, "CAJA_OBLIGATORIA", "NO");
        var r = await Caja.AnularDocumentoAsync(db, suc, doc, usuario);
        Assert.Equal("SIN_CAJA", r.GetProperty("devolucion").GetProperty("modo").GetString());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("devolucion").GetProperty("cajaSalidaId").ValueKind);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM fac.caja_salida WHERE documento_id = @doc", new { doc }));

        // Sin efectivo: nada que devolver, aunque la caja sea obligatoria
        await Fac.FijarParametroAsync(db, "CAJA_OBLIGATORIA", "SI");
        var (sucT, servT) = await Caja.SucursalAsync(db);
        var conTarjeta = await db.ScalarAsync<int>(Fac.Emitir, await Fac.ParametrosAsync(db, sucT, "FACTURA",
            Fac.Json(Fac.S(servT, 9)), Fac.Pagos((await Caja.FormaAsync(db, false), 9m)), usuario: await AbiertaEnAsync(db, sucT)));
        Assert.Equal("SIN_EFECTIVO", (await Caja.AnularDocumentoAsync(db, sucT, conTarjeta, usuario)).GetProperty("devolucion").GetProperty("modo").GetString());
        _ = doc2;
    }

    /// <summary>Usuario nuevo con su caja abierta en la sucursal (para emitir con la caja obligatoria).</summary>
    private static async Task<int> AbiertaEnAsync(DbPrueba db, int sucursal)
    {
        var u = await Caja.UsuarioAsync(db);
        await Caja.AbrirAsync(db, sucursal, u);
        return u;
    }

    // ---------- Consulta, impresión y protecciones ----------

    [Fact]
    public async Task Cada_uno_ve_sus_cajas_y_el_administrador_todas_las_de_la_sucursal()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, _) = await Caja.SucursalAsync(db);
        var a = await Caja.UsuarioAsync(db);
        var b = await Caja.UsuarioAsync(db);
        var admin = await Caja.AdminAsync(db);
        var cajaA = await Caja.AbrirAsync(db, suc, a);
        var cajaB = await Caja.AbrirAsync(db, suc, b);
        const string Listar = "SELECT caja_sesion_id FROM fac.fn_caja_listar(@suc, @usuario, NULL, NULL, NULL, 100)";

        Assert.Equal(new[] { cajaA }, (await db.QueryAsync<int>(Listar, new { suc, usuario = a })).ToArray());
        Assert.Equal(new[] { cajaB, cajaA }, (await db.QueryAsync<int>(Listar, new { suc, usuario = admin })).ToArray());
        Assert.Equal("51656", await Caja.CodigoAsync(db, "SELECT fac.fn_caja_detalle(@suc, @cajaB, @a)", new { suc, cajaB, a }));
        var d = await Caja.DetalleAsync(db, suc, cajaB, admin);
        Assert.Equal((false, true, false), (d.GetProperty("esPropia").GetBoolean(), d.GetProperty("puedeCerrar").GetBoolean(),
            d.GetProperty("puedeRegistrarSalidas").GetBoolean()));
    }

    [Fact]
    public async Task La_impresion_es_corte_parcial_con_la_caja_abierta_y_queda_en_la_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, serv) = await Caja.SucursalAsync(db);
        var usuario = await Caja.UsuarioAsync(db);
        var caja = await Caja.AbrirAsync(db, suc, usuario, 10m);
        await Caja.EmitirAsync(db, suc, serv, usuario, 5m);
        const string Imprimir = "SELECT fac.fn_caja_imprimir(@suc, @caja, @usuario, NULL)::text";

        var imp = JsonDocument.Parse(await db.ScalarAsync<string>(Imprimir, new { suc, caja, usuario })).RootElement;
        Assert.True(imp.GetProperty("corteParcial").GetBoolean());
        Assert.True(imp.GetProperty("encabezado").TryGetProperty("nombre", out _));
        Assert.Single(imp.GetProperty("caja").GetProperty("documentos").EnumerateArray());

        await Caja.CerrarAsync(db, suc, caja, usuario, Caja.Contado((await Caja.FormaAsync(db, true), 15m)));
        imp = JsonDocument.Parse(await db.ScalarAsync<string>(Imprimir, new { suc, caja, usuario })).RootElement;
        Assert.False(imp.GetProperty("corteParcial").GetBoolean());
        Assert.Equal(2L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'FAC-05' AND accion = 'IMPRIMIR' AND entidad_id = @caja", new { caja }));
    }

    [Fact]
    public async Task Cajas_salidas_y_cuadres_no_se_modifican_ni_se_borran()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, _) = await Caja.SucursalAsync(db);
        var usuario = await Caja.UsuarioAsync(db);
        var caja = await Caja.AbrirAsync(db, suc, usuario, 10m);
        var salida = await Caja.SalidaAsync(db, suc, usuario, 5m);

        Assert.Equal("51660", await Caja.CodigoAsync(db, "UPDATE fac.caja_sesion SET monto_apertura = 0 WHERE caja_sesion_id = @caja", new { caja }));
        Assert.Equal("51660", await Caja.CodigoAsync(db, "DELETE FROM fac.caja_sesion WHERE caja_sesion_id = @caja", new { caja }));
        Assert.Equal("51660", await Caja.CodigoAsync(db, "UPDATE fac.caja_salida SET monto = 1 WHERE caja_salida_id = @salida", new { salida }));
        Assert.Equal("51660", await Caja.CodigoAsync(db, "DELETE FROM fac.caja_salida WHERE caja_salida_id = @salida", new { salida }));

        await Caja.CerrarAsync(db, suc, caja, usuario, Caja.Contado((await Caja.FormaAsync(db, true), 5m)));
        Assert.Equal("51660", await Caja.CodigoAsync(db, "UPDATE fac.caja_cierre_detalle SET contado = 0 WHERE caja_sesion_id = @caja", new { caja }));
        Assert.Equal("51660", await Caja.CodigoAsync(db, "UPDATE fac.caja_sesion SET estado = 'ABIERTA', fecha_cierre = NULL, usuario_cierre_id = NULL WHERE caja_sesion_id = @caja", new { caja }));
    }

    [Fact]
    public async Task No_se_desactiva_una_sucursal_con_una_caja_abierta()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, _) = await Caja.SucursalAsync(db);
        var usuario = await Caja.UsuarioAsync(db);
        var caja = await Caja.AbrirAsync(db, suc, usuario, 0m);
        const string Desactivar = "SELECT cfg.fn_sucursal_cambiar_estado(@suc, false, NULL, NULL)";

        Assert.Equal("51140", await Caja.CodigoAsync(db, Desactivar, new { suc }));
        await Caja.CerrarAsync(db, suc, caja, usuario, Caja.Contado((await Caja.FormaAsync(db, true), 0m)));
        await db.ExecuteAsync(Desactivar, new { suc });
        Assert.False(await db.ScalarAsync<bool>("SELECT activo FROM cfg.sucursal WHERE sucursal_id = @suc", new { suc }));
    }

    [Fact]
    public async Task La_limpieza_de_pruebas_solo_borra_cajas_de_sucursales_de_concurrencia_con_la_variable_de_la_transaccion()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (suc, _) = await Caja.SucursalAsync(db);
        var usuario = await Caja.UsuarioAsync(db);
        var caja = await Caja.AbrirAsync(db, suc, usuario);
        var salida = await Caja.SalidaAsync(db, suc, usuario, 10m);
        const string BorrarSalida = "DELETE FROM fac.caja_salida WHERE caja_salida_id = @salida";
        const string BorrarCaja = "DELETE FROM fac.caja_sesion WHERE caja_sesion_id = @caja";

        // Sin la variable: nada se borra, aunque la sucursal tenga la marca
        await db.ExecuteAsync("UPDATE cfg.sucursal SET nombre = '[CONCURRENCIA] ' || @suc WHERE sucursal_id = @suc", new { suc });
        Assert.Equal("51660", await Caja.CodigoAsync(db, BorrarSalida, new { salida }));
        await db.ExecuteAsync("UPDATE cfg.sucursal SET nombre = 'Sin marca ' || @suc WHERE sucursal_id = @suc", new { suc });

        // Con la variable de la transacción pero sin la marca: tampoco
        await db.ExecuteAsync("SELECT set_config('fac.limpiando_pruebas_concurrencia', 'si', true)");
        Assert.Equal("51660", await Caja.CodigoAsync(db, BorrarSalida, new { salida }));
        Assert.Equal("51660", await Caja.CodigoAsync(db, BorrarCaja, new { caja }));

        // Con las dos: solo se borra; modificar sigue prohibido
        await db.ExecuteAsync("UPDATE cfg.sucursal SET nombre = '[CONCURRENCIA] ' || @suc WHERE sucursal_id = @suc", new { suc });
        Assert.Equal("51660", await Caja.CodigoAsync(db, "UPDATE fac.caja_sesion SET monto_apertura = 0 WHERE caja_sesion_id = @caja", new { caja }));
        Assert.Equal("51660", await Caja.CodigoAsync(db, "UPDATE fac.caja_salida SET monto = 1 WHERE caja_salida_id = @salida", new { salida }));
        Assert.Equal(1, await db.ExecuteAsync(BorrarSalida, new { salida }));
        Assert.Equal(1, await db.ExecuteAsync(BorrarCaja, new { caja }));

        // Ninguna función de la aplicación pone la variable: solo la limpieza de las pruebas (la del cierre de mes, V048,
        // tiene la suya en cfg.fn_cierre_mes_proteger)
        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_proc WHERE prosrc LIKE '%limpiando_pruebas_concurrencia%' AND proname NOT IN ('fn_caja_proteger', 'fn_cierre_mes_proteger')"));
    }
}
