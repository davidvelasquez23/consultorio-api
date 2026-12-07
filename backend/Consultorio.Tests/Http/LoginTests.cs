using System.Net;
using Consultorio.Api.Services;
using Consultorio.Tests.Infraestructura;

namespace Consultorio.Tests.Http;

/// <summary>SEG-01 por HTTP, con la API dentro de la transacción de la prueba.</summary>
public sealed class LoginTests
{
    private const string Contrasena = "Correcta123";

    [Fact]
    public async Task Usuario_inexistente_y_contrasena_erronea_dan_el_mismo_mensaje_y_codigo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, Contrasena);
        await using var api = new ApiFactory(db);
        var cliente = api.CreateClient();

        var noExiste = await cliente.LoginAsync(DbPrueba.NombreUnico("noexiste"), Contrasena);
        var erronea = await cliente.LoginAsync(usuario, "Incorrecta1");

        Assert.Equal(HttpStatusCode.Unauthorized, noExiste.StatusCode);
        Assert.Equal(noExiste.StatusCode, erronea.StatusCode);
        var j1 = await noExiste.JsonAsync();
        var j2 = await erronea.JsonAsync();
        Assert.Equal(AuthService.MsgCredencialesInvalidas, j1.GetProperty("message").GetString());
        Assert.Equal(j1.GetProperty("message").GetString(), j2.GetProperty("message").GetString());
        Assert.False(j2.GetProperty("success").GetBoolean());
    }

    [Fact]
    public async Task Cinco_fallos_bloquean_con_423_y_vencido_el_bloqueo_vuelve_a_entrar()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var usuario = DbPrueba.NombreUnico();
        var usuarioId = await db.CrearUsuarioAsync(usuario, Contrasena);
        await using var api = new ApiFactory(db);
        var cliente = api.CreateClient();

        for (var i = 1; i <= 4; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.LoginAsync(usuario, "Incorrecta1")).StatusCode);

        var quinto = await cliente.LoginAsync(usuario, "Incorrecta1");
        Assert.Equal(HttpStatusCode.Locked, quinto.StatusCode);
        Assert.Contains("bloqueada", (await quinto.JsonAsync()).GetProperty("message").GetString());

        // Bloqueada: ni con la contraseña correcta
        Assert.Equal(HttpStatusCode.Locked, (await cliente.LoginAsync(usuario, Contrasena)).StatusCode);

        // Pasados los 15 minutos (se simula moviendo el bloqueo al pasado)
        await db.ExecuteAsync(
            "UPDATE seg.usuario SET bloqueado_hasta = cfg.fn_ahora() - interval '1 second' WHERE usuario_id = @usuarioId",
            new { usuarioId });
        Assert.Equal(HttpStatusCode.OK, (await cliente.LoginAsync(usuario, Contrasena)).StatusCode);
        Assert.Equal(0, await db.ScalarAsync<int>(
            "SELECT intentos_fallidos FROM seg.usuario WHERE usuario_id = @usuarioId", new { usuarioId }));
    }

    [Fact]
    public async Task Login_exitoso_reinicia_el_contador_de_fallos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var usuario = DbPrueba.NombreUnico();
        var usuarioId = await db.CrearUsuarioAsync(usuario, Contrasena);
        await using var api = new ApiFactory(db);
        var cliente = api.CreateClient();

        await cliente.LoginAsync(usuario, "Incorrecta1");
        await cliente.LoginAsync(usuario, "Incorrecta1");
        Assert.Equal(2, await db.ScalarAsync<int>(
            "SELECT intentos_fallidos FROM seg.usuario WHERE usuario_id = @usuarioId", new { usuarioId }));

        Assert.Equal(HttpStatusCode.OK, (await cliente.LoginAsync(usuario, Contrasena)).StatusCode);
        Assert.Equal(0, await db.ScalarAsync<int>(
            "SELECT intentos_fallidos FROM seg.usuario WHERE usuario_id = @usuarioId", new { usuarioId }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task El_login_informa_si_debe_cambiar_la_contrasena(bool debeCambiar)
    {
        await using var db = await DbPrueba.AbrirAsync();
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, Contrasena, debeCambiarContrasena: debeCambiar);
        await using var api = new ApiFactory(db);

        var r = await api.CreateClient().LoginAsync(usuario, Contrasena);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var data = (await r.JsonAsync()).GetProperty("data");
        Assert.False(string.IsNullOrEmpty(data.GetProperty("token").GetString()));
        Assert.Equal(debeCambiar, data.GetProperty("usuario").GetProperty("debeCambiarContrasena").GetBoolean());
    }

    [Fact]
    public async Task El_login_queda_en_la_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var usuario = DbPrueba.NombreUnico();
        var usuarioId = await db.CrearUsuarioAsync(usuario, Contrasena);
        await using var api = new ApiFactory(db);
        var cliente = api.CreateClient();

        await cliente.LoginAsync(usuario, "Incorrecta1");
        await cliente.LoginAsync(usuario, Contrasena);

        var acciones = await db.QueryAsync<string>(
            "SELECT accion FROM seg.bitacora WHERE usuario_id = @usuarioId ORDER BY bitacora_id", new { usuarioId });
        Assert.Equal(["LOGIN_FALLIDO", "LOGIN"], acciones);
    }
}
