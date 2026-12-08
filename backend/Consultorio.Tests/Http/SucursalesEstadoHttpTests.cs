using System.Net;
using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Consultorio.Tests.Integracion;

namespace Consultorio.Tests.Http;

/// <summary>
/// Fase 4C por HTTP: CFG-06 crea, edita y desactiva una sucursal. Desactivar toma el candado global de
/// cfg.fn_sucursal_cambiar_estado, por eso corre sin paralelismo (<see cref="ColeccionSucursalesConcurrencia"/>).
/// </summary>
[Collection(ColeccionSucursalesConcurrencia.Nombre)]
public sealed class SucursalesEstadoHttpTests
{
    private const string Contrasena = "Correcta123";

    private static async Task<JsonElement> DataAsync(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.JsonAsync()).GetProperty("data");
    }

    [Fact]
    public async Task CFG_06_crea_edita_y_desactiva_con_sus_permisos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var admin = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(admin, Contrasena, await db.RolAdministradorAsync(), false);
        var cliente = api.CreateClient();
        var token = await cliente.TokenAsync(admin, Contrasena);
        var est = await db.ScalarAsync<string>(
            """
            SELECT e FROM (SELECT '6' || lpad(n::text, 2, '0') AS e FROM generate_series(0, 99) n) x
            WHERE NOT EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.establecimiento = x.e) LIMIT 1
            """);
        var codigo = "H" + Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();

        var creada = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/cfg/sucursales", token,
            new { codigo = codigo.ToLowerInvariant(), nombre = "[PRUEBA] " + codigo, direccion = "Col. Centro", establecimiento = est }));
        var id = creada.GetProperty("sucursalId").GetInt32();
        Assert.Equal(codigo, creada.GetProperty("codigo").GetString());
        Assert.False(creada.GetProperty("tieneCai").GetBoolean());

        var editada = await DataAsync(await cliente.EnviarAsync(HttpMethod.Put, $"/api/cfg/sucursales/{id}", token,
            new { codigo, nombre = "[PRUEBA] " + codigo + " Norte", telefono = "2222-1111", establecimiento = est }));
        Assert.Equal("2222-1111", editada.GetProperty("telefono").GetString());

        var inactiva = await DataAsync(await cliente.EnviarAsync(HttpMethod.Put, $"/api/cfg/sucursales/{id}/estado", token, new { activo = false }));
        Assert.False(inactiva.GetProperty("activo").GetBoolean());

        var listado = await DataAsync(await cliente.GetConTokenAsync($"/api/cfg/sucursales?texto={codigo}", token));
        Assert.Equal(1, listado.GetProperty("totalFilas").GetInt32());

        // Duplicado: 422 con el mensaje de la base; formato: 400
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cliente.EnviarAsync(HttpMethod.Post, "/api/cfg/sucursales", token,
            new { codigo, nombre = "Otra", establecimiento = "699" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.EnviarAsync(HttpMethod.Post, "/api/cfg/sucursales", token,
            new { codigo = "X", nombre = "Otra", establecimiento = "1" })).StatusCode);

        // Sin permiso de CFG-06: 403
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, ("CFG-01", "VER"));
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, Contrasena, rol, false);
        var tokenSinPermiso = await cliente.TokenAsync(usuario, Contrasena);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetConTokenAsync("/api/cfg/sucursales", tokenSinPermiso)).StatusCode);
    }
}
