using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>Ayudas del estado del paciente (Fase 9D). Todo dentro de la transacción de la prueba.</summary>
internal static class EstadoPaciente
{
    public const string Cambiar = "SELECT pac.fn_paciente_cambiar_estado(@paciente, @activo, @motivo, @usuario, NULL)";

    public static Task<int> PacienteAsync(DbPrueba db) =>
        db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES (@n, 'Prueba', DATE '1990-05-10', 'F') RETURNING paciente_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico("pac") });

    public static async Task CambiarAsync(DbPrueba db, int paciente, bool activo, string? motivo = "Se mudó del país") =>
        await db.ExecuteAsync(Cambiar, new { paciente, activo, motivo, usuario = await InventarioBaseTests.UsuarioAdminAsync(db) });

    public static async Task<string> ErrorAsync(DbPrueba db, int paciente, bool activo, string? motivo = "Motivo") =>
        (await Assert.ThrowsAsync<PostgresException>(() => CambiarAsync(db, paciente, activo, motivo))).SqlState;

    /// <summary>Cita insertada directamente, desplazada <paramref name="horas"/> desde ahora (negativa: ya pasó).</summary>
    public static async Task<int> CitaAsync(DbPrueba db, int paciente, int horas, string estado = "PROGRAMADA") =>
        await db.ScalarAsync<int>(
            """
            INSERT INTO pac.cita (sucursal_id, paciente_id, medico_id, inicio, fin, estado, motivo_cancelacion)
            VALUES ((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @paciente, @medico,
                    date_trunc('minute', cfg.fn_ahora()) + make_interval(hours => @horas),
                    date_trunc('minute', cfg.fn_ahora()) + make_interval(hours => @horas, mins => 30), @estado,
                    CASE WHEN @estado = 'CANCELADA' THEN 'No vino' END)
            RETURNING cita_id
            """, new { paciente, medico = await ReportesInventarioBaseTests.MedicoAsync(db), horas, estado });
}

/// <summary>
/// Fase 9D: desactivar y reactivar pacientes (PAC-01 · EDITAR). Las reglas las hace cumplir la base (todo se revierte).
/// </summary>
public sealed class PacientesEstadoBaseTests
{
    [Fact]
    public async Task Se_desactiva_y_reactiva_con_motivo_y_queda_en_la_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await EstadoPaciente.PacienteAsync(db);

        Assert.Equal("51322", await EstadoPaciente.ErrorAsync(db, paciente, false, "  "));
        Assert.Equal("51322", await EstadoPaciente.ErrorAsync(db, paciente, false, null));
        Assert.Equal("51322", await EstadoPaciente.ErrorAsync(db, paciente, false, new string('x', 501)));
        Assert.Equal("51325", await EstadoPaciente.ErrorAsync(db, paciente, true));
        Assert.Equal("51301", await EstadoPaciente.ErrorAsync(db, int.MaxValue, false));

        await EstadoPaciente.CambiarAsync(db, paciente, false, "  Se mudó del país ");
        var (activo, motivo, conUsuario) = await db.QueryFirstOrDefaultAsync<(bool, string, bool)>(
            "SELECT activo, motivo_estado, usuario_estado_id IS NOT NULL AND fecha_estado IS NOT NULL FROM pac.paciente WHERE paciente_id = @paciente",
            new { paciente });
        Assert.False(activo);
        Assert.Equal("Se mudó del país", motivo);
        Assert.True(conUsuario);
        Assert.Equal("51325", await EstadoPaciente.ErrorAsync(db, paciente, false));

        // Reactivar también pide motivo
        Assert.Equal("51322", await EstadoPaciente.ErrorAsync(db, paciente, true, ""));
        await EstadoPaciente.CambiarAsync(db, paciente, true, "Volvió a consultar");
        Assert.True(await db.ScalarAsync<bool>("SELECT activo FROM pac.paciente WHERE paciente_id = @paciente", new { paciente }));

