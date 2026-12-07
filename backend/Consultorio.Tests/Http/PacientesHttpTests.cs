using System.Net;
using System.Text.Json;
using Consultorio.Tests.Infraestructura;

namespace Consultorio.Tests.Http;

/// <summary>PAC-01 y PAC-02 por HTTP, con la API dentro de la transacción de la prueba.</summary>
public sealed class PacientesHttpTests
{
    private const string Contrasena = "Correcta123";

    private static async Task<(HttpClient Cliente, string Token, int UsuarioId)> EntrarAsync(DbPrueba db, ApiFactory api, int rolId)
    {
        var usuario = DbPrueba.NombreUnico();
        var id = await db.CrearUsuarioAsync(usuario, Contrasena, rolId, debeCambiarContrasena: false);
        var cliente = api.CreateClient();
        return (cliente, await cliente.TokenAsync(usuario, Contrasena), id);
    }

    private static async Task<(HttpClient Cliente, string Token, int UsuarioId)> AdminAsync(DbPrueba db, ApiFactory api) =>
        await EntrarAsync(db, api, await db.RolAdministradorAsync());

    private static async Task<(HttpClient Cliente, string Token)> ConPermisosAsync(DbPrueba db, ApiFactory api,
        params (string, string)[] permisos)
    {
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, permisos);
        var (cliente, token, _) = await EntrarAsync(db, api, rol);
        return (cliente, token);
    }

    private static string Nombre(string prefijo) => "[PRUEBA] " + DbPrueba.NombreUnico(prefijo);

    private static async Task<JsonElement> DataAsync(HttpResponseMessage r)
    {
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await r.JsonAsync()).GetProperty("data");
    }

    private static object Paciente(string nombres, string apellidos = "Prueba", string fecha = "1990-05-10",
        bool confirmarDuplicado = false) =>
        new { nombres, apellidos, fechaNacimiento = fecha, sexo = "F", confirmarDuplicado };

    private static Task AgendaFijaAsync(DbPrueba db) =>
        db.ExecuteAsync(
            """
            UPDATE cfg.parametro SET valor = CASE codigo
                WHEN 'AGENDA_HORA_INICIO' THEN '08:00' WHEN 'AGENDA_HORA_FIN' THEN '17:00'
                WHEN 'AGENDA_DIAS' THEN 'LU,MA,MI,JU,VI,SA' ELSE '30' END
            WHERE codigo IN ('AGENDA_HORA_INICIO', 'AGENDA_HORA_FIN', 'AGENDA_DIAS', 'CITA_DURACION_MINUTOS')
            """);

    private static async Task<DateTime> LunesFuturoAsync(DbPrueba db)
    {
        var fecha = (await db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()")).Date.AddDays(8);
        while (fecha.DayOfWeek != DayOfWeek.Monday) fecha = fecha.AddDays(1);
        return fecha;
    }

    private static Task<int> MedicoAsync(DbPrueba db) =>
        db.ScalarAsync<int>("SELECT cat.fn_medico_crear('Dra.', @nombre, 'Pediatría', NULL, NULL, NULL, NULL)",
            new { nombre = Nombre("med") });

    // ---------- Permisos ----------

    [Fact]
    public async Task Con_solo_VER_no_se_crean_pacientes_ni_citas()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token) = await ConPermisosAsync(db, api, ("PAC-01", "VER"), ("PAC-02", "VER"));

        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/pac/pacientes", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await cliente.EnviarAsync(HttpMethod.Post, "/api/pac/pacientes", token, Paciente(Nombre("pac")))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.EnviarAsync(HttpMethod.Post, "/api/pac/citas", token,
            new { pacienteId = 1, medicoId = 1, inicio = "2030-01-07T09:00", duracionMinutos = 30 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await cliente.EnviarAsync(HttpMethod.Post, "/api/pac/citas/1/cancelar", token, new { motivo = "x" })).StatusCode);
    }

    [Fact]
    public async Task La_agenda_busca_pacientes_sin_exigir_PAC_01()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (admin, tokenAdmin, _) = await AdminAsync(db, api);
        var nombre = Nombre("ag");
        await DataAsync(await admin.EnviarAsync(HttpMethod.Post, "/api/pac/pacientes", tokenAdmin, Paciente(nombre)));

        var (cliente, token) = await ConPermisosAsync(db, api, ("PAC-02", "VER"));
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.GetConTokenAsync("/api/pac/pacientes", token)).StatusCode);
        var encontrados = await DataAsync(await cliente.GetConTokenAsync(
            $"/api/pac/citas/pacientes?texto={Uri.EscapeDataString(nombre)}", token));
        Assert.Equal(1, encontrados.GetProperty("items").GetArrayLength());
        Assert.Equal(20, encontrados.GetProperty("limite").GetInt32());
    }

    // ---------- PAC-01 ----------

    [Fact]
    public async Task Un_posible_duplicado_responde_409_y_con_confirmacion_se_guarda()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await AdminAsync(db, api);
        var marca = DbPrueba.NombreUnico("dup");
        var existente = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/pac/pacientes", token,
            Paciente($"María {marca}", "Gómez")));

        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/pac/pacientes", token, Paciente($"maria {marca}", "GOMEZ"));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var json = await r.JsonAsync();
        Assert.Equal("DUPLICADO", json.GetProperty("data").GetProperty("confirmacion").GetString());
        Assert.Contains($"n.º {existente.GetProperty("pacienteId").GetInt32()}", json.GetProperty("message").GetString());

        var nuevo = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/pac/pacientes", token,
            Paciente($"maria {marca}", "GOMEZ", confirmarDuplicado: true)));
        Assert.NotEqual(existente.GetProperty("pacienteId").GetInt32(), nuevo.GetProperty("pacienteId").GetInt32());
    }

    [Fact]
    public async Task Paciente_completo_se_guarda_y_devuelve_la_identidad_con_guiones()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await AdminAsync(db, api);

        var p = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/pac/pacientes", token, new
        {
            tipoIdentificacion = "IDENTIDAD", numeroIdentificacion = "0801-1995-77777", nombres = Nombre("pac"),
            apellidos = "Prueba", fechaNacimiento = "1995-02-01", sexo = "M", tipoSangre = "O-", telefono = "9999-0000",
            correo = "pac@correo.hn", direccion = "Tegucigalpa", contactoEmergenciaNombre = "Madre",
            contactoEmergenciaTelefono = "8888-0000", rtn = "08011995777771"
        }));
        Assert.Equal("0801199577777", p.GetProperty("numeroIdentificacion").GetString());
        Assert.Equal("0801-1995-77777", p.GetProperty("identificacion").GetString());
        Assert.Equal("1995-02-01", p.GetProperty("fechaNacimiento").GetString());
        Assert.Equal("O-", p.GetProperty("tipoSangre").GetString());

        var id = p.GetProperty("pacienteId").GetInt32();
        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/pac/pacientes", token, new
        {
            tipoIdentificacion = "IDENTIDAD", numeroIdentificacion = "0801199577777", nombres = Nombre("pac"),
            apellidos = "Otro", fechaNacimiento = "1980-01-01", sexo = "F"
        });
        Assert.Equal((HttpStatusCode)422, r.StatusCode);
        Assert.Contains("0801-1995-77777", (await r.JsonAsync()).GetProperty("message").GetString());

        var editado = await DataAsync(await cliente.EnviarAsync(HttpMethod.Put, $"/api/pac/pacientes/{id}", token, new
        {
            nombres = p.GetProperty("nombres").GetString(), apellidos = "Prueba", fechaNacimiento = "1995-02-01", sexo = "M"
        }));
        Assert.Equal(JsonValueKind.Null, editado.GetProperty("identificacion").ValueKind);
    }

    [Fact]
    public async Task Datos_mal_formados_del_paciente_dan_400_con_los_mensajes()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await AdminAsync(db, api);

        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/pac/pacientes", token, new
        {
            tipoIdentificacion = "CEDULA", nombres = "", apellidos = "X", sexo = "X", tipoSangre = "C+", correo = "malo"
        });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var errores = (await r.JsonAsync()).GetProperty("errors").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("El tipo de identificación debe ser IDENTIDAD o PASAPORTE.", errores);
        Assert.Contains("Los nombres son obligatorios.", errores);
        Assert.Contains("La fecha de nacimiento es obligatoria.", errores);
        Assert.Contains("El sexo debe ser F o M.", errores);
        Assert.Contains("El tipo de sangre debe ser A+, A-, B+, B-, AB+, AB-, O+ u O-.", errores);
        Assert.Contains("El correo no tiene un formato válido.", errores);
    }

    [Fact]
    public async Task El_listado_de_pacientes_tiene_tope_de_200()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var marca = DbPrueba.NombreUnico("tope");
        await db.ExecuteAsync(
            """
            INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo)
            SELECT @marca || ' ' || i, 'Tope', DATE '2000-01-01', 'F' FROM generate_series(1, 201) i
            """, new { marca });
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await AdminAsync(db, api);

        var l = await DataAsync(await cliente.GetConTokenAsync($"/api/pac/pacientes?texto={marca}", token));
        Assert.Equal(200, l.GetProperty("items").GetArrayLength());
        Assert.Equal(201, l.GetProperty("totalFilas").GetInt32());
        Assert.True(l.GetProperty("truncado").GetBoolean());
    }

    // ---------- PAC-02 ----------

    [Fact]
    public async Task Las_opciones_traen_horario_dias_y_el_medico_ligado_al_usuario()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await AgendaFijaAsync(db);
        await using var api = new ApiFactory(db);
        var (cliente, token, usuarioId) = await AdminAsync(db, api);
        var medico = await MedicoAsync(db);
        await db.ExecuteAsync("SELECT seg.fn_usuario_medico_ligar(@usuarioId, @medico, NULL, NULL)", new { usuarioId, medico });

        var o = await DataAsync(await cliente.GetConTokenAsync("/api/pac/citas/opciones", token));
        Assert.Equal("08:00", o.GetProperty("horaInicio").GetString());
        Assert.Equal("17:00", o.GetProperty("horaFin").GetString());
        Assert.Equal(30, o.GetProperty("duracionMinutos").GetInt32());
        Assert.Equal(["LU", "MA", "MI", "JU", "VI", "SA"], o.GetProperty("dias").EnumerateArray().Select(d => d.GetString()!));
        Assert.Equal(medico, o.GetProperty("medicoIdUsuario").GetInt32());
        Assert.Contains(o.GetProperty("medicos").EnumerateArray(), m => m.GetProperty("medicoId").GetInt32() == medico);
    }

    [Fact]
    public async Task Agendar_reprogramar_y_cancelar_con_motivo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await AgendaFijaAsync(db);
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await AdminAsync(db, api);
        var paciente = (await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/pac/pacientes", token,
            Paciente(Nombre("pac"))))).GetProperty("pacienteId").GetInt32();
        var medico = await MedicoAsync(db);
        var lunes = await LunesFuturoAsync(db);
        var dia = lunes.ToString("yyyy-MM-dd");

        var cita = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/pac/citas", token,
            new { pacienteId = paciente, medicoId = medico, inicio = $"{dia}T09:00", duracionMinutos = 45, motivo = "Control" }));
        var id = cita.GetProperty("citaId").GetInt32();
        Assert.Equal($"{dia}T09:45:00", cita.GetProperty("fin").GetString());
        Assert.Equal("PROGRAMADA", cita.GetProperty("estado").GetString());

        var semana = await DataAsync(await cliente.GetConTokenAsync(
            $"/api/pac/citas?desde={dia}&hasta={lunes.AddDays(6):yyyy-MM-dd}&medicoId={medico}", token));
        Assert.Equal(1, semana.GetProperty("items").GetArrayLength());

        var movida = await DataAsync(await cliente.EnviarAsync(HttpMethod.Put, $"/api/pac/citas/{id}", token,
            new { medicoId = medico, inicio = $"{dia}T10:00", duracionMinutos = 30, motivo = "Control" }));
        Assert.Equal($"{dia}T10:00:00", movida.GetProperty("inicio").GetString());

        // Atender una cita futura: regla de la base (422)
        var atender = await cliente.EnviarAsync(HttpMethod.Post, $"/api/pac/citas/{id}/atender", token);
        Assert.Equal((HttpStatusCode)422, atender.StatusCode);

        // Cancelar exige motivo
        var sinMotivo = await cliente.EnviarAsync(HttpMethod.Post, $"/api/pac/citas/{id}/cancelar", token, new { motivo = "" });
        Assert.Equal(HttpStatusCode.BadRequest, sinMotivo.StatusCode);
        var cancelada = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/pac/citas/{id}/cancelar", token,
            new { motivo = "Se fue de viaje" }));
        Assert.Equal("CANCELADA", cancelada.GetProperty("estado").GetString());
        Assert.Equal("Se fue de viaje", cancelada.GetProperty("motivoCancelacion").GetString());

        var otraVez = await cliente.EnviarAsync(HttpMethod.Post, $"/api/pac/citas/{id}/cancelar", token, new { motivo = "Otra" });
        Assert.Equal((HttpStatusCode)422, otraVez.StatusCode);
        Assert.Equal("51319", (await otraVez.JsonAsync()).GetProperty("data").GetProperty("codigo").GetString());
    }

    [Fact]
    public async Task El_listado_de_citas_exige_un_rango_valido_y_la_hora_va_sin_zona()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await AdminAsync(db, api);

        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetConTokenAsync("/api/pac/citas", token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await cliente.GetConTokenAsync("/api/pac/citas?desde=2030-01-10&hasta=2030-01-01", token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await cliente.GetConTokenAsync("/api/pac/citas?desde=2030-01-01&hasta=2030-02-01", token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await cliente.GetConTokenAsync("/api/pac/citas?desde=2030-01-01&hasta=2030-01-31", token)).StatusCode);

        var conZona = await cliente.EnviarAsync(HttpMethod.Post, "/api/pac/citas", token,
            new { pacienteId = 1, medicoId = 1, inicio = "2030-01-07T09:00:00Z", duracionMinutos = 30 });
        Assert.Equal(HttpStatusCode.BadRequest, conZona.StatusCode);
    }
}
