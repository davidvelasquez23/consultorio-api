using System.Globalization;
using Consultorio.Api.Dtos;
using Consultorio.Api.Repositories;
using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>Reglas de CLI-01 a CLI-05 e impresiones que hace cumplir la base (todo se revierte).</summary>
public sealed class ClinicaBaseTests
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
            await db.ExecuteAsync("SELECT seg.fn_usuario_medico_ligar(@id, @medicoId, NULL, NULL)", new { id, medicoId });
        return id;
    }

    private const string CrearAtencion =
        "SELECT cli.fn_atencion_crear((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @paciente, @medico, @cita, @motivo, @signos::jsonb, NULL, NULL, NULL, @usuario, NULL)";

    private static object Atencion(int paciente, int? medico, int? usuario, int? cita = null, string motivo = "Control",
        string? signos = null) =>
        new { paciente, medico, cita, motivo, signos, usuario };

    private static Task<int> AtencionAsync(DbPrueba db, int paciente, int? medico, int? usuario, int? cita = null, string? signos = null) =>
        db.ScalarAsync<int>(CrearAtencion, Atencion(paciente, medico, usuario, cita, signos: signos));

    private const string EditarAtencion = "SELECT cli.fn_atencion_editar(@id, 'Editada', NULL, NULL, NULL, NULL, @usuario, NULL)";

    private static Task<int> CitaAsync(DbPrueba db, int paciente, int medico, DateTime inicio, string estado = "PROGRAMADA") =>
        db.ScalarAsync<int>(
            """
            INSERT INTO pac.cita (sucursal_id, paciente_id, medico_id, inicio, fin, estado, motivo_cancelacion)
            VALUES ((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @paciente, @medico, @inicio, @fin, @estado, CASE WHEN @estado = 'CANCELADA' THEN 'Prueba' END)
            RETURNING cita_id
            """,
            new { paciente, medico, inicio, fin = inicio.AddMinutes(30), estado });

    private static async Task<DateTime> HoyAsync(DbPrueba db) => (await db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()")).Date;

    /// <summary>Artículo activo de prueba (con su categoría), sin depender de los catálogos cargados.</summary>
    internal static Task<int> ArticuloAsync(DbPrueba db) =>
        db.ScalarAsync<int>(
            """
            WITH c AS (INSERT INTO cat.categoria_articulo (nombre) VALUES (@n) RETURNING categoria_articulo_id)
            INSERT INTO cat.articulo (nombre, presentacion, categoria_articulo_id, impuesto_id, precio)
            SELECT @n, 'Tableta', c.categoria_articulo_id, (SELECT min(impuesto_id) FROM cat.impuesto), 10 FROM c
            RETURNING articulo_id
            """, new { n = Nombre("art") });

    private const string CrearReceta = "SELECT cli.fn_receta_crear(@atencion, @lineas::jsonb, NULL, NULL)";

    private static Task<int> RecetaAsync(DbPrueba db, int atencion, string lineas = """[{"medicamento":"Suero oral","indicaciones":"Libre demanda"}]""") =>
        db.ScalarAsync<int>(CrearReceta, new { atencion, lineas });

    // ---------- CLI-01 Antecedentes ----------

    [Fact]
    public async Task Antecedentes_se_validan_y_la_alergia_que_ya_no_aplica_sale_de_la_alerta()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        const string Crear = "SELECT cli.fn_antecedente_crear(@paciente, @tipo, @descripcion, NULL, NULL, NULL)";

        Assert.Equal("51402", await CodigoErrorAsync(db, Crear, new { paciente, tipo = "VACUNA", descripcion = "x" }));
        Assert.Equal("51403", await CodigoErrorAsync(db, Crear, new { paciente, tipo = "ALERGIA", descripcion = "  " }));
        Assert.Equal("51301", await CodigoErrorAsync(db, Crear, new { paciente = -1, tipo = "ALERGIA", descripcion = "x" }));

        var id = await db.ScalarAsync<int>(Crear, new { paciente, tipo = "alergia", descripcion = " Penicilina " });
        await db.ExecuteAsync(Crear, new { paciente, tipo = "CRONICA", descripcion = "Hipertensión" });
        Assert.Equal("ALERGIA", await db.ScalarAsync<string>("SELECT tipo FROM cli.antecedente WHERE antecedente_id = @id", new { id }));
        Assert.Equal(1, await db.ScalarAsync<int>("SELECT jsonb_array_length(cli.fn_alergias(@paciente))", new { paciente }));

        await db.ExecuteAsync("SELECT cli.fn_antecedente_editar(@id, 'ALERGIA', 'Penicilina', 'Descartada', false, NULL, NULL)", new { id });
        Assert.Equal(0, await db.ScalarAsync<int>("SELECT jsonb_array_length(cli.fn_alergias(@paciente))", new { paciente }));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM cli.antecedente WHERE paciente_id = @paciente", new { paciente }));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE entidad = 'cli.antecedente' AND entidad_id = @id AND accion = 'EDITAR' AND pantalla_codigo = 'CLI-01'",
            new { id }));
    }

    // ---------- CLI-02 Signos vitales ----------

    [Fact]
    public async Task Los_rangos_de_los_signos_salen_de_una_sola_tabla_y_se_aplican_en_sus_limites()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var signos = await db.QueryAsync<(string Codigo, decimal Minimo, decimal Maximo, short Decimales)>(
            "SELECT codigo, minimo, maximo, decimales FROM cli.signo_vital ORDER BY orden");
        Assert.Equal(9, signos.Count);

        foreach (var s in signos)
        {
            var paso = s.Decimales == 0 ? 1m : s.Decimales == 1 ? 0.1m : 0.01m;
            var otro = s.Codigo switch { "presion_sistolica" => "presion_diastolica", "presion_diastolica" => "presion_sistolica", _ => null };
            string Json(decimal v)
            {
                var n = v.ToString(CultureInfo.InvariantCulture);
                return otro is null ? $$"""{"{{s.Codigo}}": {{n}}}""" : $$"""{"{{s.Codigo}}": {{n}}, "{{otro}}": 80}""";
            }

            await AtencionAsync(db, paciente, medico, null, signos: Json(s.Minimo));
            await AtencionAsync(db, paciente, medico, null, signos: Json(s.Maximo));
            Assert.Equal("51405", await CodigoErrorAsync(db, CrearAtencion, Atencion(paciente, medico, null, signos: Json(s.Minimo - paso))));
            Assert.Equal("51405", await CodigoErrorAsync(db, CrearAtencion, Atencion(paciente, medico, null, signos: Json(s.Maximo + paso))));
        }
    }

    [Fact]
    public async Task Las_claves_de_signos_de_la_API_son_las_de_la_tabla()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var codigos = await db.QueryAsync<string>("SELECT codigo FROM cli.signo_vital ORDER BY codigo");
        var claves = System.Text.Json.JsonDocument.Parse(ClinicaRepository.SignosJson(new SignosVitalesDto()))
            .RootElement.EnumerateObject().Select(p => p.Name).Order().ToList();
        Assert.Equal(codigos, claves);
    }

    [Fact]
    public async Task Signos_validan_decimales_presion_completa_y_calculan_el_IMC()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);

        Assert.Equal("51405", await CodigoErrorAsync(db, CrearAtencion, Atencion(paciente, medico, null, signos: """{"temperatura": 36.55}""")));
        Assert.Equal("51405", await CodigoErrorAsync(db, CrearAtencion, Atencion(paciente, medico, null, signos: """{"frecuencia_cardiaca": 80.5}""")));
        Assert.Equal("51405", await CodigoErrorAsync(db, CrearAtencion, Atencion(paciente, medico, null, signos: """{"peso": "setenta"}""")));
        Assert.Equal("51413", await CodigoErrorAsync(db, CrearAtencion, Atencion(paciente, medico, null, signos: """{"presion_sistolica": 120}""")));

        var id = await AtencionAsync(db, paciente, medico, null, signos: """{"peso": 70, "talla": 170, "temperatura": 36.5, "glucosa_capilar": 95}""");
        Assert.Equal(24.2m, await db.ScalarAsync<decimal>("SELECT imc FROM cli.atencion WHERE atencion_id = @id", new { id }));
        var sinSignos = await AtencionAsync(db, paciente, medico, null);
        Assert.True(await db.ScalarAsync<bool>("SELECT imc IS NULL AND peso IS NULL FROM cli.atencion WHERE atencion_id = @sinSignos", new { sinSignos }));
    }

    // ---------- CLI-02 Atención: médico ----------

    [Fact]
    public async Task Si_el_usuario_esta_ligado_a_un_medico_la_atencion_queda_a_su_nombre()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var otro = await MedicoAsync(db);
        var usuario = await UsuarioAsync(db, medico);

        var id = await AtencionAsync(db, paciente, null, usuario);
        Assert.Equal(medico, await db.ScalarAsync<int>("SELECT medico_id FROM cli.atencion WHERE atencion_id = @id", new { id }));
        Assert.Equal("51407", await CodigoErrorAsync(db, CrearAtencion, Atencion(paciente, otro, usuario)));
        await AtencionAsync(db, paciente, medico, usuario); // el mismo médico, explícito: se acepta

        var sinLigar = await UsuarioAsync(db);
        Assert.Equal("51406", await CodigoErrorAsync(db, CrearAtencion, Atencion(paciente, null, sinLigar)));
        Assert.Equal("51406", await CodigoErrorAsync(db, CrearAtencion, Atencion(paciente, await MedicoAsync(db, activo: false), sinLigar)));
        Assert.Equal("51409", await CodigoErrorAsync(db, CrearAtencion, Atencion(paciente, medico, sinLigar, motivo: " ")));
        Assert.Equal("51301", await CodigoErrorAsync(db, CrearAtencion, Atencion(-1, medico, sinLigar)));
    }

    // ---------- CLI-02 Atención: cita ----------

    [Fact]
    public async Task La_atencion_desde_una_cita_la_marca_atendida_en_la_misma_transaccion()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var hoy = await HoyAsync(db);
        var cita = await CitaAsync(db, paciente, medico, hoy.AddMinutes(5));

        var id = await AtencionAsync(db, paciente, medico, null, cita);
        Assert.Equal("ATENDIDA", await db.ScalarAsync<string>("SELECT estado FROM pac.cita WHERE cita_id = @cita", new { cita }));
        Assert.Equal(cita, await db.ScalarAsync<int>("SELECT cita_id FROM cli.atencion WHERE atencion_id = @id", new { id }));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE entidad = 'pac.cita' AND entidad_id = @cita AND accion = 'ATENDER'", new { cita }));

        // Una cita, una atención
        Assert.Equal("51319", await CodigoErrorAsync(db, CrearAtencion, Atencion(paciente, medico, null, cita)));
        // La atención sin cita también se guarda (F4B-1)
        await AtencionAsync(db, paciente, medico, null);
    }

    [Fact]
    public async Task No_se_atiende_una_cita_ajena_cancelada_ni_de_un_dia_futuro()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var otroPaciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var hoy = await HoyAsync(db);

        var ajena = await CitaAsync(db, otroPaciente, medico, hoy.AddMinutes(5));
        Assert.Equal("51408", await CodigoErrorAsync(db, CrearAtencion, Atencion(paciente, medico, null, ajena)));

        var cancelada = await CitaAsync(db, paciente, medico, hoy.AddMinutes(40), "CANCELADA");
        Assert.Equal("51319", await CodigoErrorAsync(db, CrearAtencion, Atencion(paciente, medico, null, cancelada)));

        var futura = await CitaAsync(db, paciente, medico, hoy.AddDays(3).AddHours(9));
        Assert.Equal("51321", await CodigoErrorAsync(db, CrearAtencion, Atencion(paciente, medico, null, futura)));
        Assert.Equal("PROGRAMADA", await db.ScalarAsync<string>("SELECT estado FROM pac.cita WHERE cita_id = @futura", new { futura }));
    }

    // ---------- CLI-02 Atención: edición ----------

    [Fact]
    public async Task La_atencion_se_edita_solo_el_mismo_dia()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var admin = await AdminAsync(db);
        var id = await AtencionAsync(db, paciente, medico, admin);

        await db.ExecuteAsync(EditarAtencion, new { id, usuario = admin });
        Assert.Equal("Editada", await db.ScalarAsync<string>("SELECT motivo FROM cli.atencion WHERE atencion_id = @id", new { id }));
        Assert.True(await db.ScalarAsync<bool>("SELECT puede_editar FROM cli.fn_atencion_listar(NULL, 1, @id, @admin)", new { id, admin }));

        // Fecha controlada: la atención pasa a ser de ayer
        await db.ExecuteAsync("UPDATE cli.atencion SET fecha = fecha - interval '1 day' WHERE atencion_id = @id", new { id });
        Assert.Equal("51411", await CodigoErrorAsync(db, EditarAtencion, new { id, usuario = admin }));
        Assert.False(await db.ScalarAsync<bool>("SELECT puede_editar FROM cli.fn_atencion_listar(NULL, 1, @id, @admin)", new { id, admin }));
    }

    [Fact]
    public async Task Solo_el_medico_de_la_atencion_o_el_administrador_la_editan()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var otroMedico = await MedicoAsync(db);
        var suMedico = await UsuarioAsync(db, medico);
        var otro = await UsuarioAsync(db, otroMedico);
        var recepcion = await UsuarioAsync(db);
        var admin = await AdminAsync(db);
        var id = await AtencionAsync(db, paciente, medico, recepcion); // la registra recepción, a nombre del médico

        Assert.Equal("51412", await CodigoErrorAsync(db, EditarAtencion, new { id, usuario = otro }));
        Assert.Equal("51412", await CodigoErrorAsync(db, EditarAtencion, new { id, usuario = recepcion }));
        await db.ExecuteAsync(EditarAtencion, new { id, usuario = suMedico });
        await db.ExecuteAsync(EditarAtencion, new { id, usuario = admin });
        Assert.Equal("51410", await CodigoErrorAsync(db, EditarAtencion, new { id = -1, usuario = admin }));
    }

    // ---------- CLI-03 Recetas ----------

    [Fact]
    public async Task La_receta_copia_el_articulo_no_se_edita_ni_se_borra_y_se_anula_con_motivo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var atencion = await AtencionAsync(db, await PacienteAsync(db), await MedicoAsync(db), null);
        var articulo = await ArticuloAsync(db);

        var id = await RecetaAsync(db, atencion,
            $$"""
            [{"articulo_id": {{articulo}}, "medicamento": "otro", "presentacion": "otra", "indicaciones": "1 c/8 h", "cantidad": 10},
             {"medicamento": "Suero oral", "indicaciones": "Libre demanda", "duracion": "3 días"}]
            """);
        var linea = await db.QueryFirstOrDefaultAsync<(string Medicamento, string Presentacion)>(
            "SELECT medicamento, presentacion FROM cli.receta_linea WHERE receta_id = @id AND orden = 1", new { id });
        Assert.Equal("Tableta", linea.Presentacion);
        Assert.StartsWith("[PRUEBA] art", linea.Medicamento);

        Assert.Equal("51427", await CodigoErrorAsync(db, "UPDATE cli.receta_linea SET indicaciones = 'x' WHERE receta_id = @id", new { id }));
        Assert.Equal("51427", await CodigoErrorAsync(db, "UPDATE cli.receta SET atencion_id = atencion_id WHERE receta_id = @id", new { id }));
        Assert.Equal("51427", await CodigoErrorAsync(db, "DELETE FROM cli.receta_linea WHERE receta_id = @id", new { id }));
        Assert.Equal("51427", await CodigoErrorAsync(db, "DELETE FROM cli.receta WHERE receta_id = @id", new { id }));

        const string Anular = "SELECT cli.fn_receta_anular(@id, @motivo, NULL, NULL)";
        Assert.Equal("51426", await CodigoErrorAsync(db, Anular, new { id, motivo = " " }));
        await db.ExecuteAsync(Anular, new { id, motivo = "Dosis equivocada" });
        Assert.Equal("ANULADA", await db.ScalarAsync<string>("SELECT estado FROM cli.receta WHERE receta_id = @id", new { id }));
        Assert.Equal("51425", await CodigoErrorAsync(db, Anular, new { id, motivo = "Otra vez" }));
        Assert.Equal("51427", await CodigoErrorAsync(db, "UPDATE cli.receta SET estado = 'VIGENTE' WHERE receta_id = @id", new { id }));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM cli.receta_linea WHERE receta_id = @id", new { id }));
    }

    [Fact]
    public async Task La_receta_valida_sus_lineas()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var atencion = await AtencionAsync(db, await PacienteAsync(db), await MedicoAsync(db), null);
        Task<string> Codigo(string lineas) => CodigoErrorAsync(db, CrearReceta, new { atencion, lineas });

        Assert.Equal("51420", await Codigo("[]"));
        Assert.Equal("51421", await Codigo("""[{"indicaciones": "x"}]"""));
        Assert.Equal("51423", await Codigo("""[{"medicamento": "x"}]"""));
        Assert.Equal("51422", await Codigo("""[{"articulo_id": -1, "indicaciones": "x"}]"""));
        Assert.Equal("51429", await Codigo("""[{"medicamento": "x", "indicaciones": "y", "cantidad": 0}]"""));
        Assert.Equal("51429", await Codigo("""[{"medicamento": "x", "indicaciones": "y", "cantidad": 2.5}]"""));
        Assert.Equal("51410", await CodigoErrorAsync(db, CrearReceta, new { atencion = -1, lineas = """[{"medicamento": "x", "indicaciones": "y"}]""" }));

        var a = await RecetaAsync(db, atencion);
        var b = await RecetaAsync(db, atencion);
        Assert.True(await db.ScalarAsync<long>("SELECT numero FROM cli.receta WHERE receta_id = @b", new { b }) >
                    await db.ScalarAsync<long>("SELECT numero FROM cli.receta WHERE receta_id = @a", new { a }));
    }

    // ---------- CLI-04 Adjuntos (metadatos) ----------

    [Fact]
    public async Task Adjunto_valida_paciente_atencion_tipo_y_tamano_y_al_anularse_conserva_su_clave()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var otro = await PacienteAsync(db);
        var atencion = await AtencionAsync(db, paciente, await MedicoAsync(db), null);
        const string Crear = "SELECT cli.fn_adjunto_crear((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @paciente, @atencion, 'lab.pdf', @tipo, @tamano, @clave, NULL, NULL, NULL)";
        object Datos(int p, int? a = null, string tipo = "application/pdf", int tamano = 1000) =>
            new { paciente = p, atencion = a, tipo, tamano, clave = "adjuntos/2026/12/" + Guid.NewGuid().ToString("N") + ".pdf" };

        Assert.Equal("51431", await CodigoErrorAsync(db, Crear, Datos(otro, atencion)));
        Assert.Equal("51432", await CodigoErrorAsync(db, Crear, Datos(paciente, tipo: "image/gif")));
        Assert.Equal("51433", await CodigoErrorAsync(db, Crear, Datos(paciente, tamano: 10 * 1024 * 1024 + 1)));
        Assert.Equal("51301", await CodigoErrorAsync(db, Crear, Datos(-1)));

        var id = await db.ScalarAsync<int>(Crear, Datos(paciente, atencion));
        var clave = await db.ScalarAsync<string>("SELECT clave FROM cli.adjunto WHERE adjunto_id = @id", new { id });
        const string Anular = "SELECT cli.fn_adjunto_anular(@id, @motivo, NULL, NULL)";
        Assert.Equal("51435", await CodigoErrorAsync(db, Anular, new { id, motivo = "" }));
        await db.ExecuteAsync(Anular, new { id, motivo = "Paciente equivocado" });
        Assert.Equal("51434", await CodigoErrorAsync(db, Anular, new { id, motivo = "Otra vez" }));
        Assert.Equal(clave, await db.ScalarAsync<string>("SELECT clave FROM cli.fn_adjunto_descargar(@id, NULL, NULL)", new { id }));
        Assert.Equal(["ANULAR", "CREAR", "DESCARGAR"], await db.QueryAsync<string>(
            "SELECT accion FROM seg.bitacora WHERE entidad = 'cli.adjunto' AND entidad_id = @id ORDER BY accion", new { id }));
    }

    // ---------- CLI-05 Historial ----------

    [Fact]
    public async Task El_historial_junta_atenciones_y_recetas_del_rango()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var atencion = await AtencionAsync(db, paciente, await MedicoAsync(db), null);
        await RecetaAsync(db, atencion);
        var hoy = await HoyAsync(db);

        var tipos = await db.QueryAsync<string>(
            "SELECT tipo FROM cli.fn_historial_listar(@paciente, @desde::date, @hasta::date, 200, false, false) ORDER BY tipo",
            new { paciente, desde = hoy.AddYears(-1), hasta = hoy });
        Assert.Equal(["ATENCION", "RECETA"], tipos);
        Assert.Empty(await db.QueryAsync<string>(
            "SELECT tipo FROM cli.fn_historial_listar(@paciente, @desde::date, @hasta::date, 200, false, false)",
            new { paciente, desde = hoy.AddYears(-2), hasta = hoy.AddDays(-1) }));
    }

    // ---------- Bitácora clínica sin contenido (V027) ----------

    private static Task<IReadOnlyList<string>> DetallesAsync(DbPrueba db, string entidad, int id) =>
        db.QueryAsync<string>("SELECT coalesce(detalle::text, '') FROM seg.bitacora WHERE entidad = @entidad AND entidad_id = @id",
            new { entidad, id });

    [Fact]
    public async Task La_bitacora_clinica_guarda_ids_estado_y_motivo_pero_no_el_contenido()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var secreto = DbPrueba.NombreUnico("secreto");
        var ant = await db.ScalarAsync<int>("SELECT cli.fn_antecedente_crear(@paciente, 'ALERGIA', @secreto, @secreto, NULL, NULL)",
            new { paciente, secreto });
        var atencion = await db.ScalarAsync<int>(
            "SELECT cli.fn_atencion_crear((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @paciente, @medico, NULL, @secreto, NULL, @secreto, @secreto, @secreto, NULL, NULL)",
            new { paciente, medico = await MedicoAsync(db), secreto });
        var receta = await RecetaAsync(db, atencion, $$"""[{"medicamento":"{{secreto}}","indicaciones":"{{secreto}}"}]""");
        await db.ExecuteAsync("SELECT cli.fn_receta_anular(@receta, 'Dosis equivocada', NULL, NULL)", new { receta });
        var adjunto = await db.ScalarAsync<int>(
            "SELECT cli.fn_adjunto_crear((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @paciente, NULL, @nombre, 'application/pdf', 10, @clave, @secreto, NULL, NULL)",
            new { paciente, nombre = secreto + ".pdf", clave = $"adjuntos/2026/12/{Guid.NewGuid():N}.pdf", secreto });
        await db.ExecuteAsync("SELECT * FROM cli.fn_adjunto_abrir(@adjunto, 'VER', NULL, NULL)", new { adjunto });
        await db.ExecuteAsync("SELECT * FROM cli.fn_adjunto_descargar(@adjunto, NULL, NULL)", new { adjunto });

        // Editar: se registra si cambió el contenido (aunque la bitácora no lo guarde), y no si no cambió
        const string EditarAnt = "SELECT cli.fn_antecedente_editar(@ant, 'ALERGIA', @d, NULL, true, NULL, NULL)";
        await db.ExecuteAsync(EditarAnt, new { ant, d = secreto + "-2" });
        await db.ExecuteAsync(EditarAnt, new { ant, d = secreto + "-2" });

        var detalles = new List<string>();
        foreach (var (entidad, id) in new[] { ("cli.antecedente", ant), ("cli.atencion", atencion), ("cli.receta", receta), ("cli.adjunto", adjunto) })
            detalles.AddRange(await DetallesAsync(db, entidad, id));
        Assert.Equal(2 + 1 + 2 + 3, detalles.Count); // antecedente CREAR+EDITAR, atención, receta CREAR+ANULAR, adjunto CREAR+VER+DESCARGAR
        Assert.All(detalles, d => Assert.DoesNotContain(secreto, d));
        Assert.Contains(detalles, d => d.Contains("Dosis equivocada") && d.Contains("ANULADA"));
        Assert.Equal(["ANULAR", "CREAR", "DESCARGAR", "VER"], await db.QueryAsync<string>(
            "SELECT DISTINCT accion FROM seg.bitacora WHERE entidad IN ('cli.receta', 'cli.adjunto') AND entidad_id IN (@receta, @adjunto) ORDER BY accion",
            new { receta, adjunto }));
    }

    // ---------- CLI-05 · ELIMINAR (V027) ----------

    private const string Eliminar = "SELECT cli.fn_historial_eliminar(@paciente, @motivo, @nombre, @usuario, NULL)::text";

    [Fact]
    public async Task Eliminar_historial_borra_lo_clinico_y_conserva_paciente_citas_otros_pacientes_y_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await PacienteAsync(db);
        var otro = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var usuario = await AdminAsync(db);
        var nombres = await db.ScalarAsync<string>("SELECT nombres FROM pac.paciente WHERE paciente_id = @paciente", new { paciente });
        var cita = await CitaAsync(db, paciente, medico, (await HoyAsync(db)).AddMinutes(5));
        var atencion = await AtencionAsync(db, paciente, medico, null, cita);
        var segunda = await AtencionAsync(db, paciente, medico, null);
        await RecetaAsync(db, atencion, """[{"medicamento":"A","indicaciones":"x"},{"medicamento":"B","indicaciones":"y"}]""");
        var anulada = await RecetaAsync(db, segunda);
        await db.ExecuteAsync("SELECT cli.fn_receta_anular(@anulada, 'Error', NULL, NULL)", new { anulada });
        await db.ExecuteAsync("SELECT cli.fn_antecedente_crear(@paciente, 'CRONICA', 'Diabetes', NULL, NULL, NULL)", new { paciente });
        var clave = $"adjuntos/2026/12/{Guid.NewGuid():N}.pdf";
        await db.ExecuteAsync("SELECT cli.fn_adjunto_crear((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @paciente, @atencion, 'lab.pdf', 'application/pdf', 10, @clave, NULL, NULL, NULL)",
            new { paciente, atencion, clave });
        var atencionOtro = await AtencionAsync(db, otro, medico, null);

        // Confirmación: motivo y nombre completo (sin importar mayúsculas, tildes ni espacios de más)
        Assert.Equal("51441", await CodigoErrorAsync(db, Eliminar, new { paciente, motivo = " ", nombre = nombres + " Prueba", usuario }));
        Assert.Equal("51442", await CodigoErrorAsync(db, Eliminar, new { paciente, motivo = "Pedido", nombre = nombres, usuario }));
        Assert.Equal("51301", await CodigoErrorAsync(db, Eliminar, new { paciente = 0, motivo = "Pedido", nombre = "x", usuario }));

        var r = System.Text.Json.JsonDocument.Parse(await db.ScalarAsync<string>(Eliminar,
            new { paciente, motivo = "Pedido del paciente", nombre = $"  {nombres.ToUpperInvariant()}   PRUEBA ", usuario })).RootElement;
        Assert.Equal(1, r.GetProperty("antecedentes").GetInt32());
        Assert.Equal(2, r.GetProperty("atenciones").GetInt32());
        Assert.Equal(2, r.GetProperty("recetas").GetInt32());
        Assert.Equal(3, r.GetProperty("lineasReceta").GetInt32());
        Assert.Equal(1, r.GetProperty("adjuntos").GetInt32());
        Assert.Equal(clave, r.GetProperty("claves")[0].GetString());

        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT (SELECT count(*) FROM cli.atencion WHERE paciente_id = @paciente) + (SELECT count(*) FROM cli.antecedente WHERE paciente_id = @paciente)
                 + (SELECT count(*) FROM cli.adjunto WHERE paciente_id = @paciente) + (SELECT count(*) FROM cli.receta WHERE atencion_id IN (@atencion, @segunda))
                 + (SELECT count(*) FROM cli.receta_linea l WHERE NOT EXISTS (SELECT 1 FROM cli.receta x WHERE x.receta_id = l.receta_id))
            """, new { paciente, atencion, segunda }));
        Assert.Equal(nombres, await db.ScalarAsync<string>("SELECT nombres FROM pac.paciente WHERE paciente_id = @paciente", new { paciente }));
        Assert.Equal("ATENDIDA", await db.ScalarAsync<string>("SELECT estado FROM pac.cita WHERE cita_id = @cita", new { cita }));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM cli.atencion WHERE atencion_id = @atencionOtro", new { atencionOtro }));

        // Bitácora: quién, motivo y conteos; sin contenido clínico ni claves del almacén
        var b = await db.QueryFirstOrDefaultAsync<(int Usuario, string Detalle)>(
            "SELECT usuario_id, detalle::text FROM seg.bitacora WHERE pantalla_codigo = 'CLI-05' AND accion = 'ELIMINAR' AND entidad_id = @paciente",
            new { paciente });
        Assert.Equal(usuario, b.Usuario);
        Assert.Contains("Pedido del paciente", b.Detalle);
        Assert.Contains("\"atenciones\": 2", b.Detalle);
        Assert.DoesNotContain("Diabetes", b.Detalle);
        Assert.DoesNotContain(clave, b.Detalle);

        // Fuera del borrado, la receta sigue protegida
        var recetaOtro = await RecetaAsync(db, atencionOtro);
        Assert.Equal("51427", await CodigoErrorAsync(db, "DELETE FROM cli.receta WHERE receta_id = @recetaOtro", new { recetaOtro }));
    }
}
