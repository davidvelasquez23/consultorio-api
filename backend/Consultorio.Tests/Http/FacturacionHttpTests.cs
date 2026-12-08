using System.Net;
using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Consultorio.Tests.Integracion;

namespace Consultorio.Tests.Http;

/// <summary>FAC-01 y FAC-02 por HTTP (Fase 6A), con la API dentro de la transacción de la prueba.</summary>
public sealed class FacturacionHttpTests
{
    private const string Contrasena = "Correcta123";

    /// <summary>Usuario con esas acciones de FAC-01, asignado solo a una sucursal de prueba (el login entra en ella).</summary>
    private static async Task<(HttpClient Cliente, string Token, int Sucursal)> EntrarAsync(DbPrueba db, ApiFactory api,
        params string[] acciones)
    {
        var sucursal = await db.CrearSucursalAsync();
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, acciones.Select(a => ("FAC-01", a)).ToArray());
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, Contrasena, rol, debeCambiarContrasena: false, sucursal);
        var cliente = api.CreateClient();
        return (cliente, await cliente.TokenAsync(usuario, Contrasena), sucursal);
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage r)
    {
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return (await r.JsonAsync()).GetProperty("data");
    }

    private static object Documento(string tipo, int formaPago, decimal monto, object[] lineas, bool confirmar = false,
        int? atencionId = null, string cliente = "Consumidor final") =>
        new
        {
            tipo, clienteNombre = cliente, atencionId, lineas,
            pagos = new[] { new { formaPagoId = formaPago, monto } },
            confirmarSinStock = confirmar
        };

    [Fact]
    public async Task Emitir_una_factura_en_la_sucursal_de_la_sesion_y_abrir_su_hoja_con_el_total_en_letras()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, sucursal) = await EntrarAsync(db, api, "VER", "CREAR");
        var ef = await Fac.EfectivoAsync(db);
        var s = await Fac.ServicioAsync(db, 1000m);
        var a = await Fac.ArticuloAsync(db, precio: 200m, impuesto: "ISV15", costo: 50m);
        await Fac.AjusteAsync(db, sucursal, a, 5);
        var p15 = await db.ScalarAsync<decimal>("SELECT porcentaje FROM cat.impuesto WHERE codigo = 'ISV15'");

        // Sin CAI: opciones sin CAI y la factura se rechaza; el recibo no está permitido para este rol
        var opciones = await DataAsync(await cliente.GetConTokenAsync("/api/fac/opciones", token));
        Assert.Equal(JsonValueKind.Null, opciones.GetProperty("cai").ValueKind);
        Assert.False(opciones.GetProperty("puedeRecibo").GetBoolean());
        Assert.False(opciones.GetProperty("puedeSinStock").GetBoolean());
        Assert.True(opciones.GetProperty("formasPago").GetArrayLength() > 0);
        Assert.Equal(3, opciones.GetProperty("impuestos").GetArrayLength());
        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/fac/documentos", token,
            Documento("FACTURA", ef, 1000m, [new { servicioId = s, cantidad = 1 }]));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.StartsWith("Esta sucursal no tiene un CAI activo", (await r.JsonAsync()).GetProperty("message").GetString());

        await Fac.CaiAsync(db, sucursal, inicial: 7, final: 9);
        opciones = await DataAsync(await cliente.GetConTokenAsync("/api/fac/opciones", token));
        var cai = opciones.GetProperty("cai");
        Assert.True(cai.GetProperty("permiteFacturar").GetBoolean());
        Assert.Equal("POR_AGOTARSE", cai.GetProperty("estado").GetString()); // quedan 3 (alerta por omisión: 50)
        Assert.EndsWith("-00000007", cai.GetProperty("proximoNumero").GetString());

        // Búsqueda de ítems con la existencia de la sucursal
        var nombreArticulo = await db.ScalarAsync<string>("SELECT nombre FROM cat.articulo WHERE articulo_id = @a", new { a });
        var items = await DataAsync(await cliente.GetConTokenAsync($"/api/fac/items?texto={Uri.EscapeDataString(nombreArticulo)}", token));
        var item = items.GetProperty("items")[0];
        Assert.Equal(("ARTICULO", a, 5), (item.GetProperty("tipo").GetString(), item.GetProperty("itemId").GetInt32(),
            item.GetProperty("existencia").GetInt32()));

        var total = 1000m + 400m + Math.Round(400m * p15 / 100, 2, MidpointRounding.AwayFromZero);
        r = await cliente.EnviarAsync(HttpMethod.Post, "/api/fac/documentos", token, Documento("FACTURA", ef, total,
            [new { servicioId = s, cantidad = 1 }, new { articuloId = a, cantidad = 2 }, new { articuloId = a, cantidad = 1, noCobrado = true }]));
        var doc = await DataAsync(r);
        var numero = doc.GetProperty("numeroDocumento").GetString()!;
        Assert.EndsWith("-001-01-00000007", numero);
        Assert.Equal($"Factura {numero} emitida.", (await r.JsonAsync()).GetProperty("message").GetString());
        Assert.Equal(total, doc.GetProperty("total").GetDecimal());
        Assert.NotEqual(JsonValueKind.Null, doc.GetProperty("egresoId").ValueKind);
        var id = doc.GetProperty("documentoId").GetInt32();
        Assert.Equal(sucursal, await db.ScalarAsync<int>("SELECT sucursal_id FROM fac.documento WHERE documento_id = @id", new { id }));
        Assert.Equal(2, await Fac.ExistenciaAsync(db, sucursal, a));

        var hoja = await DataAsync(await cliente.GetConTokenAsync($"/api/fac/documentos/{id}/hoja", token));
        Assert.Equal(numero, hoja.GetProperty("documento").GetProperty("numero").GetString());
        Assert.Equal(NumeroALetrasEsperado(total), hoja.GetProperty("totales").GetProperty("totalEnLetras").GetString());
        Assert.Equal(3, hoja.GetProperty("lineas").GetArrayLength());
        Assert.True(hoja.GetProperty("lineas")[2].GetProperty("noCobrado").GetBoolean());

        // La hoja de un documento que no existe (o de otro usuario) no se entrega
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetConTokenAsync("/api/fac/documentos/2147483647/hoja", token)).StatusCode);
    }

    private static string NumeroALetrasEsperado(decimal total) => Consultorio.Api.Services.NumeroALetras.Lempiras(total);

    [Fact]
    public async Task Sin_existencia_responde_409_y_al_confirmar_exige_SIN_STOCK()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        await Fac.FijarParametroAsync(db, "FACTURAR_SIN_STOCK", "ADVERTIR");
        var (cliente, token, sucursal) = await EntrarAsync(db, api, "VER", "CREAR", "RECIBO");
        var ef = await Fac.EfectivoAsync(db);
        var a = await Fac.ArticuloAsync(db, precio: 10m, impuesto: "EXENTO");
        object[] lineas = [new { articuloId = a, cantidad = 2 }];

        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/fac/documentos", token, Documento("RECIBO", ef, 20m, lineas));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var cuerpo = await r.JsonAsync();
        Assert.Equal("SIN_STOCK", cuerpo.GetProperty("data").GetProperty("confirmacion").GetString());
        Assert.Equal("51625", cuerpo.GetProperty("data").GetProperty("codigo").GetString());

        // Confirma sin el permiso SIN_STOCK: 403 (lo decide la base)
        r = await cliente.EnviarAsync(HttpMethod.Post, "/api/fac/documentos", token, Documento("RECIBO", ef, 20m, lineas, confirmar: true));
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);

        var (cliente2, token2, sucursal2) = await EntrarAsync(db, api, "VER", "CREAR", "RECIBO", "SIN_STOCK");
        Assert.True((await DataAsync(await cliente2.GetConTokenAsync("/api/fac/opciones", token2))).GetProperty("puedeSinStock").GetBoolean());
        var doc = await DataAsync(await cliente2.EnviarAsync(HttpMethod.Post, "/api/fac/documentos", token2,
            Documento("RECIBO", ef, 20m, lineas, confirmar: true)));
        Assert.True(doc.GetProperty("sinStock").GetBoolean());
        Assert.StartsWith("RI-", doc.GetProperty("numeroDocumento").GetString());
        Assert.Equal(-2, await Fac.ExistenciaAsync(db, sucursal2, a));
        Assert.Equal(0, await Fac.ExistenciaAsync(db, sucursal, a));

        // Con BLOQUEAR: 422 aunque se confirme
        await Fac.FijarParametroAsync(db, "FACTURAR_SIN_STOCK", "BLOQUEAR");
        r = await cliente2.EnviarAsync(HttpMethod.Post, "/api/fac/documentos", token2, Documento("RECIBO", ef, 20m, lineas, confirmar: true));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
    }

    [Fact]
    public async Task Permisos_validaciones_y_facturar_desde_una_atencion()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, sucursal) = await EntrarAsync(db, api, "VER", "CREAR");
        var ef = await Fac.EfectivoAsync(db);
        var s = await Fac.ServicioAsync(db, 10m);
        object[] lineas = [new { servicioId = s, cantidad = 1 }];

        // El recibo requiere RECIBO (la base lo valida): 403
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.EnviarAsync(HttpMethod.Post, "/api/fac/documentos", token,
            Documento("RECIBO", ef, 10m, lineas))).StatusCode);

        // Validación del modelo (sin llegar a la base)
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.EnviarAsync(HttpMethod.Post, "/api/fac/documentos", token,
            new { tipo = "FACTURA", clienteNombre = "X", clienteRtn = "123", lineas, pagos = new[] { new { formaPagoId = ef, monto = 10m } } }))
            .StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.EnviarAsync(HttpMethod.Post, "/api/fac/documentos", token,
            Documento("FACTURA", ef, 10m, lineas, cliente: new string('x', 151)))).StatusCode);

        // Desde una atención: paciente y médico de la atención, sin contenido clínico
        var paciente = await db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo, rtn) VALUES ('[PRUEBA] Ana', 'Fac', DATE '1990-01-01', 'F', '08011990123456') RETURNING paciente_id");
        var medico = await db.ScalarAsync<int>("INSERT INTO cat.medico (nombre) VALUES ('[PRUEBA] Médico Fac') RETURNING medico_id");
        var atencion = await db.ScalarAsync<int>(
            "SELECT cli.fn_atencion_crear(@sucursal, @paciente, @medico, NULL, 'Motivo reservado', NULL, NULL, 'Diagnóstico reservado', NULL, (SELECT usuario_id FROM seg.usuario WHERE nombre_usuario = 'admin'), NULL)",
            new { sucursal, paciente, medico });
        var r = await cliente.GetConTokenAsync($"/api/fac/atenciones/{atencion}", token);
        var at = await DataAsync(r);
        Assert.Equal((paciente, medico, "08011990123456"), (at.GetProperty("pacienteId").GetInt32(), at.GetProperty("medicoId").GetInt32(),
            at.GetProperty("pacienteRtn").GetString()));
        var texto = await r.Content.ReadAsStringAsync();
        Assert.DoesNotContain("reservado", texto);
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetConTokenAsync("/api/fac/atenciones/2147483647", token)).StatusCode);

        var pacientes = await DataAsync(await cliente.GetConTokenAsync("/api/fac/pacientes?texto=Ana%20Fac", token));
        Assert.Contains(pacientes.GetProperty("items").EnumerateArray(), p => p.GetProperty("pacienteId").GetInt32() == paciente);

        await Fac.CaiAsync(db, sucursal);
        var doc = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/fac/documentos", token,
            Documento("FACTURA", ef, 10m, lineas, atencionId: atencion, cliente: "Ana Fac")));
        var id = doc.GetProperty("documentoId").GetInt32();
        Assert.Equal((paciente, medico, atencion), await db.QueryFirstOrDefaultAsync<(int, int, int)>(
            "SELECT paciente_id, medico_id, atencion_id FROM fac.documento WHERE documento_id = @id", new { id }));

        // Solo VER: no emite ni abre hojas; sin FAC-01 no ve nada
        var (soloVer, tokenVer, _) = await EntrarAsync(db, api, "VER");
        Assert.Equal(HttpStatusCode.OK, (await soloVer.GetConTokenAsync("/api/fac/opciones", tokenVer)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.EnviarAsync(HttpMethod.Post, "/api/fac/documentos", tokenVer,
            Documento("FACTURA", ef, 10m, lineas))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.GetConTokenAsync($"/api/fac/documentos/{id}/hoja", tokenVer)).StatusCode);

        var rolSin = await db.CrearRolAsync();
        await db.DarPermisosAsync(rolSin, ("INV-01", "VER"));
        var usuarioSin = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuarioSin, Contrasena, rolSin, debeCambiarContrasena: false, sucursal);
        var sinFac = api.CreateClient();
        var tokenSin = await sinFac.TokenAsync(usuarioSin, Contrasena);
        foreach (var url in new[] { "/api/fac/opciones", "/api/fac/items", "/api/fac/pacientes", $"/api/fac/atenciones/{atencion}" })
            Assert.Equal(HttpStatusCode.Forbidden, (await sinFac.GetConTokenAsync(url, tokenSin)).StatusCode);
    }
}
