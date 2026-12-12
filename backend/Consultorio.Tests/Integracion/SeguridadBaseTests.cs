using System.Reflection;
using System.Text.Json;
using Consultorio.Api.Auth;
using Consultorio.Tests.Infraestructura;
using Consultorio.Tests.Unitarias;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>Reglas de SEG-02 a SEG-06 que hace cumplir la base (todo se revierte).</summary>
public sealed class SeguridadBaseTests
{
    private static Task<PostgresException> FallaAsync(DbPrueba db, string sql, object? p = null) =>
        Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, p));

    // ---------- Último administrador y autodesactivación ----------

    [Fact]
    public async Task No_se_puede_desactivar_al_ultimo_administrador()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var admin = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123", await db.RolAdministradorAsync());
        var otro = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123");
        await db.DejarUnicoAdministradorAsync(admin);

        var ex = await FallaAsync(db, "SELECT seg.fn_usuario_cambiar_estado(@admin, false, @otro, NULL)", new { admin, otro });

        Assert.Equal("51005", ex.SqlState);
    }

    [Fact]
    public async Task Con_otro_administrador_activo_si_se_puede_desactivar()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var rolAdmin = await db.RolAdministradorAsync();
        var a = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123", rolAdmin);
        var b = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123", rolAdmin);
        await db.DejarUnicoAdministradorAsync(a);
        await db.ExecuteAsync("UPDATE seg.usuario SET activo = true WHERE usuario_id = @b", new { b });

        await db.ExecuteAsync("SELECT seg.fn_usuario_cambiar_estado(@a, false, @b, NULL)", new { a, b });

        Assert.False(await db.ScalarAsync<bool>("SELECT activo FROM seg.usuario WHERE usuario_id = @a", new { a }));
    }

    [Fact]
    public async Task No_se_le_quita_el_rol_de_administrador_al_ultimo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var admin = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123", await db.RolAdministradorAsync());
        await db.DejarUnicoAdministradorAsync(admin);
        var otroRol = await db.CrearRolAsync();

        var ex = await FallaAsync(db, "SELECT seg.fn_usuario_editar(@admin, 'Nombre', NULL, @otroRol, @admin, NULL)",
            new { admin, otroRol });

        Assert.Equal("51005", ex.SqlState);
    }

    [Fact]
    public async Task Nadie_se_desactiva_a_si_mismo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var u = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123", await db.RolAdministradorAsync());

        var ex = await FallaAsync(db, "SELECT seg.fn_usuario_cambiar_estado(@u, false, @u, NULL)", new { u });

        Assert.Equal("51004", ex.SqlState);
    }

    // ---------- Roles ----------

    [Fact]
    public async Task No_se_desactiva_un_rol_con_usuarios_activos_y_sin_ellos_si()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var rol = await db.CrearRolAsync();
        var u = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123", rol);

        var ex = await FallaAsync(db, "SELECT seg.fn_rol_cambiar_estado(@rol, false, NULL, NULL)", new { rol });
        Assert.Equal("51007", ex.SqlState);
        Assert.Contains("1 usuario activo", ex.MessageText);

        await db.ExecuteAsync("UPDATE seg.usuario SET activo = false WHERE usuario_id = @u", new { u });
        await db.ExecuteAsync("SELECT seg.fn_rol_cambiar_estado(@rol, false, NULL, NULL)", new { rol });
        Assert.False(await db.ScalarAsync<bool>("SELECT activo FROM seg.rol WHERE rol_id = @rol", new { rol }));
    }

    [Fact]
    public async Task El_rol_de_sistema_no_se_puede_desactivar()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var rolAdmin = await db.RolAdministradorAsync();

        var ex = await FallaAsync(db, "SELECT seg.fn_rol_cambiar_estado(@rolAdmin, false, NULL, NULL)", new { rolAdmin });

        Assert.Equal("51007", ex.SqlState);
    }

    [Fact]
    public async Task No_se_asigna_un_rol_inactivo_ni_se_activa_un_usuario_con_rol_inactivo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var inactivo = await db.CrearRolAsync();
        var u = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123", inactivo);
        await db.ExecuteAsync("UPDATE seg.usuario SET activo = false WHERE usuario_id = @u", new { u });
        await db.ExecuteAsync("UPDATE seg.rol SET activo = false WHERE rol_id = @inactivo", new { inactivo });
        var admin = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123", await db.RolAdministradorAsync());

        var crear = await FallaAsync(db,
            "SELECT seg.fn_usuario_crear('prueba_x1', 'X', NULL, @inactivo, 'hash', @admin, NULL)", new { inactivo, admin });
        var activar = await FallaAsync(db, "SELECT seg.fn_usuario_cambiar_estado(@u, true, @admin, NULL)", new { u, admin });

        Assert.Equal("51008", crear.SqlState);
        Assert.Equal("51008", activar.SqlState);
    }

    [Fact]
    public async Task Los_roles_nuevos_nunca_son_de_sistema()
    {
        await using var db = await DbPrueba.AbrirAsync();

        var id = await db.ScalarAsync<int>("SELECT seg.fn_rol_crear('[PRUEBA] rol nuevo', NULL, NULL, NULL)");

        Assert.False(await db.ScalarAsync<bool>("SELECT es_sistema FROM seg.rol WHERE rol_id = @id", new { id }));
    }

    // ---------- Sesiones ----------

    [Fact]
    public async Task Cambiar_el_rol_y_resetear_la_contrasena_cierran_las_sesiones()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var u = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123", debeCambiarContrasena: false);
        var otroRol = await db.CrearRolAsync();
        var version = () => db.ScalarAsync<int>("SELECT version_sesion FROM seg.usuario WHERE usuario_id = @u", new { u });

        await db.ExecuteAsync("SELECT seg.fn_usuario_editar(@u, 'Mismo rol', NULL, (SELECT rol_id FROM seg.usuario WHERE usuario_id = @u), NULL, NULL)", new { u });
        Assert.Equal(1, await version());

        await db.ExecuteAsync("SELECT seg.fn_usuario_editar(@u, 'Otro rol', NULL, @otroRol, NULL, NULL)", new { u, otroRol });
        Assert.Equal(2, await version());

        await db.ExecuteAsync("SELECT seg.fn_usuario_resetear_contrasena(@u, 'hash-temporal', NULL, NULL)", new { u });
        Assert.Equal(3, await version());
        Assert.True(await db.ScalarAsync<bool>("SELECT debe_cambiar_contrasena FROM seg.usuario WHERE usuario_id = @u", new { u }));
    }

    // ---------- Permisos ----------

    [Fact]
    public async Task Los_permisos_del_rol_administrador_no_se_editan()
    {
        await using var db = await DbPrueba.AbrirAsync();

        var ex = await Assert.ThrowsAsync<PostgresException>(async () =>
            await db.DarPermisosAsync(await db.RolAdministradorAsync(), ("SEG-02", "VER")));

        Assert.Equal("51009", ex.SqlState);
    }

    [Theory]
    [InlineData("SEG-06", "CREAR")]
    [InlineData("SEG-01", "VER")]
    [InlineData("XXX-99", "VER")]
    public async Task Solo_se_guardan_acciones_aplicables_a_la_pantalla(string pantalla, string accion)
    {
        await using var db = await DbPrueba.AbrirAsync();
        var rol = await db.CrearRolAsync();

        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.DarPermisosAsync(rol, (pantalla, accion)));

        Assert.Equal("51010", ex.SqlState);
    }

    [Fact]
    public async Task Quitar_un_permiso_no_borra_la_fila_y_queda_en_bitacora_con_antes_y_despues()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, ("SEG-02", "VER"), ("SEG-02", "EDITAR"));

        await db.DarPermisosAsync(rol, ("SEG-02", "VER"));

        var filas = await db.QueryAsync<(string Accion, bool Permitido)>(
            "SELECT accion, permitido FROM seg.rol_permiso rp JOIN seg.pantalla p USING (pantalla_id) WHERE rol_id = @rol AND p.codigo = 'SEG-02' ORDER BY accion",
            new { rol });
        Assert.Contains(("EDITAR", false), filas);
        Assert.Contains(("VER", true), filas);

        var detalle = await db.ScalarAsync<string>(
            "SELECT detalle::text FROM seg.bitacora WHERE pantalla_codigo = 'SEG-04' AND entidad_id = @rol ORDER BY bitacora_id DESC LIMIT 1",
            new { rol });
        var json = JsonDocument.Parse(detalle).RootElement;
        Assert.Equal(["SEG-02 · EDITAR", "SEG-02 · VER"], json.GetProperty("antes").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["SEG-02 · VER"], json.GetProperty("despues").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task El_rol_de_sistema_tiene_todas_las_acciones_aplicables_y_un_rol_inactivo_ninguna()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var rolAdmin = await db.RolAdministradorAsync();
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, ("SEG-02", "VER"));
        await db.ExecuteAsync("UPDATE seg.rol SET activo = false WHERE rol_id = @rol", new { rol });

        Assert.Equal(await db.ScalarAsync<long>("SELECT count(*) FROM seg.pantalla_accion"),
            await db.ScalarAsync<long>("SELECT count(*) FROM seg.fn_permisos_rol(@rolAdmin)", new { rolAdmin }));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM seg.fn_permisos_rol(@rol)", new { rol }));
    }

    [Fact]
    public async Task El_menu_muestra_solo_pantallas_habilitadas_con_VER()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var rol = await db.CrearRolAsync();
        // SEG-06 habilitada con VER; SEG-02 sin VER; CFG-05 con VER pero deshabilitada en esta transacción (desde la
        // Fase 9C todas las pantallas están habilitadas)
        await db.ExecuteAsync("UPDATE seg.pantalla SET habilitada = false WHERE codigo = 'CFG-05'");
        await db.DarPermisosAsync(rol, ("SEG-06", "VER"), ("SEG-02", "CREAR"), ("CFG-05", "VER"));

        var menu = await db.QueryAsync<string>("SELECT pantalla_codigo FROM seg.fn_menu(@rol)", new { rol });

        Assert.Equal(["SEG-06"], menu);
    }

    [Fact]
    public async Task Cada_permiso_que_exige_la_API_existe_en_la_matriz()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var aplicables = (await db.QueryAsync<(string Codigo, string Accion)>(
            "SELECT p.codigo, pa.accion FROM seg.pantalla_accion pa JOIN seg.pantalla p USING (pantalla_id)")).ToHashSet();

        var faltantes = EndpointsTests.Endpoints()
            .Select(m => m.GetCustomAttribute<PermisoAttribute>() ?? m.DeclaringType!.GetCustomAttribute<PermisoAttribute>())
            .Where(p => p is not null)
            .Select(p => (p!.Pantalla, p.Accion))
            .Distinct()
            .Where(p => !aplicables.Contains(p))
            .ToList();

        Assert.Empty(faltantes);
    }

    // ---------- Bitácora ----------

    [Fact]
    public async Task Editar_un_usuario_queda_en_bitacora_con_IP_antes_y_despues_y_sin_hash()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var admin = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123", await db.RolAdministradorAsync());
        var u = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123");

        await db.ExecuteAsync("SELECT seg.fn_usuario_editar(@u, 'Nombre Nuevo', 'nuevo@ejemplo.test', (SELECT rol_id FROM seg.usuario WHERE usuario_id = @u), @admin, '10.1.2.3')",
            new { u, admin });

        var fila = await db.QueryFirstOrDefaultAsync<(int UsuarioId, string Ip, string Detalle)>(
            "SELECT usuario_id, direccion_ip, detalle::text FROM seg.bitacora WHERE pantalla_codigo = 'SEG-02' AND accion = 'EDITAR' AND entidad_id = @u",
            new { u });
        Assert.Equal(admin, fila.UsuarioId);
        Assert.Equal("10.1.2.3", fila.Ip);
        var json = JsonDocument.Parse(fila.Detalle).RootElement;
        Assert.StartsWith("[PRUEBA]", json.GetProperty("antes").GetProperty("nombreCompleto").GetString());
        Assert.Equal("Nombre Nuevo", json.GetProperty("despues").GetProperty("nombreCompleto").GetString());
        Assert.DoesNotContain("$2", fila.Detalle); // ningún hash BCrypt
    }

    [Fact]
    public async Task La_bitacora_se_pagina_y_filtra()
    {
        await using var db = await DbPrueba.AbrirAsync();
        for (var i = 0; i < 7; i++)
            await db.ExecuteAsync("SELECT seg.fn_bitacora_registrar(NULL, 'SEG-03', 'PRUEBA_PAGINA', NULL, NULL, NULL, NULL)");

        var pagina2 = await db.QueryAsync<(long Id, long Total)>(
            "SELECT bitacora_id, total_filas FROM seg.fn_bitacora_listar(cfg.fn_ahora()::date, cfg.fn_ahora()::date, NULL, 'SEG-03', 'PRUEBA_PAGINA', 2, 5)");

        Assert.Equal(2, pagina2.Count);
        Assert.All(pagina2, f => Assert.Equal(7, f.Total));
    }
}
