using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Fase 9A: notas aclaratorias, constancias e incapacidades (CLI-02, IMP-04). Reglas que hace cumplir la base
/// (todo se revierte).
/// </summary>
public sealed class NotasConstanciasBaseTests
{
    private static async Task<string> CodigoErrorAsync(DbPrueba db, string sql, object? p = null) =>
        (await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, p))).SqlState;

    private static string Nombre(string prefijo) => "[PRUEBA] " + DbPrueba.NombreUnico(prefijo);

    private static Task<int> PacienteAsync(DbPrueba db) =>
        db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES (@n, 'Prueba', DATE '1990-05-10', 'F') RETURNING paciente_id",
            new { n = Nombre("pac") });

    private static Task<int> MedicoAsync(DbPrueba db, bool activo = true) =>
        db.ScalarAsync<int>("INSERT INTO cat.medico (nombre, activo) VALUES (@n, @activo) RETURNING medico_id",
            new { n = Nombre("med"), activo });

    private static async Task<int> AdminAsync(DbPrueba db) =>
        await db.CrearUsuarioAsync(DbPrueba.NombreUnico("adm"), "Correcta123", await db.RolAdministradorAsync(), false);

    /// <summary>Usuario de Recepción (no administrador), ligado al médico si se indica.</summary>
    private static async Task<int> UsuarioAsync(DbPrueba db, int? medicoId = null)
    {
        var id = await db.CrearUsuarioAsync(DbPrueba.NombreUnico("usr"), "Correcta123", debeCambiarContrasena: false);
        if (medicoId is not null)
            await db.ExecuteAsync("UPDATE seg.usuario SET medico_id = @medicoId WHERE usuario_id = @id", new { id, medicoId });
        return id;
    }

    /// <summary>Atención del médico, de hace <paramref name="diasAtras"/> días (0 = hoy).</summary>
    private static async Task<int> AtencionAsync(DbPrueba db, int paciente, int medico, int diasAtras = 0)
    {
        var id = await db.ScalarAsync<int>(
            "INSERT INTO cli.atencion (sucursal_id, paciente_id, medico_id, motivo, diagnostico) VALUES ((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @paciente, @medico, 'Control', 'Diagnóstico secreto') RETURNING atencion_id",
            new { paciente, medico });
        if (diasAtras > 0)
            await db.ExecuteAsync("UPDATE cli.atencion SET fecha = fecha - make_interval(days => @diasAtras) WHERE atencion_id = @id",
                new { id, diasAtras });
        return id;
    }

    private static async Task<DateTime> FechaAtencionAsync(DbPrueba db, int atencion) =>
        (await db.ScalarAsync<DateTime>("SELECT fecha FROM cli.atencion WHERE atencion_id = @atencion", new { atencion })).Date;

    private const string CrearNota = "SELECT cli.fn_nota_crear(@atencion, @texto, @usuario, NULL)";

    private const string CrearConstancia =
        "SELECT cli.fn_constancia_crear((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @atencion, @tipo, @texto, @dias, @inicio::date, @usuario, NULL)";

    private static object Constancia(int atencion, int usuario, string tipo = "CONSTANCIA", string? texto = "Hago constar que asistió.",
        int? dias = null, DateTime? inicio = null) => new { atencion, usuario, tipo, texto, dias, inicio };

    private static object Incapacidad(int atencion, int usuario, int? dias = 3, DateTime? inicio = null, string? texto = null) =>
        Constancia(atencion, usuario, "INCAPACIDAD", texto, dias, inicio);

    // ---------- Paciente inactivo (Fase 9D, V052) ----------

    [Fact]
    public async Task Un_paciente_inactivo_recibe_notas_y_constancias_pero_no_incapacidades_ni_antecedentes_nuevos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var usuario = await UsuarioAsync(db, medico);
        var hoy = await AtencionAsync(db, paciente, medico);
        var ayer = await AtencionAsync(db, paciente, medico, 1);
        const string CrearAntecedente = "SELECT cli.fn_antecedente_crear(@paciente, 'ALERGIA', 'Penicilina', NULL, @usuario, NULL)";
        var antecedente = await db.ScalarAsync<int>(CrearAntecedente, new { paciente, usuario });
        var incapacidad = await db.ScalarAsync<int>(CrearConstancia, Incapacidad(hoy, usuario));

        await EstadoPaciente.CambiarAsync(db, paciente, false);
        Assert.Equal("51324", await CodigoErrorAsync(db, CrearAntecedente, new { paciente, usuario }));
        Assert.Equal("51324", await CodigoErrorAsync(db, CrearConstancia, Incapacidad(hoy, usuario)));

        // Se permiten la nota aclaratoria y la constancia común
        await db.ExecuteAsync(CrearNota, new { atencion = ayer, texto = "Aclaración", usuario });
        await db.ExecuteAsync(CrearConstancia, Constancia(hoy, usuario));

        // El antecedente existente se edita y se marca como no vigente; la incapacidad existente se anula
        const string EditarAntecedente =
            "SELECT cli.fn_antecedente_editar(@antecedente, 'ALERGIA', 'Penicilina y derivados', NULL, @vigente, @usuario, NULL)";
        await db.ExecuteAsync(EditarAntecedente, new { antecedente, vigente = true, usuario });
        await db.ExecuteAsync(EditarAntecedente, new { antecedente, vigente = false, usuario });
        Assert.False(await db.ScalarAsync<bool>("SELECT vigente FROM cli.antecedente WHERE antecedente_id = @antecedente", new { antecedente }));
        await db.ExecuteAsync("SELECT cli.fn_constancia_anular(@incapacidad, 'Error', @usuario, NULL)", new { incapacidad, usuario });

        // Reactivado, vuelve a recibir las dos
        await EstadoPaciente.CambiarAsync(db, paciente, true, "Volvió");
        await db.ExecuteAsync(CrearAntecedente, new { paciente, usuario });
        await db.ExecuteAsync(CrearConstancia, Incapacidad(hoy, usuario));
    }

    // ---------- Notas aclaratorias ----------

    [Fact]
    public async Task La_nota_es_solo_para_dias_anteriores_por_el_medico_de_la_atencion_o_el_administrador()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var otroMedico = await MedicoAsync(db);
        var suyo = await UsuarioAsync(db, medico);
        var otro = await UsuarioAsync(db, otroMedico);
        var recepcion = await UsuarioAsync(db);
        var admin = await AdminAsync(db);
        var hoy = await AtencionAsync(db, paciente, medico);
        var ayer = await AtencionAsync(db, paciente, medico, 1);

        Assert.Equal("51410", await CodigoErrorAsync(db, CrearNota, new { atencion = -1, texto = "x", usuario = suyo }));
        Assert.Equal("51450", await CodigoErrorAsync(db, CrearNota, new { atencion = hoy, texto = "x", usuario = suyo }));
        Assert.Equal("51450", await CodigoErrorAsync(db, CrearNota, new { atencion = hoy, texto = "x", usuario = admin }));
        Assert.Equal("51451", await CodigoErrorAsync(db, CrearNota, new { atencion = ayer, texto = "x", usuario = otro }));
        Assert.Equal("51451", await CodigoErrorAsync(db, CrearNota, new { atencion = ayer, texto = "x", usuario = recepcion }));
        Assert.Equal("51452", await CodigoErrorAsync(db, CrearNota, new { atencion = ayer, texto = "   ", usuario = suyo }));
        Assert.Equal("51452", await CodigoErrorAsync(db, CrearNota, new { atencion = ayer, texto = new string('a', 2001), usuario = suyo }));

        var nota = await db.ScalarAsync<int>(CrearNota, new { atencion = ayer, texto = "  Aclaración del médico  ", usuario = suyo });
        await db.ExecuteAsync(CrearNota, new { atencion = ayer, texto = "Aclaración del administrador", usuario = admin });

        var notas = await db.QueryAsync<(int Id, string Texto, string Autor)>(
            "SELECT nota_aclaratoria_id, texto, autor FROM cli.fn_nota_listar(@ayer)", new { ayer });
        Assert.Equal(2, notas.Count);
        Assert.Equal((nota, "Aclaración del médico"), (notas[0].Id, notas[0].Texto));
        Assert.Equal(medico, await db.ScalarAsync<int>("SELECT medico_id FROM cli.nota_aclaratoria WHERE nota_aclaratoria_id = @nota", new { nota }));
        Assert.Equal(await db.ScalarAsync<string>("SELECT nombre_completo FROM seg.usuario WHERE usuario_id = @admin", new { admin }), notas[1].Autor);

        // Bitácora CLI-02 CREAR: sin el texto
        var detalle = await db.ScalarAsync<string>(
            "SELECT detalle::text FROM seg.bitacora WHERE entidad = 'cli.nota_aclaratoria' AND entidad_id = @nota AND pantalla_codigo = 'CLI-02' AND accion = 'CREAR'",
            new { nota });
        Assert.Contains($"\"atencionId\": {ayer}", detalle);
        Assert.DoesNotContain("Aclaración", detalle);
    }

    [Fact]
    public async Task La_nota_no_se_edita_ni_se_borra()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var atencion = await AtencionAsync(db, paciente, medico, 2);
        var nota = await db.ScalarAsync<int>(CrearNota, new { atencion, texto = "Nota", usuario = await UsuarioAsync(db, medico) });

        Assert.Equal("51453", await CodigoErrorAsync(db, "UPDATE cli.nota_aclaratoria SET texto = 'Otra' WHERE nota_aclaratoria_id = @nota", new { nota }));
        Assert.Equal("51453", await CodigoErrorAsync(db, "DELETE FROM cli.nota_aclaratoria WHERE nota_aclaratoria_id = @nota", new { nota }));
    }

    [Fact]
    public async Task Las_notas_salen_en_IMP02_IMP03_y_el_historial()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var usuario = await UsuarioAsync(db, medico);
        var atencion = await AtencionAsync(db, paciente, medico, 3);
        await db.ExecuteAsync(CrearNota, new { atencion, texto = "Primera aclaración", usuario });
        await db.ExecuteAsync(CrearNota, new { atencion, texto = "Segunda aclaración", usuario });

        var imp02 = JsonDocument.Parse(await db.ScalarAsync<string>("SELECT cli.fn_atencion_imprimir(@atencion, NULL, NULL)::text", new { atencion }))
            .RootElement.GetProperty("atencion").GetProperty("notas");
        Assert.Equal(["Primera aclaración", "Segunda aclaración"], imp02.EnumerateArray().Select(n => n.GetProperty("texto").GetString()));
        Assert.False(string.IsNullOrEmpty(imp02[0].GetProperty("autor").GetString()));

        var imp03 = JsonDocument.Parse(await db.ScalarAsync<string>(
            "SELECT cli.fn_expediente_imprimir(@paciente, cfg.fn_ahora()::date - 30, cfg.fn_ahora()::date, NULL, NULL)::text", new { paciente })).RootElement;
        Assert.Equal(2, imp03.GetProperty("atenciones")[0].GetProperty("notas").GetArrayLength());

        var eventos = await db.QueryAsync<(string Tipo, int Referencia, string Detalle)>(
            "SELECT tipo, referencia_id, detalle FROM cli.fn_historial_listar(@paciente, cfg.fn_ahora()::date - 30, cfg.fn_ahora()::date, 100, false, false) WHERE tipo = 'NOTA'",
            new { paciente });
        Assert.Equal(2, eventos.Count);
        Assert.All(eventos, e => Assert.Equal(atencion, e.Referencia));
    }

    // ---------- Constancias ----------

    [Fact]
    public async Task La_constancia_la_emite_un_medico_ligado_y_activo_a_su_nombre_sobre_cualquier_atencion()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var otroMedico = await MedicoAsync(db);
        var inactivo = await MedicoAsync(db);
        var otro = await UsuarioAsync(db, otroMedico);
        var conInactivo = await UsuarioAsync(db, inactivo);
        await db.ExecuteAsync("UPDATE cat.medico SET activo = false WHERE medico_id = @inactivo", new { inactivo });
        var recepcion = await UsuarioAsync(db);
        var admin = await AdminAsync(db);
        // Constancia común: sin límite de fecha de la atención
        var antigua = await AtencionAsync(db, paciente, medico, 400);

        Assert.Equal("51455", await CodigoErrorAsync(db, CrearConstancia, Constancia(antigua, recepcion)));
        Assert.Equal("51455", await CodigoErrorAsync(db, CrearConstancia, Constancia(antigua, admin)));
        Assert.Equal("51455", await CodigoErrorAsync(db, CrearConstancia, Constancia(antigua, conInactivo)));
        Assert.Equal("51410", await CodigoErrorAsync(db, CrearConstancia, Constancia(-1, otro)));
        Assert.Equal("51457", await CodigoErrorAsync(db, CrearConstancia, Constancia(antigua, otro, tipo: "RECETA")));
        Assert.Equal("51458", await CodigoErrorAsync(db, CrearConstancia, Constancia(antigua, otro, texto: "  ")));
        Assert.Equal("51458", await CodigoErrorAsync(db, CrearConstancia, Constancia(antigua, otro, texto: new string('a', 2001))));

        // Otro médico (no el de la atención) la emite, a su nombre; días e inicio se ignoran
        var id = await db.ScalarAsync<int>(CrearConstancia, Constancia(antigua, otro, tipo: "constancia", dias: 5, inicio: DateTime.Today));
        var c = await db.QueryFirstOrDefaultAsync<(string Tipo, int Medico, int Paciente, short? Dias, DateTime? Inicio, string Texto)>(
            "SELECT tipo, medico_id, paciente_id, dias_reposo, fecha_inicio, texto FROM cli.constancia WHERE constancia_id = @id", new { id });
        Assert.Equal(("CONSTANCIA", otroMedico, paciente, (short?)null, (DateTime?)null, "Hago constar que asistió."), c);

        // Bitácora CLI-02 CREAR: número y tipo, sin el texto
        var detalle = await db.ScalarAsync<string>(
            "SELECT detalle::text FROM seg.bitacora WHERE entidad = 'cli.constancia' AND entidad_id = @id AND accion = 'CREAR' AND pantalla_codigo = 'CLI-02'",
            new { id });
        Assert.Contains("\"tipo\": \"CONSTANCIA\"", detalle);
        Assert.DoesNotContain("Hago constar", detalle);
    }

    [Fact]
    public async Task La_incapacidad_es_del_medico_de_la_atencion_de_los_ultimos_7_dias_y_de_1_a_90_dias()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var suyo = await UsuarioAsync(db, medico);
        var otro = await UsuarioAsync(db, await MedicoAsync(db));
        var hace7 = await AtencionAsync(db, paciente, medico, 7);
        var hace8 = await AtencionAsync(db, paciente, medico, 8);
        var hoy = await AtencionAsync(db, paciente, medico);
        var fecha = await FechaAtencionAsync(db, hace7);

        Assert.Equal("51456", await CodigoErrorAsync(db, CrearConstancia, Incapacidad(hoy, otro)));
        Assert.Equal("51459", await CodigoErrorAsync(db, CrearConstancia, Incapacidad(hace8, suyo)));
        Assert.Equal("51460", await CodigoErrorAsync(db, CrearConstancia, Incapacidad(hace7, suyo, dias: 0)));
        Assert.Equal("51460", await CodigoErrorAsync(db, CrearConstancia, Incapacidad(hace7, suyo, dias: 91)));
        Assert.Equal("51460", await CodigoErrorAsync(db, CrearConstancia, Incapacidad(hace7, suyo, dias: null)));
        Assert.Equal("51461", await CodigoErrorAsync(db, CrearConstancia, Incapacidad(hace7, suyo, inicio: fecha.AddDays(-1))));
        Assert.Equal("51461", await CodigoErrorAsync(db, CrearConstancia, Incapacidad(hace7, suyo, inicio: fecha.AddDays(8))));

        // Inicio por omisión: la fecha de la atención; fin = inicio + días − 1
        var una = await db.ScalarAsync<int>(CrearConstancia, Incapacidad(hace7, suyo, dias: 1));
        var noventa = await db.ScalarAsync<int>(CrearConstancia, Incapacidad(hace7, suyo, dias: 90, inicio: fecha.AddDays(7), texto: "Reposo absoluto"));
        const string Fechas = "SELECT fecha_inicio, fecha_fin, texto FROM cli.constancia WHERE constancia_id = @id";
        Assert.Equal((fecha, fecha, (string?)null), await db.QueryFirstOrDefaultAsync<(DateTime, DateTime, string?)>(Fechas, new { id = una }));
        Assert.Equal((fecha.AddDays(7), fecha.AddDays(96), (string?)"Reposo absoluto"),
            await db.QueryFirstOrDefaultAsync<(DateTime, DateTime, string?)>(Fechas, new { id = noventa }));
    }

    [Fact]
    public async Task Las_acciones_de_la_atencion_coinciden_con_las_reglas()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var suyo = await UsuarioAsync(db, medico);
        var otro = await UsuarioAsync(db, await MedicoAsync(db));
        var recepcion = await UsuarioAsync(db);
        var admin = await AdminAsync(db);
        var hoy = await AtencionAsync(db, paciente, medico);
        var hace8 = await AtencionAsync(db, paciente, medico, 8);
        const string Sql = "SELECT puede_nota, puede_constancia, puede_incapacidad FROM cli.fn_atencion_acciones(@atencion, @usuario)";
        Task<(bool, bool, bool)> AccionesAsync(int atencion, int usuario) =>
            db.QueryFirstOrDefaultAsync<(bool, bool, bool)>(Sql, new { atencion, usuario });

        Assert.Equal((false, true, true), await AccionesAsync(hoy, suyo));
        Assert.Equal((true, true, false), await AccionesAsync(hace8, suyo));
        Assert.Equal((false, true, false), await AccionesAsync(hoy, otro));
        Assert.Equal((false, true, false), await AccionesAsync(hace8, otro));
        Assert.Equal((false, false, false), await AccionesAsync(hace8, recepcion));
        Assert.Equal((true, false, false), await AccionesAsync(hace8, admin));

        var (minimo, maximo) = await db.QueryFirstOrDefaultAsync<(DateTime, DateTime)>(
            "SELECT inicio_minimo, inicio_maximo FROM cli.fn_atencion_acciones(@hoy, @suyo)", new { hoy, suyo });
        var fecha = await FechaAtencionAsync(db, hoy);
        Assert.Equal((fecha, fecha.AddDays(7)), (minimo, maximo));
    }

    [Fact]
    public async Task La_constancia_se_anula_con_motivo_por_quien_la_emitio_o_el_administrador()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var suyo = await UsuarioAsync(db, medico);
        var otro = await UsuarioAsync(db, await MedicoAsync(db));
        var admin = await AdminAsync(db);
        var atencion = await AtencionAsync(db, paciente, medico);
        var primera = await db.ScalarAsync<int>(CrearConstancia, Constancia(atencion, suyo));
        var segunda = await db.ScalarAsync<int>(CrearConstancia, Incapacidad(atencion, suyo));
        const string Anular = "SELECT cli.fn_constancia_anular(@id, @motivo, @usuario, NULL)";
        const string PuedeAnular = "SELECT puede_anular FROM cli.fn_constancia_listar(NULL, NULL, 1, @id, @usuario)";

        Assert.True(await db.ScalarAsync<bool>(PuedeAnular, new { id = primera, usuario = suyo }));
        Assert.True(await db.ScalarAsync<bool>(PuedeAnular, new { id = primera, usuario = admin }));
        Assert.False(await db.ScalarAsync<bool>(PuedeAnular, new { id = primera, usuario = otro }));

        Assert.Equal("51462", await CodigoErrorAsync(db, Anular, new { id = -1, motivo = "x", usuario = suyo }));
        Assert.Equal("51465", await CodigoErrorAsync(db, Anular, new { id = primera, motivo = "x", usuario = otro }));
        Assert.Equal("51464", await CodigoErrorAsync(db, Anular, new { id = primera, motivo = "  ", usuario = suyo }));

        await db.ExecuteAsync(Anular, new { id = primera, motivo = " Datos equivocados ", usuario = suyo });
        await db.ExecuteAsync(Anular, new { id = segunda, motivo = "La pidió el paciente", usuario = admin });
        Assert.Equal("51463", await CodigoErrorAsync(db, Anular, new { id = primera, motivo = "Otra vez", usuario = suyo }));
        Assert.Equal(("ANULADA", "Datos equivocados"), await db.QueryFirstOrDefaultAsync<(string, string)>(
            "SELECT estado, motivo_anulacion FROM cli.constancia WHERE constancia_id = @primera", new { primera }));
        Assert.False(await db.ScalarAsync<bool>(PuedeAnular, new { id = primera, usuario = admin }));

        var detalle = await db.ScalarAsync<string>(
            "SELECT detalle::text FROM seg.bitacora WHERE entidad = 'cli.constancia' AND entidad_id = @segunda AND accion = 'ANULAR' AND pantalla_codigo = 'CLI-02'",
            new { segunda });
        Assert.Contains("La pidió el paciente", detalle);
    }

    [Fact]
    public async Task La_constancia_solo_pasa_de_vigente_a_anulada()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var atencion = await AtencionAsync(db, paciente, medico);
        var id = await db.ScalarAsync<int>(CrearConstancia, Constancia(atencion, await UsuarioAsync(db, medico)));

        Assert.Equal("51467", await CodigoErrorAsync(db, "UPDATE cli.constancia SET texto = 'Otro' WHERE constancia_id = @id", new { id }));
        Assert.Equal("51467", await CodigoErrorAsync(db, "DELETE FROM cli.constancia WHERE constancia_id = @id", new { id }));
        Assert.Equal("51467", await CodigoErrorAsync(db,
            "UPDATE cli.constancia SET estado = 'ANULADA', motivo_anulacion = 'x', fecha_anulacion = cfg.fn_ahora(), texto = 'Otro' WHERE constancia_id = @id",
            new { id }));
    }

    [Fact]
    public async Task La_impresion_trae_firma_y_sello_queda_en_la_bitacora_y_la_anulada_no_se_imprime()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        await db.ExecuteAsync(
            "UPDATE cat.medico SET firma = '\\x89504e47'::bytea, firma_tipo_mime = 'image/png', sello = '\\xffd8ff'::bytea, sello_tipo_mime = 'image/jpeg' WHERE medico_id = @medico",
            new { medico });
        var usuario = await UsuarioAsync(db, medico);
        var atencion = await AtencionAsync(db, paciente, medico);
        var id = await db.ScalarAsync<int>(CrearConstancia, Incapacidad(atencion, usuario, dias: 3, texto: "Reposo"));
        const string Imprimir = "SELECT cli.fn_constancia_imprimir(@id, @usuario, NULL)::text";

        var imp = JsonDocument.Parse(await db.ScalarAsync<string>(Imprimir, new { id, usuario })).RootElement;
        Assert.Equal("INCAPACIDAD", imp.GetProperty("constancia").GetProperty("tipo").GetString());
        Assert.Equal(3, imp.GetProperty("constancia").GetProperty("diasReposo").GetInt32());
        Assert.Equal("image/png", imp.GetProperty("medico").GetProperty("firma").GetProperty("tipoMime").GetString());
        Assert.Equal("image/jpeg", imp.GetProperty("medico").GetProperty("sello").GetProperty("tipoMime").GetString());
        Assert.True(imp.GetProperty("paciente").TryGetProperty("nombre", out _));
        Assert.True(imp.TryGetProperty("encabezado", out _));
        Assert.DoesNotContain("total", imp.GetProperty("constancia").GetRawText(), StringComparison.OrdinalIgnoreCase);

        var detalle = await db.ScalarAsync<string>(
            "SELECT detalle::text FROM seg.bitacora WHERE entidad = 'cli.constancia' AND entidad_id = @id AND accion = 'IMPRIMIR' AND pantalla_codigo = 'CLI-02'",
            new { id });
        Assert.DoesNotContain("Reposo", detalle);

        Assert.Equal("51462", await CodigoErrorAsync(db, Imprimir, new { id = -1, usuario }));
        await db.ExecuteAsync("SELECT cli.fn_constancia_anular(@id, 'Error', @usuario, NULL)", new { id, usuario });
        Assert.Equal("51466", await CodigoErrorAsync(db, Imprimir, new { id, usuario }));
    }

    [Fact]
    public async Task Las_constancias_salen_en_el_historial_e_IMP03_con_las_anuladas_y_su_motivo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var usuario = await UsuarioAsync(db, medico);
        var atencion = await AtencionAsync(db, paciente, medico);
        var constancia = await db.ScalarAsync<int>(CrearConstancia, Constancia(atencion, usuario));
        var incapacidad = await db.ScalarAsync<int>(CrearConstancia, Incapacidad(atencion, usuario, dias: 2));
        await db.ExecuteAsync("SELECT cli.fn_constancia_anular(@constancia, 'Mal emitida', @usuario, NULL)", new { constancia, usuario });

        var eventos = await db.QueryAsync<(int Referencia, string Titulo, string Detalle, string Estado)>(
            "SELECT referencia_id, titulo, detalle, estado FROM cli.fn_historial_listar(@paciente, cfg.fn_ahora()::date, cfg.fn_ahora()::date, 100, false, false) WHERE tipo = 'CONSTANCIA' ORDER BY referencia_id",
            new { paciente });
        Assert.Equal(2, eventos.Count);
        Assert.StartsWith("Constancia n.º", eventos[0].Titulo);
        Assert.Equal(("ANULADA", "Anulada: Mal emitida"), (eventos[0].Estado, eventos[0].Detalle));
        Assert.StartsWith("Incapacidad n.º", eventos[1].Titulo);
        Assert.StartsWith("2 días de reposo", eventos[1].Detalle);

        var imp03 = JsonDocument.Parse(await db.ScalarAsync<string>(
            "SELECT cli.fn_expediente_imprimir(@paciente, cfg.fn_ahora()::date, cfg.fn_ahora()::date, NULL, NULL)::text", new { paciente }))
            .RootElement.GetProperty("constancias");
        Assert.Equal(2, imp03.GetArrayLength());
        Assert.Equal("Mal emitida", imp03[0].GetProperty("motivoAnulacion").GetString());
        Assert.Equal(2, imp03[1].GetProperty("diasReposo").GetInt32());
        Assert.Equal(incapacidad, eventos[1].Referencia);
    }

    [Fact]
    public async Task Eliminar_historial_borra_notas_y_constancias_y_las_cuenta_en_la_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var otro = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var usuario = await UsuarioAsync(db, medico);
        var admin = await AdminAsync(db);
        var atencion = await AtencionAsync(db, paciente, medico, 1);
        await db.ExecuteAsync(CrearNota, new { atencion, texto = "Nota", usuario });
        await db.ExecuteAsync(CrearConstancia, Constancia(atencion, usuario));
        var anulada = await db.ScalarAsync<int>(CrearConstancia, Incapacidad(atencion, usuario));
        await db.ExecuteAsync("SELECT cli.fn_constancia_anular(@anulada, 'Error', @usuario, NULL)", new { anulada, usuario });
        var atencionOtro = await AtencionAsync(db, otro, medico);
        var constanciaOtro = await db.ScalarAsync<int>(CrearConstancia, Constancia(atencionOtro, usuario));
        var nombre = await db.ScalarAsync<string>("SELECT nombres || ' ' || apellidos FROM pac.paciente WHERE paciente_id = @paciente", new { paciente });

        var r = JsonDocument.Parse(await db.ScalarAsync<string>(
            "SELECT cli.fn_historial_eliminar(@paciente, 'Pedido', @nombre, @admin, NULL)::text", new { paciente, nombre, admin })).RootElement;
        Assert.Equal(1, r.GetProperty("notas").GetInt32());
        Assert.Equal(2, r.GetProperty("constancias").GetInt32());
        Assert.Equal(1, r.GetProperty("atenciones").GetInt32());
        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT (SELECT count(*) FROM cli.constancia WHERE paciente_id = @paciente) + (SELECT count(*) FROM cli.nota_aclaratoria WHERE atencion_id = @atencion)",
            new { paciente, atencion }));

        var detalle = await db.ScalarAsync<string>(
            "SELECT detalle::text FROM seg.bitacora WHERE pantalla_codigo = 'CLI-05' AND accion = 'ELIMINAR' AND entidad_id = @paciente", new { paciente });
        Assert.Contains("\"notas\": 1", detalle);
        Assert.Contains("\"constancias\": 2", detalle);

        // Lo del otro paciente queda y sigue protegido fuera del borrado
        Assert.Equal("51467", await CodigoErrorAsync(db, "DELETE FROM cli.constancia WHERE constancia_id = @constanciaOtro", new { constanciaOtro }));
    }
}
