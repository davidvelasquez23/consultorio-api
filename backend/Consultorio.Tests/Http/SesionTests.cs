using System.Net;
using Consultorio.Api.Auth;
using Consultorio.Tests.Infraestructura;

namespace Consultorio.Tests.Http;

/// <summary>Regla: el token lleva VersionSesion; en cada petición se verifica usuario y rol activos.</summary>
public sealed class SesionTests
{
    private const string Contrasena = "Correcta123";

    private static async Task<(DbPrueba Db, ApiFactory Api, HttpClient Cliente, int UsuarioId, int RolId, string Token)> PrepararAsync()
    {
        var db = await DbPrueba.AbrirAsync();
        var rolId = await db.CrearRolAsync();
        var usuario = DbPrueba.NombreUnico();
        var usuarioId = await db.CrearUsuarioAsync(usuario, Contrasena, rolId);
        var api = new ApiFactory(db);
        var cliente = api.CreateClient();
        var token = await cliente.TokenAsync(usuario, Contrasena);
        return (db, api, cliente, usuarioId, rolId, token);
    }

    [Fact]
    public async Task Token_vigente_da_acceso_a_yo()
    {
        var (db, api, cliente, usuarioId, _, token) = await PrepararAsync();
        await using var _db = db;
        await using var _api = api;

        var r = await cliente.GetConTokenAsync("/api/auth/yo", token);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(usuarioId, (await r.JsonAsync()).GetProperty("data").GetProperty("usuarioId").GetInt32());
    }

    [Fact]
    public async Task Sin_token_da_401_con_la_respuesta_uniforme()
    {
        await using var api = new ApiFactory();

        var r = await api.CreateClient().GetAsync("/api/auth/yo");

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        var j = await r.JsonAsync();
        Assert.False(j.GetProperty("success").GetBoolean());
        Assert.Equal(Seguridad.MsgSesionInvalida, j.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Token_con_version_de_sesion_vieja_da_401()
    {
        var (db, api, cliente, usuarioId, _, token) = await PrepararAsync();
        await using var _db = db;
        await using var _api = api;

        await db.ExecuteAsync("UPDATE seg.usuario SET version_sesion = version_sesion + 1 WHERE usuario_id = @usuarioId", new { usuarioId });

        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetConTokenAsync("/api/auth/yo", token)).StatusCode);
    }

    [Fact]
    public async Task Usuario_desactivado_da_401()
    {
        var (db, api, cliente, usuarioId, _, token) = await PrepararAsync();
        await using var _db = db;
        await using var _api = api;

        await db.ExecuteAsync("UPDATE seg.usuario SET activo = false WHERE usuario_id = @usuarioId", new { usuarioId });

        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetConTokenAsync("/api/auth/yo", token)).StatusCode);
    }

    [Fact]
    public async Task Rol_desactivado_da_401()
    {
        var (db, api, cliente, _, rolId, token) = await PrepararAsync();
        await using var _db = db;
        await using var _api = api;

        await db.ExecuteAsync("UPDATE seg.rol SET activo = false WHERE rol_id = @rolId", new { rolId });

        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetConTokenAsync("/api/auth/yo", token)).StatusCode);
    }

    [Fact]
    public async Task Token_firmado_con_otra_clave_da_401()
    {
        var (db, api, cliente, _, _, token) = await PrepararAsync();
        await using var _db = db;
        await using var _api = api;
        var partes = token.Split('.');
        var alterado = $"{partes[0]}.{partes[1]}.{new string('A', partes[2].Length)}";

        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetConTokenAsync("/api/auth/yo", alterado)).StatusCode);
    }
}
