using System.Net;
using System.Text.Json;
using Consultorio.Api.Auth;
using Consultorio.Api.Services;
using Consultorio.Tests.Infraestructura;

namespace Consultorio.Tests.Http;

/// <summary>SEG-02 a SEG-06 por HTTP, con la API dentro de la transacción de la prueba.</summary>
public sealed class SeguridadHttpTests
{
    private const string Contrasena = "Correcta123";

    private static async Task<(HttpClient Cliente, string Token)> EntrarAsync(ApiFactory api, string usuario,
        string contrasena = Contrasena)
    {
        var cliente = api.CreateClient();
        return (cliente, await cliente.TokenAsync(usuario, contrasena));
    }

    private static string Mensaje(JsonElement j) => j.GetProperty("message").GetString()!;

    // ---------- SEG-05 Cambiar contraseña ----------

    [Fact]
    public async Task Cambiar_la_contrasena_da_un_token_nuevo_e_invalida_el_anterior()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var usuario = DbPrueba.NombreUnico();
        var id = await db.CrearUsuarioAsync(usuario, Contrasena);
        await using var api = new ApiFactory(db);
        var (cliente, viejo) = await EntrarAsync(api, usuario);

        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/auth/cambiar-contrasena", viejo,
            new { contrasenaActual = Contrasena, contrasenaNueva = "NuevaClave456" });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var data = (await r.JsonAsync()).GetProperty("data");
        var nuevo = data.GetProperty("token").GetString()!;
        Assert.False(data.GetProperty("usuario").GetProperty("debeCambiarContrasena").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/auth/yo", nuevo)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetConTokenAsync("/api/auth/yo", viejo)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.LoginAsync(usuario, "NuevaClave456")).StatusCode);
        Assert.Equal(1, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'SEG-05' AND usuario_id = @id", new { id }));
    }

    [Theory]
    [InlineData("Incorrecta99", "NuevaClave456", AuthService.MsgContrasenaActualIncorrecta)]
    [InlineData(Contrasena, "debil", AuthService.MsgPoliticaContrasena)]
    [InlineData(Contrasena, Contrasena, AuthService.MsgContrasenaIgual)]
    public async Task Cambiar_la_contrasena_rechaza_con_422(string actual, string nueva, string mensaje)
    {
        await using var db = await DbPrueba.AbrirAsync();
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, Contrasena);
        await using var api = new ApiFactory(db);
        var (cliente, token) = await EntrarAsync(api, usuario);

        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/auth/cambiar-contrasena", token,
            new { contrasenaActual = actual, contrasenaNueva = nueva });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var j = await r.JsonAsync();
        Assert.Equal(mensaje, Mensaje(j));
        if (mensaje == AuthService.MsgPoliticaContrasena)
            Assert.True(j.GetProperty("errors").GetArrayLength() >= 3); // largo, mayúscula, número
        // El token sigue valiendo
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/auth/yo", token)).StatusCode);
    }

    [Fact]
    public async Task Quien_debe_cambiar_la_contrasena_solo_puede_cambiarla()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, ("SEG-06", "VER"));
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, Contrasena, rol, debeCambiarContrasena: true);
        await using var api = new ApiFactory(db);
        var (cliente, token) = await EntrarAsync(api, usuario);

        var bloqueada = await cliente.GetConTokenAsync("/api/seg/bitacora", token);
        Assert.Equal(HttpStatusCode.Forbidden, bloqueada.StatusCode);
        Assert.Equal(Seguridad.MsgDebeCambiarContrasena, Mensaje(await bloqueada.JsonAsync()));
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/auth/yo", token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/seg/menu", token)).StatusCode);

        var cambio = await cliente.EnviarAsync(HttpMethod.Post, "/api/auth/cambiar-contrasena", token,
            new { contrasenaActual = Contrasena, contrasenaNueva = "NuevaClave456" });
        var nuevo = (await cambio.JsonAsync()).GetProperty("data").GetProperty("token").GetString()!;

        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/seg/bitacora", nuevo)).StatusCode);
    }

    // ---------- SEG-02 Usuarios ----------

    [Fact]
    public async Task Crear_un_usuario_devuelve_una_contrasena_temporal_que_sirve_y_obliga_a_cambiarla()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var admin = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(admin, Contrasena, await db.RolAdministradorAsync(), debeCambiarContrasena: false);
        var rol = await db.CrearRolAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await EntrarAsync(api, admin);
        var nuevo = DbPrueba.NombreUnico("nuevo");

        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/seg/usuarios", token,
            new { nombreUsuario = nuevo, nombreCompleto = "[PRUEBA] Nuevo", correo = (string?)null, rolId = rol, sucursalIds = new[] { await db.SucursalPrincipalAsync() } });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var temporal = (await r.JsonAsync()).GetProperty("data").GetProperty("contrasenaTemporal").GetString()!;
        Assert.Empty(PoliticaContrasena.Validar(temporal));
        var login = await cliente.LoginAsync(nuevo, temporal);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.True((await login.JsonAsync()).GetProperty("data").GetProperty("usuario")
            .GetProperty("debeCambiarContrasena").GetBoolean());
        // La contraseña temporal no queda en la bitácora
        Assert.Equal(0, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE detalle::text LIKE '%' || @temporal || '%'", new { temporal }));
    }

    [Fact]
    public async Task Resetear_la_contrasena_cierra_la_sesion_y_desbloquea()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var admin = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(admin, Contrasena, await db.RolAdministradorAsync(), debeCambiarContrasena: false);
        var usuario = DbPrueba.NombreUnico();
        var id = await db.CrearUsuarioAsync(usuario, Contrasena, debeCambiarContrasena: false);
        await using var api = new ApiFactory(db);
        var (cliente, tokenAdmin) = await EntrarAsync(api, admin);
        var tokenUsuario = await cliente.TokenAsync(usuario, Contrasena);
        await db.ExecuteAsync("UPDATE seg.usuario SET bloqueado_hasta = cfg.fn_ahora() + interval '10 minutes', intentos_fallidos = 5 WHERE usuario_id = @id", new { id });

        var r = await cliente.EnviarAsync(HttpMethod.Post, $"/api/seg/usuarios/{id}/resetear-contrasena", tokenAdmin);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var temporal = (await r.JsonAsync()).GetProperty("data").GetProperty("contrasenaTemporal").GetString()!;
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetConTokenAsync("/api/auth/yo", tokenUsuario)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.LoginAsync(usuario, Contrasena)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.LoginAsync(usuario, temporal)).StatusCode);
    }

    [Fact]
    public async Task Desactivar_al_ultimo_administrador_por_HTTP_da_422_con_el_mensaje_de_la_base()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var rolAdmin = await db.RolAdministradorAsync();
        var admin = DbPrueba.NombreUnico();
        var adminId = await db.CrearUsuarioAsync(admin, Contrasena, rolAdmin, debeCambiarContrasena: false);
        var otro = DbPrueba.NombreUnico();
        var otroId = await db.CrearUsuarioAsync(otro, Contrasena, rolAdmin, debeCambiarContrasena: false);
        await db.DejarUnicoAdministradorAsync(adminId);
        await db.ExecuteAsync("UPDATE seg.usuario SET activo = true WHERE usuario_id = @otroId", new { otroId });
        await using var api = new ApiFactory(db);
        var (cliente, token) = await EntrarAsync(api, admin);

        // Con dos administradores, uno desactiva al otro; luego el que queda no puede desactivarse
        Assert.Equal(HttpStatusCode.OK, (await cliente.EnviarAsync(HttpMethod.Put, $"/api/seg/usuarios/{otroId}/estado", token, new { activo = false })).StatusCode);
        var r = await cliente.EnviarAsync(HttpMethod.Put, $"/api/seg/usuarios/{adminId}/estado", token, new { activo = false });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(Mensaje(await r.JsonAsync())));
    }

    [Fact]
    public async Task El_listado_de_usuarios_respeta_el_tope_de_200_y_avisa_que_esta_truncado()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var admin = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(admin, Contrasena, await db.RolAdministradorAsync(), debeCambiarContrasena: false);
        var prefijo = "tope" + Guid.NewGuid().ToString("N")[..8];
        await db.ExecuteAsync(
            """
            INSERT INTO seg.usuario (nombre_usuario, nombre_completo, contrasena_hash, rol_id)
            SELECT @prefijo || '_' || g, '[PRUEBA] ' || @prefijo || ' ' || g, 'x',
                   (SELECT rol_id FROM seg.rol WHERE nombre = 'Recepción')
            FROM generate_series(1, 205) g
            """, new { prefijo });
        await using var api = new ApiFactory(db);
        var (cliente, token) = await EntrarAsync(api, admin);

        var data = (await (await cliente.GetConTokenAsync($"/api/seg/usuarios?texto={prefijo}", token)).JsonAsync())
            .GetProperty("data");

        Assert.Equal(200, data.GetProperty("items").GetArrayLength());
        Assert.Equal(205, data.GetProperty("totalFilas").GetInt64());
        Assert.Equal(200, data.GetProperty("limite").GetInt32());
        Assert.True(data.GetProperty("truncado").GetBoolean());
    }

    // ---------- SEG-04 Permisos y menú ----------

    [Fact]
    public async Task Sin_permiso_da_403_y_al_guardar_la_matriz_el_cambio_aplica_de_inmediato()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var admin = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(admin, Contrasena, await db.RolAdministradorAsync(), debeCambiarContrasena: false);
        var rol = await db.CrearRolAsync();
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, Contrasena, rol, debeCambiarContrasena: false);
        await using var api = new ApiFactory(db);
        var (cliente, tokenAdmin) = await EntrarAsync(api, admin);
        var tokenUsuario = await cliente.TokenAsync(usuario, Contrasena);

        var antes = await cliente.GetConTokenAsync("/api/seg/roles", tokenUsuario); // llena la caché del rol
        Assert.Equal(HttpStatusCode.Forbidden, antes.StatusCode);
        Assert.Equal(Seguridad.MsgSinPermiso, Mensaje(await antes.JsonAsync()));

        var guardar = await cliente.EnviarAsync(HttpMethod.Put, $"/api/seg/permisos/{rol}", tokenAdmin,
            new { permisos = new[] { new { pantalla = "SEG-03", accion = "VER" } } });
        Assert.Equal(HttpStatusCode.OK, guardar.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/seg/roles", tokenUsuario)).StatusCode);
        var menu = (await (await cliente.GetConTokenAsync("/api/seg/menu", tokenUsuario)).JsonAsync()).GetProperty("data");
        var pantallas = menu.EnumerateArray().SelectMany(m => m.GetProperty("pantallas").EnumerateArray())
            .Select(p => p.GetProperty("codigo").GetString()).ToList();
        Assert.Equal(["SEG-03"], pantallas);
    }

    [Fact]
    public async Task La_matriz_de_un_rol_inactivo_muestra_sus_permisos_guardados()
    {
        // Un rol inactivo no tiene permisos efectivos, pero la matriz no debe perder los guardados:
        // si se mostrara vacía, guardarla los borraría.
        await using var db = await DbPrueba.AbrirAsync();
        var admin = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(admin, Contrasena, await db.RolAdministradorAsync(), debeCambiarContrasena: false);
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, ("SEG-02", "VER"), ("SEG-06", "VER"));
        await db.ExecuteAsync("UPDATE seg.rol SET activo = false WHERE rol_id = @rol", new { rol });
        await using var api = new ApiFactory(db);
        var (cliente, token) = await EntrarAsync(api, admin);

        var data = (await (await cliente.GetConTokenAsync($"/api/seg/permisos/{rol}", token)).JsonAsync()).GetProperty("data");

        Assert.Equal(["SEG-02", "SEG-06"], data.GetProperty("permisos").EnumerateArray()
            .Select(p => p.GetProperty("pantalla").GetString()).Order());
    }

    [Fact]
    public async Task Los_permisos_del_administrador_no_se_editan_por_HTTP()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var rolAdmin = await db.RolAdministradorAsync();
        var admin = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(admin, Contrasena, rolAdmin, debeCambiarContrasena: false);
        await using var api = new ApiFactory(db);
        var (cliente, token) = await EntrarAsync(api, admin);

        var r = await cliente.EnviarAsync(HttpMethod.Put, $"/api/seg/permisos/{rolAdmin}", token,
            new { permisos = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var menu = (await (await cliente.GetConTokenAsync("/api/seg/menu", token)).JsonAsync()).GetProperty("data");
        Assert.Equal(await db.ScalarAsync<long>("SELECT count(*) FROM seg.pantalla WHERE habilitada"),
            menu.EnumerateArray().Sum(m => m.GetProperty("pantallas").GetArrayLength()));
    }

    // ---------- SEG-06 Bitácora ----------

    [Fact]
    public async Task La_bitacora_se_pagina_de_50_en_50()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var admin = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(admin, Contrasena, await db.RolAdministradorAsync(), debeCambiarContrasena: false);
        await db.ExecuteAsync(
            "SELECT seg.fn_bitacora_registrar(NULL, 'SEG-03', 'PRUEBA_PAGINA', NULL, NULL, NULL, NULL) FROM generate_series(1, 55)");
        await using var api = new ApiFactory(db);
        var (cliente, token) = await EntrarAsync(api, admin);

        var p1 = (await (await cliente.GetConTokenAsync("/api/seg/bitacora?pantalla=SEG-03&accion=PRUEBA_PAGINA", token)).JsonAsync()).GetProperty("data");
        var p2 = (await (await cliente.GetConTokenAsync("/api/seg/bitacora?pantalla=SEG-03&accion=PRUEBA_PAGINA&pagina=2", token)).JsonAsync()).GetProperty("data");

        Assert.Equal(50, p1.GetProperty("items").GetArrayLength());
        Assert.Equal(5, p2.GetProperty("items").GetArrayLength());
        Assert.Equal(55, p1.GetProperty("totalFilas").GetInt64());
        Assert.Equal(2, p1.GetProperty("totalPaginas").GetInt32());
    }
}
