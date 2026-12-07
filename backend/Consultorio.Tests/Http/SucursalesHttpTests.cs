using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Consultorio.Tests.Infraestructura;

namespace Consultorio.Tests.Http;

/// <summary>Fase 4C por HTTP: sucursal de la sesión, login con varias, cambio de sucursal, CFG-06 y SEG-02.</summary>
public sealed class SucursalesHttpTests
{
    private const string Contrasena = "Correcta123";

    private static async Task<JsonElement> DataAsync(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.JsonAsync()).GetProperty("data");
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient cliente, string usuario, int? sucursalId) =>
        cliente.PostAsJsonAsync("/api/auth/login", new { nombreUsuario = usuario, contrasena = Contrasena, sucursalId });

    /// <summary>Deja activas solo Principal y las indicadas (dentro de la transacción).</summary>
    private static async Task SoloActivasAsync(DbPrueba db, params int[] otras)
    {
        var activas = otras.Append(await db.SucursalPrincipalAsync()).ToArray();
        await db.ExecuteAsync("UPDATE cfg.sucursal SET activo = false WHERE NOT (sucursal_id = ANY (@activas))", new { activas });
    }

    [Fact]
    public async Task Con_una_sola_sucursal_entra_directo_y_yo_dice_que_no_hay_varias()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await SoloActivasAsync(db);
        await using var api = new ApiFactory(db);
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, Contrasena, debeCambiarContrasena: false);
        var cliente = api.CreateClient();

        var login = await DataAsync(await LoginAsync(cliente, usuario, null));
        Assert.False(login.GetProperty("requiereSucursal").GetBoolean());
        var yo = await DataAsync(await cliente.GetConTokenAsync("/api/auth/yo", login.GetProperty("token").GetString()!));

        Assert.False(yo.GetProperty("variasSucursales").GetBoolean());
        Assert.Equal("PRI", yo.GetProperty("sucursal").GetProperty("codigo").GetString());
        Assert.Equal(1, yo.GetProperty("sucursales").GetArrayLength());
    }

    [Fact]
    public async Task Con_varias_pide_elegir_con_la_ultima_preseleccionada_y_entra_en_la_elegida()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var principal = await db.SucursalPrincipalAsync();
        var otra = await db.CrearSucursalAsync();
        var ajena = await db.CrearSucursalAsync();
        await SoloActivasAsync(db, otra, ajena);
        await using var api = new ApiFactory(db);
        var usuario = DbPrueba.NombreUnico();
        var usuarioId = await db.CrearUsuarioAsync(usuario, Contrasena, debeCambiarContrasena: false, sucursales: [principal, otra]);
        await db.ExecuteAsync("UPDATE seg.usuario SET sucursal_ultima_id = @otra WHERE usuario_id = @usuarioId", new { otra, usuarioId });
        var cliente = api.CreateClient();

        // Sin elegir: lista sin token y sin LOGIN en la bitácora
        var elegir = await DataAsync(await LoginAsync(cliente, usuario, null));
        Assert.True(elegir.GetProperty("requiereSucursal").GetBoolean());
        Assert.Equal("", elegir.GetProperty("token").GetString());
        var lista = elegir.GetProperty("sucursales").EnumerateArray().ToList();
        Assert.Equal([principal, otra], lista.Select(s => s.GetProperty("sucursalId").GetInt32()).Order());
        Assert.Equal(otra, lista.Single(s => s.GetProperty("ultima").GetBoolean()).GetProperty("sucursalId").GetInt32());
        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE usuario_id = @usuarioId AND accion = 'LOGIN'", new { usuarioId }));

        // Una que no tiene: rechazada
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await LoginAsync(cliente, usuario, ajena)).StatusCode);

        // La elegida
        var login = await DataAsync(await LoginAsync(cliente, usuario, otra));
        var token = login.GetProperty("token").GetString()!;
        var yo = await DataAsync(await cliente.GetConTokenAsync("/api/auth/yo", token));
        Assert.Equal(otra, yo.GetProperty("sucursal").GetProperty("sucursalId").GetInt32());
        Assert.True(yo.GetProperty("variasSucursales").GetBoolean());
        Assert.Equal(otra, await db.ScalarAsync<int?>(
            "SELECT sucursal_id FROM seg.bitacora WHERE usuario_id = @usuarioId AND accion = 'LOGIN'", new { usuarioId }));
    }

    [Fact]
    public async Task Cambiar_de_sucursal_da_un_token_nuevo_sin_cerrar_la_sesion_y_queda_en_la_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var principal = await db.SucursalPrincipalAsync();
        var otra = await db.CrearSucursalAsync();
        var ajena = await db.CrearSucursalAsync();
        await using var api = new ApiFactory(db);
        var usuario = DbPrueba.NombreUnico();
        var usuarioId = await db.CrearUsuarioAsync(usuario, Contrasena, debeCambiarContrasena: false, sucursales: [principal, otra]);
        var cliente = api.CreateClient();
        var token = (await DataAsync(await LoginAsync(cliente, usuario, principal))).GetProperty("token").GetString()!;

        var cambio = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/auth/sucursal", token, new { sucursalId = otra }));
        var nuevo = cambio.GetProperty("token").GetString()!;
        Assert.Equal(otra, cambio.GetProperty("usuario").GetProperty("sucursal").GetProperty("sucursalId").GetInt32());

        // El token anterior sigue valiendo (no se cerró la sesión) y cada uno trabaja en su sucursal
        Assert.Equal(principal, (await DataAsync(await cliente.GetConTokenAsync("/api/auth/yo", token)))
            .GetProperty("sucursal").GetProperty("sucursalId").GetInt32());
        Assert.Equal(otra, (await DataAsync(await cliente.GetConTokenAsync("/api/auth/yo", nuevo)))
            .GetProperty("sucursal").GetProperty("sucursalId").GetInt32());
        Assert.Equal((otra, principal), await db.QueryFirstOrDefaultAsync<(int, int)>(
            """
            SELECT sucursal_id, (detalle->'antes'->>'sucursalId')::int FROM seg.bitacora
            WHERE usuario_id = @usuarioId AND accion = 'CAMBIAR_SUCURSAL'
            """, new { usuarioId }));

        // A una que no tiene, no
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await cliente.EnviarAsync(HttpMethod.Post, "/api/auth/sucursal", token, new { sucursalId = ajena })).StatusCode);
    }

    [Fact]
    public async Task Si_le_quitan_la_sucursal_del_token_la_sesion_da_401()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var principal = await db.SucursalPrincipalAsync();
        var otra = await db.CrearSucursalAsync();
        await using var api = new ApiFactory(db);
        var usuario = DbPrueba.NombreUnico();
        var usuarioId = await db.CrearUsuarioAsync(usuario, Contrasena, debeCambiarContrasena: false, sucursales: [principal, otra]);
        var cliente = api.CreateClient();
        var token = (await DataAsync(await LoginAsync(cliente, usuario, otra))).GetProperty("token").GetString()!;

        await db.ExecuteAsync("UPDATE seg.usuario_sucursal SET activo = false WHERE usuario_id = @usuarioId AND sucursal_id = @otra",
            new { usuarioId, otra });

        Assert.Equal(HttpStatusCode.Unauthorized, (await cliente.GetConTokenAsync("/api/auth/yo", token)).StatusCode);
    }

    [Fact]
    public async Task Lo_que_hace_la_sesion_queda_en_la_bitacora_con_su_sucursal()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var otra = await db.CrearSucursalAsync();
        await using var api = new ApiFactory(db);
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, Contrasena, await db.RolAdministradorAsync(), false);
        var cliente = api.CreateClient();
        var token = (await DataAsync(await LoginAsync(cliente, usuario, otra))).GetProperty("token").GetString()!;

        var proveedor = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/cat/proveedores", token,
            new { nombre = "[PRUEBA] " + DbPrueba.NombreUnico() }));

        Assert.Equal(otra, await db.ScalarAsync<int?>(
            "SELECT sucursal_id FROM seg.bitacora WHERE pantalla_codigo = 'MNT-08' AND accion = 'CREAR' AND entidad_id = @id",
            new { id = proveedor.GetProperty("proveedorId").GetInt32() }));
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

    [Fact]
    public async Task SEG_02_asigna_sucursales_al_crear_y_editar()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var principal = await db.SucursalPrincipalAsync();
        var otra = await db.CrearSucursalAsync();
        await SoloActivasAsync(db, otra);
        await using var api = new ApiFactory(db);
        var admin = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(admin, Contrasena, await db.RolAdministradorAsync(), false);
        var cliente = api.CreateClient();
        var token = await cliente.TokenAsync(admin, Contrasena, principal);
        var rol = await db.ScalarAsync<int>("SELECT rol_id FROM seg.rol WHERE nombre = 'Recepción'");

        var asignables = await DataAsync(await cliente.GetConTokenAsync("/api/seg/usuarios/sucursales-asignables", token));
        Assert.Equal(2, asignables.GetArrayLength());

        // Con dos activas hay que elegir
        var sinElegir = await cliente.EnviarAsync(HttpMethod.Post, "/api/seg/usuarios", token,
            new { nombreUsuario = DbPrueba.NombreUnico(), nombreCompleto = "[PRUEBA] Uno", rolId = rol });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, sinElegir.StatusCode);

        var creado = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/seg/usuarios", token,
            new { nombreUsuario = DbPrueba.NombreUnico(), nombreCompleto = "[PRUEBA] Dos", rolId = rol, sucursalIds = new[] { otra } }));
        var id = creado.GetProperty("usuarioId").GetInt32();
        var detalle = await DataAsync(await cliente.GetConTokenAsync($"/api/seg/usuarios/{id}", token));
        Assert.Equal([otra], detalle.GetProperty("sucursalIds").EnumerateArray().Select(e => e.GetInt32()));

        var editado = await DataAsync(await cliente.EnviarAsync(HttpMethod.Put, $"/api/seg/usuarios/{id}", token,
            new { nombreCompleto = "[PRUEBA] Dos", rolId = rol, sucursalIds = new[] { principal, otra } }));
        Assert.Equal([principal, otra], editado.GetProperty("sucursalIds").EnumerateArray().Select(e => e.GetInt32()).Order());
    }

    [Fact]
    public async Task La_cita_se_agenda_en_la_sucursal_de_la_sesion_y_cada_agenda_ve_la_suya()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await db.ExecuteAsync(
            """
            UPDATE cfg.parametro SET valor = CASE codigo
                WHEN 'AGENDA_HORA_INICIO' THEN '08:00' WHEN 'AGENDA_HORA_FIN' THEN '17:00'
                WHEN 'AGENDA_DIAS' THEN 'LU,MA,MI,JU,VI,SA' ELSE '30' END
            WHERE codigo IN ('AGENDA_HORA_INICIO', 'AGENDA_HORA_FIN', 'AGENDA_DIAS', 'CITA_DURACION_MINUTOS')
            """);
        var principal = await db.SucursalPrincipalAsync();
        var otra = await db.CrearSucursalAsync();
        await using var api = new ApiFactory(db);
        var admin = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(admin, Contrasena, await db.RolAdministradorAsync(), false);
        var cliente = api.CreateClient();
        var tokenPrincipal = await cliente.TokenAsync(admin, Contrasena, principal);
        var tokenOtra = await cliente.TokenAsync(admin, Contrasena, otra);
        var paciente = await db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES ('[PRUEBA] Agenda', @a, DATE '2000-01-01', 'F') RETURNING paciente_id",
            new { a = DbPrueba.NombreUnico() });
        var medico = await db.ScalarAsync<int>("INSERT INTO cat.medico (nombre) VALUES (@n) RETURNING medico_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico("med") });
        var lunes = (await db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()")).Date.AddDays(8);
        while (lunes.DayOfWeek != DayOfWeek.Monday) lunes = lunes.AddDays(1);
        var dia = lunes.ToString("yyyy-MM-dd");

        var cita = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/pac/citas", tokenOtra,
            new { pacienteId = paciente, medicoId = medico, inicio = $"{dia}T09:00", duracionMinutos = 30 }));
        Assert.Equal(otra, cita.GetProperty("sucursalId").GetInt32());

        var url = $"/api/pac/citas?desde={dia}&hasta={dia}&medicoId={medico}";
        Assert.Equal(1, (await DataAsync(await cliente.GetConTokenAsync(url, tokenOtra))).GetProperty("totalFilas").GetInt32());
        Assert.Equal(0, (await DataAsync(await cliente.GetConTokenAsync(url, tokenPrincipal))).GetProperty("totalFilas").GetInt32());

        // El mismo médico a la misma hora desde Principal: cruce global
        var cruce = await cliente.EnviarAsync(HttpMethod.Post, "/api/pac/citas", tokenPrincipal,
            new { pacienteId = paciente, medicoId = medico, inicio = $"{dia}T09:00", duracionMinutos = 30 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, cruce.StatusCode);
    }
}
