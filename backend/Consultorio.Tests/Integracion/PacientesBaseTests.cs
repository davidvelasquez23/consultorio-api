using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>Reglas de PAC-01 y PAC-02 que hace cumplir la base (todo se revierte).</summary>
public sealed class PacientesBaseTests
{
    private static async Task<PostgresException> ErrorAsync(DbPrueba db, string sql, object? p = null) =>
        await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, p));

    private static async Task<string> CodigoErrorAsync(DbPrueba db, string sql, object? p = null) =>
        (await ErrorAsync(db, sql, p)).SqlState;

    private static string Nombre(string prefijo) => "[PRUEBA] " + DbPrueba.NombreUnico(prefijo);

    private const string CrearPaciente =
        """
        SELECT pac.fn_paciente_crear(@tipo, @numero, @nombres, @apellidos, @fecha::date, @sexo, @sangre, @telefono, @correo,
                                     NULL, NULL, NULL, @rtn, @confirmar, NULL, NULL)
        """;

    private const string EditarPaciente =
        """
        SELECT pac.fn_paciente_editar(@id, @tipo, @numero, @nombres, @apellidos, @fecha::date, @sexo, @sangre, @telefono, @correo,
                                      NULL, NULL, NULL, @rtn, @confirmar, NULL, NULL)
        """;

    private static object Paciente(string? nombres = null, string apellidos = "Prueba", string fecha = "1990-05-10",
        string? tipo = null, string? numero = null, string sexo = "F", string? sangre = null, string? telefono = null,
        string? correo = null, string? rtn = null, bool confirmar = false, int? id = null) =>
        new { id, tipo, numero, nombres = nombres ?? Nombre("pac"), apellidos, fecha = DateTime.Parse(fecha), sexo, sangre,
              telefono, correo, rtn, confirmar };

    private static Task<int> PacienteAsync(DbPrueba db, string? nombres = null, string apellidos = "Prueba",
        string fecha = "1990-05-10", string? tipo = null, string? numero = null, string? telefono = null, bool confirmar = false) =>
        db.ScalarAsync<int>(CrearPaciente, Paciente(nombres, apellidos, fecha, tipo, numero, telefono: telefono, confirmar: confirmar));

    private static Task<int> MedicoAsync(DbPrueba db) =>
        db.ScalarAsync<int>("SELECT cat.fn_medico_crear('Dr.', @nombre, NULL, NULL, NULL, NULL, NULL)", new { nombre = Nombre("med") });

    /// <summary>Agenda fija dentro de la transacción: 08:00 a 17:00, lunes a sábado, citas de 30 minutos.</summary>
    private static Task AgendaFijaAsync(DbPrueba db) =>
        db.ExecuteAsync(
            """
            UPDATE cfg.parametro SET valor = CASE codigo
                WHEN 'AGENDA_HORA_INICIO' THEN '08:00' WHEN 'AGENDA_HORA_FIN' THEN '17:00'
                WHEN 'AGENDA_DIAS' THEN 'LU,MA,MI,JU,VI,SA' ELSE '30' END
            WHERE codigo IN ('AGENDA_HORA_INICIO', 'AGENDA_HORA_FIN', 'AGENDA_DIAS', 'CITA_DURACION_MINUTOS')
            """);

    /// <summary>Un día de la semana indicada, al menos 8 días en el futuro (hora de Honduras).</summary>
    private static async Task<DateTime> DiaFuturoAsync(DbPrueba db, DayOfWeek dia)
    {
        var fecha = (await db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()")).Date.AddDays(8);
        while (fecha.DayOfWeek != dia) fecha = fecha.AddDays(1);
        return fecha;
    }

    private const string CrearCita = "SELECT pac.fn_cita_crear((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @paciente, @medico, @inicio, @duracion, @motivo, NULL, NULL)";

    private static Task<int> CitaAsync(DbPrueba db, int paciente, int medico, DateTime inicio, int duracion = 30) =>
        db.ScalarAsync<int>(CrearCita, new { paciente, medico, inicio, duracion, motivo = (string?)"Control" });

    private static Task<string> CodigoCitaAsync(DbPrueba db, int paciente, int medico, DateTime inicio, int duracion = 30) =>
        CodigoErrorAsync(db, CrearCita, new { paciente, medico, inicio, duracion, motivo = (string?)null });

    /// <summary>Cita programada insertada directo (sin validar fecha): para citas de días pasados.</summary>
    private static Task<int> CitaDirectaAsync(DbPrueba db, int paciente, int medico, DateTime inicio) =>
        db.ScalarAsync<int>(
            "INSERT INTO pac.cita (sucursal_id, paciente_id, medico_id, inicio, fin) VALUES ((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @paciente, @medico, @inicio, @fin) RETURNING cita_id",
            new { paciente, medico, inicio, fin = inicio.AddMinutes(30) });

    // ---------- PAC-01: identificación ----------

    [Fact]
    public async Task La_identificacion_es_unica_por_tipo_sin_importar_guiones_ni_espacios()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await PacienteAsync(db, tipo: "IDENTIDAD", numero: "0801-1990-12345");

        Assert.Equal("51308", await CodigoErrorAsync(db, CrearPaciente, Paciente(tipo: "IDENTIDAD", numero: "0801 1990 12345")));
        // El mismo número como pasaporte es otro documento
        await PacienteAsync(db, tipo: "PASAPORTE", numero: "0801199012345");
        Assert.Equal("0801199012345", await db.ScalarAsync<string>(
            "SELECT numero_identificacion FROM pac.paciente WHERE tipo_identificacion = 'IDENTIDAD' AND numero_identificacion = '0801199012345'"));
    }

    [Fact]
    public async Task La_identificacion_es_opcional_y_valida_su_formato()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await PacienteAsync(db);
        await PacienteAsync(db); // dos sin identificación (nombres distintos)

        Assert.Equal("51302", await CodigoErrorAsync(db, CrearPaciente, Paciente(tipo: "IDENTIDAD", numero: "0801-1990-1234")));
        Assert.Equal("51302", await CodigoErrorAsync(db, CrearPaciente, Paciente(tipo: "IDENTIDAD", numero: null)));
        Assert.Equal("51302", await CodigoErrorAsync(db, CrearPaciente, Paciente(tipo: null, numero: "0801199012345")));
        Assert.Equal("51302", await CodigoErrorAsync(db, CrearPaciente, Paciente(tipo: "PASAPORTE", numero: "AB#123")));

        var id = await PacienteAsync(db, tipo: "PASAPORTE", numero: " ab-123 456 ");
        Assert.Equal("AB123456", await db.ScalarAsync<string>(
            "SELECT numero_identificacion FROM pac.paciente WHERE paciente_id = @id", new { id }));
        Assert.Equal("0801-1990-12345", await db.ScalarAsync<string>("SELECT pac.fn_identificacion_mostrar('IDENTIDAD', '0801199012345')"));
    }

    [Fact]
    public async Task Los_datos_generales_se_validan_en_la_base()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var manana = (await db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()")).Date.AddDays(1).ToString("yyyy-MM-dd");

        Assert.Equal("51305", await CodigoErrorAsync(db, CrearPaciente, Paciente(fecha: manana)));
        Assert.Equal("51305", await CodigoErrorAsync(db, CrearPaciente, Paciente(fecha: "1899-12-31")));
        Assert.Equal("51307", await CodigoErrorAsync(db, CrearPaciente, Paciente(sexo: "X")));
        Assert.Equal("51307", await CodigoErrorAsync(db, CrearPaciente, Paciente(sangre: "C+")));
        Assert.Equal("51307", await CodigoErrorAsync(db, CrearPaciente, Paciente(correo: "sin-arroba")));
        Assert.Equal("51306", await CodigoErrorAsync(db, CrearPaciente, Paciente(rtn: "0801-1990-123456")));
        Assert.Equal("51303", await CodigoErrorAsync(db, CrearPaciente, Paciente(nombres: "  ")));

        var id = await db.ScalarAsync<int>(CrearPaciente, Paciente(sangre: "ab+", correo: " Ana@Correo.HN ", rtn: "08011990123456"));
        var (sangre, correo) = (await db.QueryAsync<(string, string)>(
            "SELECT tipo_sangre, correo FROM pac.paciente WHERE paciente_id = @id", new { id }))[0];
        Assert.Equal("AB+", sangre);
        Assert.Equal("ana@correo.hn", correo);
    }

    [Fact]
    public async Task El_RTN_del_paciente_no_es_unico()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await db.ScalarAsync<int>(CrearPaciente, Paciente(rtn: "08011990123456"));
        await db.ScalarAsync<int>(CrearPaciente, Paciente(rtn: "08011990123456"));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM pac.paciente WHERE rtn = '08011990123456'"));
    }

    // ---------- PAC-01: posible duplicado ----------

    [Fact]
    public async Task Un_posible_duplicado_pide_confirmacion_y_con_ella_se_guarda()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var marca = DbPrueba.NombreUnico("dup");
        var existente = await PacienteAsync(db, nombres: $"José {marca}", apellidos: "Pérez López", fecha: "1985-03-02");

        var error = await ErrorAsync(db, CrearPaciente,
            Paciente(nombres: $"JOSE  {marca.ToUpperInvariant()}", apellidos: "perez lopez", fecha: "1985-03-02"));
        Assert.Equal("51304", error.SqlState);
        Assert.Equal("CONFIRMAR:DUPLICADO", error.Hint);
        Assert.Contains($"n.º {existente}", error.MessageText);

        // Otra fecha de nacimiento: no es duplicado
        await PacienteAsync(db, nombres: $"José {marca}", apellidos: "Pérez López", fecha: "1985-03-03");
        // Confirmado: se guarda
        var nuevo = await PacienteAsync(db, nombres: $"Jose {marca}", apellidos: "Perez Lopez", fecha: "1985-03-02", confirmar: true);
        Assert.NotEqual(existente, nuevo);

        // Editar sin cambiar nada no avisa de sí mismo, pero sí de los otros
        Assert.Equal("51304", await CodigoErrorAsync(db, EditarPaciente,
            Paciente(id: existente, nombres: $"José {marca}", apellidos: "Pérez López", fecha: "1985-03-02")));
        await db.ExecuteAsync(EditarPaciente,
            Paciente(id: existente, nombres: $"José {marca}", apellidos: "Pérez López", fecha: "1985-03-02", confirmar: true));
    }

    // ---------- PAC-01: búsqueda ----------

    [Fact]
    public async Task La_busqueda_ignora_tildes_y_encuentra_por_palabras_identificacion_o_telefono()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var marca = DbPrueba.NombreUnico("bus");
        var id = await PacienteAsync(db, nombres: $"José Antonio {marca}", apellidos: "Núñez Pérez",
            tipo: "IDENTIDAD", numero: "0801199054321", telefono: "9988-7766");

        async Task<IReadOnlyList<int>> Buscar(string texto) =>
            await db.QueryAsync<int>("SELECT paciente_id FROM pac.fn_paciente_listar(@texto, 200)", new { texto });

        Assert.Contains(id, await Buscar($"jose nunez {marca}"));
        Assert.Contains(id, await Buscar($"{marca.ToUpperInvariant()} perez"));
        Assert.Contains(id, await Buscar("0801-1990-54321"));
        Assert.Contains(id, await Buscar("08011990"));
        Assert.Contains(id, await Buscar("99887766"));
        Assert.DoesNotContain(id, await Buscar($"maria {marca}"));
    }

    [Fact]
    public async Task Crear_y_editar_pacientes_queda_en_la_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var usuario = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123");
        var nombres = Nombre("bit");
        var id = await db.ScalarAsync<int>(
            """
            SELECT pac.fn_paciente_crear(NULL, NULL, @nombres, 'Prueba', DATE '1990-01-01', 'M', NULL, NULL, NULL,
                                         NULL, NULL, NULL, NULL, false, @usuario, '10.0.0.1')
            """, new { nombres, usuario });
        const string Editar =
            """
            SELECT pac.fn_paciente_editar(@id, NULL, NULL, @nombres, 'Prueba', DATE '1990-01-01', 'M', NULL, @tel, NULL,
                                          NULL, NULL, NULL, NULL, false, @usuario, NULL)
            """;
        await db.ExecuteAsync(Editar, new { id, nombres, tel = "2222-3333", usuario });
        await db.ExecuteAsync(Editar, new { id, nombres, tel = "2222-3333", usuario }); // sin cambios: no registra

        var acciones = await db.QueryAsync<string>(
            "SELECT accion FROM seg.bitacora WHERE entidad = 'pac.paciente' AND entidad_id = @id ORDER BY bitacora_id", new { id });
        Assert.Equal(["CREAR", "EDITAR"], acciones);
    }

    // ---------- PAC-02: cruces ----------

    [Fact]
    public async Task Una_cita_no_se_cruza_con_otra_programada_del_mismo_medico()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await AgendaFijaAsync(db);
        var (p1, p2, medico) = (await PacienteAsync(db), await PacienteAsync(db), await MedicoAsync(db));
        var lunes = (await DiaFuturoAsync(db, DayOfWeek.Monday)).AddHours(9);

        await CitaAsync(db, p1, medico, lunes);
        Assert.Equal("51317", await CodigoCitaAsync(db, p2, medico, lunes.AddMinutes(15)));
        Assert.Equal("51317", await CodigoCitaAsync(db, p2, medico, lunes.AddMinutes(-15)));
        // Seguidas sí: 09:30 empieza cuando termina la anterior
        await CitaAsync(db, p2, medico, lunes.AddMinutes(30));
        await CitaAsync(db, p2, medico, lunes.AddMinutes(-30));
    }

    [Fact]
    public async Task Una_cita_no_se_cruza_con_otra_programada_del_mismo_paciente()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await AgendaFijaAsync(db);
        var (paciente, m1, m2) = (await PacienteAsync(db), await MedicoAsync(db), await MedicoAsync(db));
        var lunes = (await DiaFuturoAsync(db, DayOfWeek.Monday)).AddHours(10);

        await CitaAsync(db, paciente, m1, lunes);
        Assert.Equal("51318", await CodigoCitaAsync(db, paciente, m2, lunes.AddMinutes(10), 15));
    }

    [Fact]
    public async Task Una_cita_cancelada_o_atendida_libera_el_horario()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await AgendaFijaAsync(db);
        var (p1, p2, medico) = (await PacienteAsync(db), await PacienteAsync(db), await MedicoAsync(db));
        var lunes = (await DiaFuturoAsync(db, DayOfWeek.Monday)).AddHours(11);

        var cita = await CitaAsync(db, p1, medico, lunes);
        await db.ExecuteAsync("SELECT pac.fn_cita_cancelar(@cita, 'El paciente avisó', NULL, NULL)", new { cita });
        var otra = await CitaAsync(db, p2, medico, lunes);
        Assert.NotEqual(cita, otra);

        // Atendida (directo: una cita futura no se marca atendida desde la función)
        await db.ExecuteAsync("UPDATE pac.cita SET estado = 'ATENDIDA' WHERE cita_id = @otra", new { otra });
        await CitaAsync(db, p1, medico, lunes);
    }

    [Fact]
    public async Task La_base_impide_el_cruce_aunque_no_pase_por_la_funcion()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var (p1, p2, medico) = (await PacienteAsync(db), await PacienteAsync(db), await MedicoAsync(db));
        var inicio = new DateTime(2030, 1, 7, 9, 0, 0);
        await CitaDirectaAsync(db, p1, medico, inicio);

        var e = await ErrorAsync(db,
            "INSERT INTO pac.cita (sucursal_id, paciente_id, medico_id, inicio, fin) VALUES ((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @p2, @medico, @i, @f)",
            new { p2, medico, i = inicio.AddMinutes(10), f = inicio.AddMinutes(40) });
        Assert.Equal(PostgresErrorCodes.ExclusionViolation, e.SqlState);
        Assert.Equal("ex_cita_medico", e.ConstraintName);
    }

    // ---------- PAC-02: horario, días, pasado, médico, duración ----------

    [Fact]
    public async Task La_cita_queda_dentro_del_horario_de_la_agenda()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await AgendaFijaAsync(db);
        var (paciente, medico) = (await PacienteAsync(db), await MedicoAsync(db));
        var lunes = await DiaFuturoAsync(db, DayOfWeek.Monday);

        Assert.Equal("51316", await CodigoCitaAsync(db, paciente, medico, lunes.AddHours(7).AddMinutes(30)));
        Assert.Equal("51316", await CodigoCitaAsync(db, paciente, medico, lunes.AddHours(16).AddMinutes(45)));
        await CitaAsync(db, paciente, medico, lunes.AddHours(8));
        await CitaAsync(db, paciente, medico, lunes.AddHours(16).AddMinutes(30)); // termina 17:00
    }

    [Fact]
    public async Task No_hay_citas_en_los_dias_que_no_se_atiende()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await AgendaFijaAsync(db);
        var (paciente, medico) = (await PacienteAsync(db), await MedicoAsync(db));
        var domingo = (await DiaFuturoAsync(db, DayOfWeek.Sunday)).AddHours(9);

        var e = await ErrorAsync(db, CrearCita, new { paciente, medico, inicio = domingo, duracion = 30, motivo = (string?)null });
        Assert.Equal("51315", e.SqlState);
        Assert.Contains("domingo", e.MessageText);

        await db.ExecuteAsync("SELECT cfg.fn_parametros_guardar('[{\"codigo\":\"AGENDA_DIAS\",\"valor\":\"do,lu\"}]', NULL, NULL)");
        Assert.Equal("LU,DO", await db.ScalarAsync<string>("SELECT valor FROM cfg.parametro WHERE codigo = 'AGENDA_DIAS'"));
        await CitaAsync(db, paciente, medico, domingo);
        Assert.Equal("51315", await CodigoCitaAsync(db, paciente, medico, domingo.AddDays(-1))); // sábado ya no
    }

    [Fact]
    public async Task Los_dias_de_atencion_admiten_solo_dias_validos_y_al_menos_uno()
    {
        await using var db = await DbPrueba.AbrirAsync();
        const string Guardar = "SELECT cfg.fn_parametros_guardar(jsonb_build_array(jsonb_build_object('codigo', 'AGENDA_DIAS', 'valor', @valor)), NULL, NULL)";
        Assert.Equal("51121", await CodigoErrorAsync(db, Guardar, new { valor = "" }));
        Assert.Equal("51121", await CodigoErrorAsync(db, Guardar, new { valor = "LU,XX" }));
        await db.ExecuteAsync(Guardar, new { valor = " sa , lu,LU " });
        Assert.Equal("LU,SA", await db.ScalarAsync<string>("SELECT valor FROM cfg.parametro WHERE codigo = 'AGENDA_DIAS'"));
    }

    [Fact]
    public async Task No_se_agenda_ni_se_reprograma_en_el_pasado()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await AgendaFijaAsync(db);
        var (paciente, medico) = (await PacienteAsync(db), await MedicoAsync(db));
        var ayer = (await db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()")).Date.AddDays(-1).AddHours(9);

        Assert.Equal("51314", await CodigoCitaAsync(db, paciente, medico, ayer));

        var lunes = (await DiaFuturoAsync(db, DayOfWeek.Monday)).AddHours(9);
        var cita = await CitaAsync(db, paciente, medico, lunes);
        Assert.Equal("51314", await CodigoErrorAsync(db,
            "SELECT pac.fn_cita_reprogramar(@cita, @medico, @ayer, 30, NULL, NULL, NULL)", new { cita, medico, ayer }));
    }

    [Fact]
    public async Task Medico_inactivo_y_duracion_fuera_de_rango_se_rechazan()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await AgendaFijaAsync(db);
        var (paciente, medico) = (await PacienteAsync(db), await MedicoAsync(db));
        var lunes = (await DiaFuturoAsync(db, DayOfWeek.Monday)).AddHours(9);

        Assert.Equal("51313", await CodigoCitaAsync(db, paciente, medico, lunes, 4));
        Assert.Equal("51313", await CodigoCitaAsync(db, paciente, medico, lunes, 241));
        await CitaAsync(db, paciente, medico, lunes, 240); // 09:00 a 13:00

        await db.ExecuteAsync("SELECT cat.fn_medico_cambiar_estado(@medico, false, NULL, NULL)", new { medico });
        Assert.Equal("51311", await CodigoCitaAsync(db, paciente, medico, lunes.AddHours(5)));
    }

    // ---------- PAC-02: estados ----------

    [Fact]
    public async Task Cancelar_exige_motivo_y_una_cita_cancelada_o_atendida_ya_no_cambia()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await AgendaFijaAsync(db);
        var (paciente, medico) = (await PacienteAsync(db), await MedicoAsync(db));
        var lunes = (await DiaFuturoAsync(db, DayOfWeek.Monday)).AddHours(9);
        var cita = await CitaAsync(db, paciente, medico, lunes);

        Assert.Equal("51320", await CodigoErrorAsync(db, "SELECT pac.fn_cita_cancelar(@cita, '  ', NULL, NULL)", new { cita }));
        await db.ExecuteAsync("SELECT pac.fn_cita_cancelar(@cita, 'Viajó', NULL, NULL)", new { cita });
        Assert.Equal("Viajó", await db.ScalarAsync<string>("SELECT motivo_cancelacion FROM pac.cita WHERE cita_id = @cita", new { cita }));

        Assert.Equal("51319", await CodigoErrorAsync(db, "SELECT pac.fn_cita_cancelar(@cita, 'Otra vez', NULL, NULL)", new { cita }));
        Assert.Equal("51319", await CodigoErrorAsync(db, "SELECT pac.fn_cita_atender(@cita, NULL, NULL)", new { cita }));
        Assert.Equal("51319", await CodigoErrorAsync(db,
            "SELECT pac.fn_cita_reprogramar(@cita, @medico, @inicio, 30, NULL, NULL, NULL)",
            new { cita, medico, inicio = lunes.AddHours(1) }));

        // Atendida tampoco cambia
        var ayer = (await db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()")).Date.AddDays(-1).AddHours(9);
        var pasada = await CitaDirectaAsync(db, paciente, medico, ayer);
        await db.ExecuteAsync("SELECT pac.fn_cita_atender(@pasada, NULL, NULL)", new { pasada });
        Assert.Equal("51319", await CodigoErrorAsync(db, "SELECT pac.fn_cita_cancelar(@pasada, 'No', NULL, NULL)", new { pasada }));
    }

    [Fact]
    public async Task Una_cita_de_un_dia_futuro_no_se_marca_atendida()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await AgendaFijaAsync(db);
        var (paciente, medico) = (await PacienteAsync(db), await MedicoAsync(db));
        var cita = await CitaAsync(db, paciente, medico, (await DiaFuturoAsync(db, DayOfWeek.Monday)).AddHours(9));
        Assert.Equal("51321", await CodigoErrorAsync(db, "SELECT pac.fn_cita_atender(@cita, NULL, NULL)", new { cita }));
    }

    [Fact]
    public async Task Reprogramar_valida_como_una_cita_nueva_sin_cruzarse_consigo_misma()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await AgendaFijaAsync(db);
        var (p1, p2, medico) = (await PacienteAsync(db), await PacienteAsync(db), await MedicoAsync(db));
        var lunes = (await DiaFuturoAsync(db, DayOfWeek.Monday)).AddHours(9);
        var cita = await CitaAsync(db, p1, medico, lunes);
        await CitaAsync(db, p2, medico, lunes.AddHours(1));

        const string Reprogramar = "SELECT pac.fn_cita_reprogramar(@cita, @medico, @inicio, @duracion, @motivo, NULL, NULL)";
        // Se corre 15 minutos sobre su propio horario: no choca consigo misma
        await db.ExecuteAsync(Reprogramar, new { cita, medico, inicio = lunes.AddMinutes(15), duracion = 30, motivo = "Control" });
        // Hacia la cita de p2: choca
        Assert.Equal("51317", await CodigoErrorAsync(db, Reprogramar,
            new { cita, medico, inicio = lunes.AddMinutes(45), duracion = 30, motivo = "Control" }));
        // Una cita vencida (de ayer) aún se puede cambiar de motivo sin validar el horario
        var ayer = (await db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()")).Date.AddDays(-1).AddHours(9);
        var vencida = await CitaDirectaAsync(db, p1, medico, ayer);
        await db.ExecuteAsync(Reprogramar, new { cita = vencida, medico, inicio = ayer, duracion = 30, motivo = "Llamar" });
        Assert.Equal("Llamar", await db.ScalarAsync<string>("SELECT motivo FROM pac.cita WHERE cita_id = @vencida", new { vencida }));
    }

    [Fact]
    public async Task Las_citas_quedan_en_la_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await AgendaFijaAsync(db);
        var (paciente, medico) = (await PacienteAsync(db), await MedicoAsync(db));
        var lunes = (await DiaFuturoAsync(db, DayOfWeek.Monday)).AddHours(9);
        var cita = await CitaAsync(db, paciente, medico, lunes);
        await db.ExecuteAsync("SELECT pac.fn_cita_reprogramar(@cita, @medico, @inicio, 30, 'Control', NULL, NULL)",
            new { cita, medico, inicio = lunes.AddHours(2) });
        await db.ExecuteAsync("SELECT pac.fn_cita_reprogramar(@cita, @medico, @inicio, 30, 'Dolor', NULL, NULL)",
            new { cita, medico, inicio = lunes.AddHours(2) });
        await db.ExecuteAsync("SELECT pac.fn_cita_cancelar(@cita, 'Viajó', NULL, NULL)", new { cita });

        var acciones = await db.QueryAsync<string>(
            "SELECT accion FROM seg.bitacora WHERE entidad = 'pac.cita' AND entidad_id = @cita ORDER BY bitacora_id", new { cita });
        Assert.Equal(["CREAR", "REPROGRAMAR", "EDITAR", "CANCELAR"], acciones);
    }
}
