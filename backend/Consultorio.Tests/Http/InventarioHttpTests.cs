using System.Net;
using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Consultorio.Tests.Integracion;

namespace Consultorio.Tests.Http;

/// <summary>INV-01, INV-03, INV-04 e INV-05 por HTTP (Fase 5A), con la API dentro de la transacción de la prueba.</summary>
public sealed class InventarioHttpTests
{
    private const string Contrasena = "Correcta123";

    private static readonly (string, string)[] Todos =
    [
        ("INV-01", "VER"), ("INV-03", "VER"), ("INV-03", "CREAR"), ("INV-03", "IMPRIMIR"),
        ("INV-04", "VER"), ("INV-04", "IMPRIMIR"), ("INV-05", "VER")
    ];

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

    [Fact]
    public async Task Ajuste_existencias_alertas_y_kardex_en_la_sucursal_de_la_sesion()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, sucursal) = await EntrarAsync(db, api, Todos);
        var marca = "[PRUEBA] " + DbPrueba.NombreUnico("inv");
        var a = await InventarioBaseTests.ArticuloAsync(db, costo: 5m, minima: 10, nombre: marca + " A");

        var opciones = await DataAsync(await cliente.GetConTokenAsync("/api/inv/opciones", token));
        Assert.Equal(["INVENTARIO_INICIAL", "CONTEO_FISICO", "MERMA_VENCIMIENTO", "MOVIMIENTO_SUCURSALES", "OTRO"],
            opciones.GetProperty("motivos").EnumerateArray().Select(m => m.GetProperty("codigo").GetString()).ToArray());

        // La búsqueda para una línea de ajuste trae la existencia de la sucursal
        var buscados = await DataAsync(await cliente.GetConTokenAsync($"/api/inv/articulos?texto={Uri.EscapeDataString(marca)}", token));
        Assert.Equal(0, buscados.GetProperty("items")[0].GetProperty("existencia").GetInt32());

        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/inv/ajustes", token, new
        {
            motivo = "INVENTARIO_INICIAL",
            observacion = "Carga inicial",
            lineas = new[] { new { articuloId = a, cantidad = 6 } }
        });
        var ajuste = await DataAsync(r);
        Assert.StartsWith("Ajuste N.º ", (await r.JsonAsync()).GetProperty("message").GetString());
        Assert.Equal(30m, ajuste.GetProperty("valor").GetDecimal());
        Assert.Equal(6, ajuste.GetProperty("detalle")[0].GetProperty("existenciaResultante").GetInt32());
        var ajusteId = ajuste.GetProperty("ajusteId").GetInt32();

        // Quedó en la sucursal de la sesión (el cliente no la envía)
        Assert.Equal(sucursal, await db.ScalarAsync<int>("SELECT sucursal_id FROM inv.ajuste WHERE ajuste_id = @ajusteId", new { ajusteId }));

        var existencias = await DataAsync(await cliente.GetConTokenAsync(
            $"/api/inv/existencias?texto={Uri.EscapeDataString(marca)}&estado=bajo_minimo", token));
        Assert.Equal(1, existencias.GetProperty("totalFilas").GetInt32());
        Assert.Equal(6, existencias.GetProperty("items")[0].GetProperty("existencia").GetInt32());

        var alertas = await DataAsync(await cliente.GetConTokenAsync($"/api/inv/alertas?texto={Uri.EscapeDataString(marca)}", token));
        Assert.Equal("BAJO_MINIMO", alertas.GetProperty("items")[0].GetProperty("estado").GetString());

        var listado = await DataAsync(await cliente.GetConTokenAsync("/api/inv/ajustes?motivo=INVENTARIO_INICIAL", token));
        Assert.Equal(ajusteId, listado.GetProperty("items")[0].GetProperty("ajusteId").GetInt32());

        var kardex = await DataAsync(await cliente.GetConTokenAsync($"/api/inv/kardex?articuloId={a}", token));
        Assert.Equal(0, kardex.GetProperty("saldoInicial").GetInt32());
        var mov = kardex.GetProperty("movimientos").GetProperty("items")[0];
        Assert.Equal(6, mov.GetProperty("entrada").GetInt32());
        Assert.Equal(6, mov.GetProperty("existencia").GetInt32());

        var impresion = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/inv/ajustes/{ajusteId}/impresion", token));
        Assert.Equal("Carga inicial", impresion.GetProperty("ajuste").GetProperty("observacion").GetString());
        var kardexImpreso = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/inv/kardex/impresion", token,
            new { articuloId = a }));
        Assert.Equal(6, kardexImpreso.GetProperty("saldoFinal").GetInt32());
    }

    [Fact]
    public async Task Errores_de_negocio_y_filtros_no_validos_se_responden_sin_detalles_de_la_base()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await EntrarAsync(db, api, Todos);
        var a = await InventarioBaseTests.ArticuloAsync(db);

        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/inv/ajustes", token, new
        {
            motivo = "MERMA_VENCIMIENTO",
            lineas = new[] { new { articuloId = a, cantidad = -1 } }
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.StartsWith("No hay existencia suficiente", (await r.JsonAsync()).GetProperty("message").GetString());

        Assert.Equal(HttpStatusCode.BadRequest,
            (await cliente.GetConTokenAsync("/api/inv/existencias?estado=VENCIDO", token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await cliente.GetConTokenAsync($"/api/inv/kardex?articuloId={a}&desde=2026-12-10&hasta=2026-12-01", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await cliente.GetConTokenAsync("/api/inv/kardex?articuloId=2147483647", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await cliente.GetConTokenAsync("/api/inv/ajustes/2147483647", token)).StatusCode);
    }

    [Fact]
    public async Task Cada_pantalla_exige_su_permiso()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await EntrarAsync(db, api, ("INV-01", "VER"), ("INV-03", "VER"));
        var a = await InventarioBaseTests.ArticuloAsync(db);

        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/inv/existencias", token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/inv/ajustes", token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/inv/opciones", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.EnviarAsync(HttpMethod.Post, "/api/inv/ajustes", token,
            new { motivo = "OTRO", lineas = new[] { new { articuloId = a, cantidad = 1 } } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await cliente.EnviarAsync(HttpMethod.Post, "/api/inv/ajustes/1/impresion", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetConTokenAsync($"/api/inv/kardex?articuloId={a}", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetConTokenAsync("/api/inv/alertas", token)).StatusCode);
    }
}
