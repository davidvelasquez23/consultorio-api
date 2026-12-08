using System.Net;
using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Consultorio.Tests.Integracion;

namespace Consultorio.Tests.Http;

/// <summary>INV-02 Compras por HTTP (Fase 5B), con la API dentro de la transacción de la prueba.</summary>
public sealed class ComprasHttpTests
{
    private const string Contrasena = "Correcta123";

    private static readonly (string, string)[] Todos = [("INV-02", "VER"), ("INV-02", "CREAR"), ("INV-02", "ANULAR")];

    /// <summary>Usuario con esos permisos, asignado solo a una sucursal de prueba (el login entra en ella).</summary>
    private static async Task<(HttpClient Cliente, string Token, int Sucursal)> EntrarAsync(DbPrueba db, ApiFactory api,
        params (string, string)[] permisos)
    {
        var sucursal = await db.CrearSucursalAsync();
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, permisos);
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

    private static Task<string> HoyAsync(DbPrueba db) => db.ScalarAsync<string>("SELECT to_char(cfg.fn_ahora(), 'YYYY-MM-DD')");

    [Fact]
    public async Task Registrar_consultar_y_anular_una_compra_en_la_sucursal_de_la_sesion()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, sucursal) = await EntrarAsync(db, api, Todos);
        var prov = await ComprasBaseTests.ProveedorAsync(db);
        var provNombre = await db.ScalarAsync<string>("SELECT nombre FROM cat.proveedor WHERE proveedor_id = @prov", new { prov });
        var a = await InventarioBaseTests.ArticuloAsync(db, costo: 5m);
        var hoy = await HoyAsync(db);

        // Proveedores activos y artículos para el formulario
        var proveedores = await DataAsync(await cliente.GetConTokenAsync(
            $"/api/inv/compras/proveedores?texto={Uri.EscapeDataString(provNombre)}", token));
        Assert.Equal(prov, proveedores.GetProperty("items")[0].GetProperty("proveedorId").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/inv/articulos", token)).StatusCode);

        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/inv/compras", token, new
        {
            proveedorId = prov,
            numeroFactura = "000-001-01-00000077",
            fecha = hoy,
            lineas = new[] { new { articuloId = a, cantidad = 4, total = 46.00m } }
        });
        var compra = await DataAsync(r);
        Assert.StartsWith("Compra registrada", (await r.JsonAsync()).GetProperty("message").GetString());
        Assert.Equal(46m, compra.GetProperty("total").GetDecimal());
        Assert.Equal(hoy, compra.GetProperty("fecha").GetString());
        Assert.Equal("VIGENTE", compra.GetProperty("egresoEstado").GetString());
        var linea = compra.GetProperty("detalle")[0];
        Assert.Equal(11.5m, linea.GetProperty("costoUnitario").GetDecimal());
        Assert.Equal(11.5m, linea.GetProperty("costoPromedioNuevo").GetDecimal()); // sin existencia: el costo de la compra
        Assert.Equal(4, linea.GetProperty("existenciaResultante").GetInt32());
        var compraId = compra.GetProperty("compraId").GetInt32();

        // Quedó en la sucursal de la sesión (el cliente no la envía)
        Assert.Equal(sucursal, await db.ScalarAsync<int>("SELECT sucursal_id FROM inv.compra WHERE compra_id = @compraId", new { compraId }));

        var listado = await DataAsync(await cliente.GetConTokenAsync($"/api/inv/compras?proveedorId={prov}&estado=vigente", token));
        Assert.Equal(1, listado.GetProperty("totalFilas").GetInt32());
        Assert.True(!listado.GetProperty("items")[0].TryGetProperty("detalle", out var d) || d.ValueKind == JsonValueKind.Null);

        var anulada = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/inv/compras/{compraId}/anular", token,
            new { motivo = "Se registró en la sucursal equivocada" }));
        Assert.Equal("ANULADA", anulada.GetProperty("estado").GetString());
        Assert.Equal("ANULADO", anulada.GetProperty("egresoEstado").GetString());
        Assert.Equal("Se registró en la sucursal equivocada", anulada.GetProperty("motivoAnulacion").GetString());

        var detalle = await DataAsync(await cliente.GetConTokenAsync($"/api/inv/compras/{compraId}", token));
        Assert.Equal("ANULADA", detalle.GetProperty("estado").GetString());
    }

    [Fact]
    public async Task Errores_de_negocio_y_filtros_no_validos_se_responden_sin_detalles_de_la_base()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await EntrarAsync(db, api, Todos);
        var prov = await ComprasBaseTests.ProveedorAsync(db);
        var a = await InventarioBaseTests.ArticuloAsync(db);
        var hoy = await HoyAsync(db);
        object Compra(string factura, string fecha) =>
            new { proveedorId = prov, numeroFactura = factura, fecha, lineas = new[] { new { articuloId = a, cantidad = 1, total = 1m } } };

        await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/inv/compras", token, Compra("F-1", hoy)));

        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/inv/compras", token, Compra("f-1", hoy));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.StartsWith("Ya hay una compra vigente de", (await r.JsonAsync()).GetProperty("message").GetString());

        var futura = DateOnly.Parse(hoy).AddDays(1).ToString("yyyy-MM-dd");
        r = await cliente.EnviarAsync(HttpMethod.Post, "/api/inv/compras", token, Compra("F-2", futura));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("La fecha de la factura no puede ser futura.", (await r.JsonAsync()).GetProperty("message").GetString());

        // Validación del modelo (sin llegar a la base)
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.EnviarAsync(HttpMethod.Post, "/api/inv/compras", token,
            new { proveedorId = prov, numeroFactura = new string('9', 31), fecha = hoy, lineas = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.EnviarAsync(HttpMethod.Post, "/api/inv/compras/1/anular", token,
            new { motivo = "" })).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await cliente.EnviarAsync(HttpMethod.Post, "/api/inv/compras/2147483647/anular", token,
            new { motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetConTokenAsync("/api/inv/compras/2147483647", token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetConTokenAsync("/api/inv/compras?estado=BORRADA", token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await cliente.GetConTokenAsync("/api/inv/compras?desde=2026-12-10&hasta=2026-12-01", token)).StatusCode);
    }

    [Fact]
    public async Task Crear_y_anular_exigen_su_permiso()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await EntrarAsync(db, api, ("INV-02", "VER"));
        var prov = await ComprasBaseTests.ProveedorAsync(db);
        var a = await InventarioBaseTests.ArticuloAsync(db);

        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/inv/compras", token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/inv/compras/proveedores", token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/inv/articulos", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.EnviarAsync(HttpMethod.Post, "/api/inv/compras", token,
            new { proveedorId = prov, numeroFactura = "F", fecha = await HoyAsync(db), lineas = new[] { new { articuloId = a, cantidad = 1, total = 1m } } }))
            .StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.EnviarAsync(HttpMethod.Post, "/api/inv/compras/1/anular", token,
            new { motivo = "x" })).StatusCode);

        // Sin INV-02 no se ve nada de compras
        var (otro, tokenOtro, _) = await EntrarAsync(db, api, ("INV-01", "VER"));
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetConTokenAsync("/api/inv/compras", tokenOtro)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetConTokenAsync("/api/inv/compras/proveedores", tokenOtro)).StatusCode);
    }
}
