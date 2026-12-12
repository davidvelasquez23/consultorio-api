using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>Fase 4C: reglas de sucursales que hace cumplir la base (todo se revierte).</summary>
public sealed class SucursalesBaseTests
{
    private static Task<PostgresException> FallaAsync(DbPrueba db, string sql, object? p = null) =>
        Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, p));

    private const string Crear = "SELECT cfg.fn_sucursal_crear(@codigo, @nombre, @direccion, NULL, @est, NULL, NULL)";

    private static string Codigo() => "Z" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    /// <summary>Establecimiento libre (empieza con 7).</summary>
    private static async Task<string> EstablecimientoLibreAsync(DbPrueba db) =>
        await db.ScalarAsync<string>(
            """
            SELECT e FROM (SELECT '7' || lpad(n::text, 2, '0') AS e FROM generate_series(0, 99) n) x
            WHERE NOT EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.establecimiento = x.e)
            ORDER BY random() LIMIT 1
            """);

    // ---------- CFG-06 ----------

    [Fact]
    public async Task La_sucursal_actual_es_Principal_y_todos_los_usuarios_la_tienen()
    {
        await using var db = await DbPrueba.AbrirAsync();
        Assert.Equal(("Principal", true), await db.QueryFirstOrDefaultAsync<(string, bool)>(
            "SELECT nombre, activo FROM cfg.sucursal WHERE codigo = 'PRI'"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM seg.usuario u
            WHERE NOT EXISTS (SELECT 1 FROM seg.usuario_sucursal us WHERE us.usuario_id = u.usuario_id AND us.activo)
            """));
    }

    [Fact]
    public async Task Codigo_nombre_y_establecimiento_se_validan_y_son_unicos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var est = await EstablecimientoLibreAsync(db);
        var codigo = Codigo();

        // El código se guarda en mayúsculas
        var id = await db.ScalarAsync<int>(Crear, new { codigo = $" {codigo.ToLowerInvariant()} ", nombre = "[PRUEBA] " + codigo, direccion = "Calle 1", est });
        Assert.Equal(codigo, await db.ScalarAsync<string>("SELECT codigo FROM cfg.sucursal WHERE sucursal_id = @id", new { id }));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'CFG-06' AND accion = 'CREAR' AND entidad_id = @id", new { id }));

        Assert.Equal("51130", (await FallaAsync(db, Crear, new { codigo = "A", nombre = "X1", direccion = (string?)null, est = "701" })).SqlState);
        Assert.Equal("51130", (await FallaAsync(db, Crear, new { codigo = "SUC 2", nombre = "X2", direccion = (string?)null, est = "701" })).SqlState);
        Assert.Equal("51131", (await FallaAsync(db, Crear, new { codigo = Codigo(), nombre = "  ", direccion = (string?)null, est = "701" })).SqlState);
        Assert.Equal("51132", (await FallaAsync(db, Crear, new { codigo = Codigo(), nombre = "X3", direccion = (string?)null, est = "7A1" })).SqlState);
        Assert.Equal("51133", (await FallaAsync(db, Crear, new { codigo, nombre = "X4", direccion = (string?)null, est = "702" })).SqlState);
        // Nombre igual sin importar mayúsculas ni tildes
        Assert.Equal("51134", (await FallaAsync(db, Crear, new { codigo = Codigo(), nombre = "[prueba] " + codigo.ToLowerInvariant(), direccion = (string?)null, est = "702" })).SqlState);
        Assert.Equal("51135", (await FallaAsync(db, Crear, new { codigo = Codigo(), nombre = "X5", direccion = (string?)null, est })).SqlState);
    }

    [Fact]
    public async Task El_establecimiento_no_cambia_si_la_sucursal_ya_tiene_CAI()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var est = await EstablecimientoLibreAsync(db);
        var id = await db.CrearSucursalAsync(est);
        const string editar = "SELECT cfg.fn_sucursal_editar(@id, @codigo, 'Sucursal de prueba', NULL, NULL, @est, NULL, NULL)";
        var codigo = await db.ScalarAsync<string>("SELECT codigo FROM cfg.sucursal WHERE sucursal_id = @id", new { id });

        // Sin CAI sí cambia
        var otro = await EstablecimientoLibreAsync(db);
        await db.ExecuteAsync(editar, new { id, codigo, est = otro });

        await db.ExecuteAsync(
            "SELECT cfg.fn_cai_crear(@id, @cai, @est, '001', '01', 1, 10, cfg.fn_ahora()::date + 5, NULL, NULL)",
            new { id, cai = ConfiguracionBaseTests.CaiAleatorio(), est = otro });

        Assert.Equal("51137", (await FallaAsync(db, editar, new { id, codigo, est = await EstablecimientoLibreAsync(db) })).SqlState);
        // Lo demás sí se edita
        await db.ExecuteAsync(editar, new { id, codigo, est = otro });
        Assert.Equal("51136", (await FallaAsync(db, editar, new { id = -1, codigo, est = otro })).SqlState);
    }

    // ---------- Sucursales del usuario ----------

    [Fact]
    public async Task El_administrador_tiene_todas_las_sucursales_activas_sin_asignarlas()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var otra = await db.CrearSucursalAsync();
        var inactiva = await db.CrearSucursalAsync();
        await db.ExecuteAsync("UPDATE cfg.sucursal SET activo = false WHERE sucursal_id = @inactiva", new { inactiva });
        var admin = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123", await db.RolAdministradorAsync());
        var usuario = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123");

        var delAdmin = await db.QueryAsync<int>("SELECT sucursal_id FROM seg.fn_usuario_sucursales(@admin)", new { admin });
        Assert.Contains(otra, delAdmin);
        Assert.DoesNotContain(inactiva, delAdmin);
        Assert.True(await db.ScalarAsync<bool>("SELECT seg.fn_usuario_sucursal_permitida(@admin, @otra)", new { admin, otra }));

        // El usuario normal solo tiene las asignadas (Principal)
        Assert.Equal([await db.SucursalPrincipalAsync()],
            await db.QueryAsync<int>("SELECT sucursal_id FROM seg.fn_usuario_sucursales(@usuario)", new { usuario }));
        Assert.False(await db.ScalarAsync<bool>("SELECT seg.fn_usuario_sucursal_permitida(@usuario, @otra)", new { usuario, otra }));
    }

    [Fact]
    public async Task Al_entrar_la_sucursal_es_la_unica_o_la_elegida_y_sin_ninguna_no_entra()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var principal = await db.SucursalPrincipalAsync();
        var otra = await db.CrearSucursalAsync();
        var uno = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123");
        var varias = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123", sucursales: [principal, otra]);
        const string resolver = "SELECT seg.fn_login_sucursal_resolver(@u, @s)";

        Assert.Equal(principal, await db.ScalarAsync<int?>(resolver, new { u = uno, s = (int?)null }));
        Assert.Null(await db.ScalarAsync<int?>(resolver, new { u = varias, s = (int?)null })); // debe elegir
        Assert.Equal(otra, await db.ScalarAsync<int?>(resolver, new { u = varias, s = (int?)otra }));
        Assert.Equal("51015", (await FallaAsync(db, resolver, new { u = uno, s = (int?)otra })).SqlState);

        // Con la única sucursal inactiva, no entra
        await db.ExecuteAsync("UPDATE seg.usuario_sucursal SET activo = false WHERE usuario_id = @uno", new { uno });
        Assert.Equal("51016", (await FallaAsync(db, resolver, new { u = uno, s = (int?)null })).SqlState);
    }

    [Fact]
    public async Task El_login_queda_en_la_bitacora_con_su_sucursal_y_como_la_ultima_usada()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var otra = await db.CrearSucursalAsync();
        var usuario = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123",
            sucursales: [await db.SucursalPrincipalAsync(), otra]);

        await db.ExecuteAsync("SELECT seg.fn_login_registrar_exito(@usuario, @otra, '10.0.0.9')", new { usuario, otra });

        Assert.Equal(otra, await db.ScalarAsync<int?>(
            "SELECT sucursal_id FROM seg.bitacora WHERE usuario_id = @usuario AND accion = 'LOGIN' ORDER BY bitacora_id DESC LIMIT 1",
            new { usuario }));
        Assert.Equal(otra, await db.ScalarAsync<int?>("SELECT sucursal_id FROM seg.fn_usuario_sucursales(@usuario) WHERE ultima", new { usuario }));
        // A una sucursal no asignada, no
        var ajena = await db.CrearSucursalAsync();
        Assert.Equal("51015", (await FallaAsync(db, "SELECT seg.fn_login_registrar_exito(@usuario, @ajena, NULL)", new { usuario, ajena })).SqlState);
    }

    [Fact]
    public async Task La_sesion_deja_de_valer_si_le_quitan_la_sucursal_o_se_desactiva()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var otra = await db.CrearSucursalAsync();
        var usuario = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123",
            sucursales: [await db.SucursalPrincipalAsync(), otra]);
        const string valida = "SELECT valida FROM seg.fn_sesion_obtener(@usuario, 1, @otra)";

        Assert.True(await db.ScalarAsync<bool>(valida, new { usuario, otra }));
        await db.ExecuteAsync("UPDATE cfg.sucursal SET activo = false WHERE sucursal_id = @otra", new { otra });
        Assert.False(await db.ScalarAsync<bool>(valida, new { usuario, otra }));
        await db.ExecuteAsync("UPDATE cfg.sucursal SET activo = true WHERE sucursal_id = @otra", new { otra });
        await db.ExecuteAsync("UPDATE seg.usuario_sucursal SET activo = false WHERE usuario_id = @usuario AND sucursal_id = @otra", new { usuario, otra });
        Assert.False(await db.ScalarAsync<bool>(valida, new { usuario, otra }));
    }

    [Fact]
    public async Task Guardar_las_sucursales_del_usuario()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var principal = await db.SucursalPrincipalAsync();
        var usuario = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123");
        const string guardar = "SELECT seg.fn_usuario_sucursales_guardar(@usuario, @sucursales::integer[], NULL, NULL)";
        const string asignadas = "SELECT unnest(seg.fn_usuario_sucursales_asignadas(@usuario))";
        // Solo Principal activa dentro de la transacción
        await db.ExecuteAsync("UPDATE cfg.sucursal SET activo = false WHERE sucursal_id <> @principal", new { principal });

        // Con una sola activa, sin enviarlas se asigna esa
        await db.ExecuteAsync("UPDATE seg.usuario_sucursal SET activo = false WHERE usuario_id = @usuario", new { usuario });
        await db.ExecuteAsync(guardar, new { usuario, sucursales = (int[]?)null });
        Assert.Equal([principal], await db.QueryAsync<int>(asignadas, new { usuario }));

        // Con varias activas hay que elegir al menos una
        var otra = await db.CrearSucursalAsync();
        Assert.Equal("51013", (await FallaAsync(db, guardar, new { usuario, sucursales = (int[]?)null })).SqlState);
        Assert.Equal("51013", (await FallaAsync(db, guardar, new { usuario, sucursales = (int[]?)Array.Empty<int>() })).SqlState);
        Assert.Equal("51014", (await FallaAsync(db, guardar, new { usuario, sucursales = (int[]?)new[] { otra, -5 } })).SqlState);

        await db.ExecuteAsync(guardar, new { usuario, sucursales = (int[]?)new[] { otra } });
        Assert.Equal([otra], await db.QueryAsync<int>(asignadas, new { usuario }));
        var cambio = await db.ScalarAsync<string>(
            """
            SELECT detalle::text FROM seg.bitacora
            WHERE pantalla_codigo = 'SEG-02' AND entidad_id = @usuario AND detalle->>'cambio' = 'SUCURSALES'
            ORDER BY bitacora_id DESC LIMIT 1
            """, new { usuario });
        Assert.Contains("PRI", cambio);

        // Sin cambios, sin bitácora
        var antes = await db.ScalarAsync<long>("SELECT count(*) FROM seg.bitacora WHERE entidad_id = @usuario AND pantalla_codigo = 'SEG-02'", new { usuario });
        await db.ExecuteAsync(guardar, new { usuario, sucursales = (int[]?)new[] { otra } });
        Assert.Equal(antes, await db.ScalarAsync<long>("SELECT count(*) FROM seg.bitacora WHERE entidad_id = @usuario AND pantalla_codigo = 'SEG-02'", new { usuario }));
    }

    [Fact]
    public async Task Cambiar_de_sucursal_queda_en_la_bitacora_con_la_anterior_y_la_nueva()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var principal = await db.SucursalPrincipalAsync();
        var otra = await db.CrearSucursalAsync();
        var usuario = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123", sucursales: [principal, otra]);
        await db.FijarSucursalAsync(principal);

        await db.ExecuteAsync("SELECT seg.fn_sesion_cambiar_sucursal(@usuario, @otra, NULL)", new { usuario, otra });

        var (sucursal, antes, despues) = await db.QueryFirstOrDefaultAsync<(int, int, int)>(
            """
            SELECT sucursal_id, (detalle->'antes'->>'sucursalId')::int, (detalle->'despues'->>'sucursalId')::int
            FROM seg.bitacora WHERE usuario_id = @usuario AND accion = 'CAMBIAR_SUCURSAL'
            """, new { usuario });
        Assert.Equal((otra, principal, otra), (sucursal, antes, despues));
        Assert.Equal("51015", (await FallaAsync(db, "SELECT seg.fn_sesion_cambiar_sucursal(@usuario, @ajena, NULL)",
            new { usuario, ajena = await db.CrearSucursalAsync() })).SqlState);
    }

    // ---------- Bitácora e impresiones ----------

    [Fact]
    public async Task La_bitacora_guarda_la_sucursal_de_la_sesion()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var otra = await db.CrearSucursalAsync();
        await db.FijarSucursalAsync(otra);

        var id = await db.ScalarAsync<long>("SELECT seg.fn_bitacora_registrar(NULL, 'SEG-01', 'PRUEBA', 'seg.usuario', NULL, NULL, NULL)");

        Assert.Equal(otra, await db.ScalarAsync<int?>("SELECT sucursal_id FROM seg.bitacora WHERE bitacora_id = @id", new { id }));
    }

    [Fact]
    public async Task Las_impresiones_llevan_la_direccion_y_el_telefono_de_la_sucursal()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var otra = await db.CrearSucursalAsync();
        await db.ExecuteAsync("UPDATE cfg.sucursal SET direccion = 'Barrio Abajo', telefono = '2222-0000' WHERE sucursal_id = @otra", new { otra });
        var consultorio = await db.QueryFirstOrDefaultAsync<(string?, string?)>("SELECT direccion, telefonos FROM cfg.consultorio LIMIT 1");

        await db.FijarSucursalAsync(otra);
        Assert.Equal(("Barrio Abajo", "2222-0000"), await db.QueryFirstOrDefaultAsync<(string?, string?)>(
            "SELECT e->>'direccion', e->>'telefonos' FROM cli.fn_encabezado_impresion() e"));

        // Sucursal sin dirección ni teléfono: los del consultorio
        await db.ExecuteAsync("UPDATE cfg.sucursal SET direccion = NULL, telefono = NULL WHERE sucursal_id = @otra", new { otra });
        Assert.Equal(consultorio, await db.QueryFirstOrDefaultAsync<(string?, string?)>(
            "SELECT e->>'direccion', e->>'telefonos' FROM cli.fn_encabezado_impresion() e"));
    }

    [Fact]
    public async Task Las_impresiones_clinicas_llevan_la_sucursal_donde_se_emitio_el_documento()
    {
        await using var db = await DbPrueba.AbrirAsync();
        async Task<int> SucursalAsync(string direccion)
        {
            var id = await db.CrearSucursalAsync();
            await db.ExecuteAsync("UPDATE cfg.sucursal SET direccion = @direccion, telefono = '2222-0000' WHERE sucursal_id = @id",
                new { id, direccion });
            return id;
        }
        var deLaAtencion = await SucursalAsync("Barrio de la atención");
        var deLaConstancia = await SucursalAsync("Barrio de la constancia");
        var deLaSesion = await SucursalAsync("Barrio de la sesión");

        var paciente = await db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES (@n, 'Prueba', DATE '1990-05-10', 'F') RETURNING paciente_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico("pac") });
        var medico = await db.ScalarAsync<int>("INSERT INTO cat.medico (nombre) VALUES (@n) RETURNING medico_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico("med") });
        var usuario = await db.CrearUsuarioAsync(DbPrueba.NombreUnico("usr"), "Correcta123", debeCambiarContrasena: false);
        await db.ExecuteAsync("UPDATE seg.usuario SET medico_id = @medico WHERE usuario_id = @usuario", new { usuario, medico });
        var atencion = await db.ScalarAsync<int>(
            "INSERT INTO cli.atencion (sucursal_id, paciente_id, medico_id, motivo) VALUES (@deLaAtencion, @paciente, @medico, 'Control') RETURNING atencion_id",
            new { deLaAtencion, paciente, medico });
        var receta = await db.ScalarAsync<int>(
            """SELECT cli.fn_receta_crear(@atencion, '[{"medicamento":"Suero oral","indicaciones":"Libre demanda"}]', NULL, NULL)""",
            new { atencion });
        // La constancia se emite desde otra sucursal que la de la atención
        var constancia = await db.ScalarAsync<int>(
            "SELECT cli.fn_constancia_crear(@deLaConstancia, @atencion, 'CONSTANCIA', 'Hago constar.', NULL, NULL, @usuario, NULL)",
            new { deLaConstancia, atencion, usuario });

        // Se imprime todo desde una tercera sucursal
        await db.FijarSucursalAsync(deLaSesion);
        Task<string> DireccionAsync(string sql, object p) => db.ScalarAsync<string>($"SELECT ({sql})->'encabezado'->>'direccion'", p);

        Assert.Equal("Barrio de la atención", await DireccionAsync("cli.fn_receta_imprimir(@receta, NULL, NULL)", new { receta }));
        Assert.Equal("Barrio de la atención", await DireccionAsync("cli.fn_atencion_imprimir(@atencion, NULL, NULL)", new { atencion }));
        Assert.Equal("Barrio de la constancia", await DireccionAsync("cli.fn_constancia_imprimir(@constancia, NULL, NULL)", new { constancia }));
        Assert.Equal("Barrio de la sesión", await DireccionAsync(
            "cli.fn_expediente_imprimir(@paciente, cfg.fn_ahora()::date, cfg.fn_ahora()::date, NULL, NULL)", new { paciente }));

        // Sin dirección propia, la del consultorio
        await db.ExecuteAsync("UPDATE cfg.sucursal SET direccion = NULL WHERE sucursal_id = @deLaConstancia", new { deLaConstancia });
        Assert.Equal(await db.ScalarAsync<string>("SELECT direccion FROM cfg.consultorio LIMIT 1"),
            await DireccionAsync("cli.fn_constancia_imprimir(@constancia, NULL, NULL)", new { constancia }));
    }

    // ---------- Agenda y expediente ----------

    private static async Task<(int Paciente1, int Paciente2, int Medico, DateTime Lunes)> DatosAgendaAsync(DbPrueba db)
    {
        await db.ExecuteAsync(
            """
            UPDATE cfg.parametro SET valor = CASE codigo
                WHEN 'AGENDA_HORA_INICIO' THEN '08:00' WHEN 'AGENDA_HORA_FIN' THEN '17:00'
                WHEN 'AGENDA_DIAS' THEN 'LU,MA,MI,JU,VI,SA' ELSE '30' END
            WHERE codigo IN ('AGENDA_HORA_INICIO', 'AGENDA_HORA_FIN', 'AGENDA_DIAS', 'CITA_DURACION_MINUTOS')
            """);
        const string paciente =
            """
            INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo)
            VALUES ('[PRUEBA] Sucursal', @a, DATE '2000-01-01', 'F') RETURNING paciente_id
            """;
        var p1 = await db.ScalarAsync<int>(paciente, new { a = DbPrueba.NombreUnico() });
        var p2 = await db.ScalarAsync<int>(paciente, new { a = DbPrueba.NombreUnico() });
        var medico = await db.ScalarAsync<int>("INSERT INTO cat.medico (nombre) VALUES (@n) RETURNING medico_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico("med") });
        var lunes = (await db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()")).Date.AddDays(8);
        while (lunes.DayOfWeek != DayOfWeek.Monday) lunes = lunes.AddDays(1);
        return (p1, p2, medico, lunes);
    }

    private const string CrearCita = "SELECT pac.fn_cita_crear(@suc, @paciente, @medico, @inicio, 30, NULL, NULL, NULL)";

    [Fact]
    public async Task La_cita_queda_en_su_sucursal_la_agenda_filtra_y_el_cruce_del_medico_es_global()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (p1, p2, medico, lunes) = await DatosAgendaAsync(db);
        var principal = await db.SucursalPrincipalAsync();
        var otra = await db.CrearSucursalAsync();
        var inicio = lunes.AddHours(9);

        var cita = await db.ScalarAsync<int>(CrearCita, new { suc = principal, paciente = p1, medico, inicio });
        Assert.Equal(principal, await db.ScalarAsync<int>("SELECT sucursal_id FROM pac.cita WHERE cita_id = @cita", new { cita }));

        // El mismo médico a la misma hora en otra sucursal: cruce (51317); el mismo paciente con otro médico: 51318
        var ex = await FallaAsync(db, CrearCita, new { suc = otra, paciente = p2, medico, inicio = inicio.AddMinutes(10) });
        Assert.Equal("51317", ex.SqlState);
        var otroMedico = await db.ScalarAsync<int>("INSERT INTO cat.medico (nombre) VALUES (@n) RETURNING medico_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico("med") });
        ex = await FallaAsync(db, CrearCita, new { suc = otra, paciente = p1, medico = otroMedico, inicio = inicio.AddMinutes(10) });
        Assert.Equal("51318", ex.SqlState);

        // En otra hora sí, y cada agenda ve solo la suya
        var enOtra = await db.ScalarAsync<int>(CrearCita, new { suc = otra, paciente = p2, medico, inicio = inicio.AddHours(2) });
        const string agenda = "SELECT cita_id FROM pac.fn_cita_listar(@suc, @desde::date, @desde::date, @medico, NULL, NULL, 100)";
        Assert.Equal([cita], await db.QueryAsync<int>(agenda, new { suc = principal, desde = lunes, medico }));
        Assert.Equal([enOtra], await db.QueryAsync<int>(agenda, new { suc = otra, desde = lunes, medico }));

        // En una sucursal inactiva no se agenda
        await db.ExecuteAsync("UPDATE cfg.sucursal SET activo = false WHERE sucursal_id = @otra", new { otra });
        Assert.Equal("51139", (await FallaAsync(db, CrearCita, new { suc = otra, paciente = p2, medico, inicio = inicio.AddHours(4) })).SqlState);
    }

    [Fact]
    public async Task La_atencion_queda_en_la_sucursal_de_la_sesion_o_en_la_de_su_cita()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (p1, _, medico, _) = await DatosAgendaAsync(db);
        var principal = await db.SucursalPrincipalAsync();
        var otra = await db.CrearSucursalAsync();
        const string atender =
            "SELECT cli.fn_atencion_crear(@suc, @paciente, @medico, @cita, 'Control', NULL, NULL, NULL, NULL, NULL, NULL)";

        var sinCita = await db.ScalarAsync<int>(atender, new { suc = otra, paciente = p1, medico, cita = (int?)null });
        Assert.Equal(otra, await db.ScalarAsync<int>("SELECT sucursal_id FROM cli.atencion WHERE atencion_id = @sinCita", new { sinCita }));

        // Cita de hoy en Principal, atendida desde la otra sucursal: la atención queda en Principal
        var cita = await db.ScalarAsync<int>(
            """
            INSERT INTO pac.cita (sucursal_id, paciente_id, medico_id, inicio, fin)
            VALUES (@principal, @p1, @medico, cfg.fn_ahora()::date + time '00:05', cfg.fn_ahora()::date + time '00:35')
            RETURNING cita_id
            """, new { principal, p1, medico });
        var conCita = await db.ScalarAsync<int>(atender, new { suc = otra, paciente = p1, medico, cita = (int?)cita });
        Assert.Equal(principal, await db.ScalarAsync<int>("SELECT sucursal_id FROM cli.atencion WHERE atencion_id = @conCita", new { conCita }));
    }
}