        Assert.Equal(new[] { ("DESACTIVAR", "Se mudó del país"), ("ACTIVAR", "Volvió a consultar") },
            (await db.QueryAsync<(string, string)>(
                """
                SELECT accion, detalle ->> 'motivo' FROM seg.bitacora
                WHERE pantalla_codigo = 'PAC-01' AND entidad = 'pac.paciente' AND entidad_id = @paciente
                ORDER BY bitacora_id
                """, new { paciente })).ToArray());
    }

    [Fact]
    public async Task No_se_desactiva_con_citas_programadas_a_futuro()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await EstadoPaciente.PacienteAsync(db);

        // No cuentan: una programada que ya pasó, una cancelada y una atendida a futuro
        await EstadoPaciente.CitaAsync(db, paciente, -48);
        await EstadoPaciente.CitaAsync(db, paciente, 48, "CANCELADA");
        await EstadoPaciente.CitaAsync(db, paciente, 72, "ATENDIDA");
        await EstadoPaciente.CambiarAsync(db, paciente, false);
        await EstadoPaciente.CambiarAsync(db, paciente, true, "Volvió");

        // Sí cuenta: programada a futuro
        await EstadoPaciente.CitaAsync(db, paciente, 2);
        var error = await Assert.ThrowsAsync<PostgresException>(() => EstadoPaciente.CambiarAsync(db, paciente, false));
        Assert.Equal("51323", error.SqlState);
        Assert.Contains("1 cita programada", error.MessageText);
    }

    [Fact]
    public async Task Un_paciente_inactivo_no_recibe_citas_atenciones_documentos_ni_consumos_pero_se_consulta_y_se_edita()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await EstadoPaciente.PacienteAsync(db);
        var usuario = await InventarioBaseTests.UsuarioAdminAsync(db);
        var (suc, servicio) = await Caja.SucursalAsync(db);
        var articulo = await Fac.ArticuloAsync(db);
        await db.ExecuteAsync("INSERT INTO inv.existencia (articulo_id, sucursal_id, cantidad) VALUES (@articulo, @suc, 10)",
            new { articulo, suc });
        var medico = await ReportesInventarioBaseTests.MedicoAsync(db);
        // Activo: todo funciona (y queda una atención para el expediente)
        const string Atencion =
            "SELECT cli.fn_atencion_crear((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @paciente, @medico, NULL, 'Control', NULL, NULL, NULL, NULL, @usuario, NULL)";
        await db.ScalarAsync<int>(Atencion, new { paciente, medico, usuario });

        await EstadoPaciente.CambiarAsync(db, paciente, false);

        async Task<string> FallaAsync(Func<Task> accion) => (await Assert.ThrowsAsync<PostgresException>(accion)).SqlState;
        Assert.Equal("51324", await FallaAsync(() => EstadoPaciente.CitaAsync(db, paciente, 24)));
        Assert.Equal("51324", await FallaAsync(() => db.ScalarAsync<int>(Atencion, new { paciente, medico, usuario })));
        Assert.Equal("51324", await FallaAsync(() =>
            Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(servicio)), 1m, paciente: paciente)));
        Assert.Equal("51324", await FallaAsync(() => ReportesInventarioBaseTests.ConsumoAsync(db, suc, paciente, (articulo, 1))));
        // Sin paciente, el documento y el consumo siguen funcionando
        await Fac.EmitirAsync(db, suc, "RECIBO", Fac.Json(Fac.S(servicio)), 1m);
        await ReportesInventarioBaseTests.ConsumoAsync(db, suc, null, (articulo, 1));

        // Búsqueda: true solo activos, false solo inactivos, NULL todos
        const string Buscar = "SELECT count(*) FROM pac.fn_paciente_buscar(NULL, 5000, @paciente, @activo)";
        Assert.Equal(0L, await db.ScalarAsync<long>(Buscar, new { paciente, activo = (bool?)true }));
        Assert.Equal(1L, await db.ScalarAsync<long>(Buscar, new { paciente, activo = (bool?)false }));
        Assert.Equal(1L, await db.ScalarAsync<long>(Buscar, new { paciente, activo = (bool?)null }));

        // El expediente se sigue consultando y los datos se corrigen
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM cli.atencion WHERE paciente_id = @paciente", new { paciente }));
        Assert.NotNull(await db.ScalarAsync<string>("SELECT cli.fn_paciente_impresion(@paciente)::text", new { paciente }));
        await db.ExecuteAsync(
            """
            SELECT pac.fn_paciente_editar(@paciente, NULL, NULL, 'Corregido', 'Prueba', DATE '1990-05-10', 'F', NULL, '9999-0000',
                                          NULL, NULL, NULL, NULL, NULL, true, @usuario, NULL)
            """, new { paciente, usuario });
        Assert.Equal("Corregido", await db.ScalarAsync<string>("SELECT nombres FROM pac.paciente WHERE paciente_id = @paciente", new { paciente }));
        Assert.False(await db.ScalarAsync<bool>("SELECT activo FROM pac.paciente WHERE paciente_id = @paciente", new { paciente }));

        // Reactivado, vuelve a recibir citas
        await EstadoPaciente.CambiarAsync(db, paciente, true, "Volvió");
        await EstadoPaciente.CitaAsync(db, paciente, 24);
    }

    [Fact]
    public async Task Un_paciente_inactivo_no_recibe_recetas_pero_las_existentes_se_ven_se_imprimen_y_se_anulan()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var paciente = await EstadoPaciente.PacienteAsync(db);
        var usuario = await InventarioBaseTests.UsuarioAdminAsync(db);
        var atencion = await db.ScalarAsync<int>(
            "INSERT INTO cli.atencion (sucursal_id, paciente_id, medico_id, motivo) VALUES ((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @paciente, @medico, 'Control') RETURNING atencion_id",
            new { paciente, medico = await ReportesInventarioBaseTests.MedicoAsync(db) });
        const string Crear =
            """SELECT cli.fn_receta_crear(@atencion, '[{"medicamento":"Acetaminofén","indicaciones":"1 cada 8 horas"}]'::jsonb, @usuario, NULL)""";
        var receta = await db.ScalarAsync<int>(Crear, new { atencion, usuario });

        await EstadoPaciente.CambiarAsync(db, paciente, false);
        var error = await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<int>(Crear, new { atencion, usuario }));
        Assert.Equal("51324", error.SqlState);
        Assert.Contains("recetas", error.MessageText);

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM cli.receta WHERE atencion_id = @atencion", new { atencion }));
        Assert.NotNull(await db.ScalarAsync<string>("SELECT cli.fn_receta_imprimir(@receta, @usuario, NULL)::text", new { receta, usuario }));
        await db.ExecuteAsync("SELECT cli.fn_receta_anular(@receta, 'Error', @usuario, NULL)", new { receta, usuario });
        Assert.Equal("ANULADA", await db.ScalarAsync<string>("SELECT estado FROM cli.receta WHERE receta_id = @receta", new { receta }));

        // Reactivado, vuelve a recibir recetas
        await EstadoPaciente.CambiarAsync(db, paciente, true, "Volvió");
        await db.ScalarAsync<int>(Crear, new { atencion, usuario });
    }
}
