using Consultorio.Tests.Infraestructura;
using Npgsql;
using static Consultorio.Tests.Infraestructura.Concurrencia;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Fase 9D: estado del paciente con dos conexiones reales; patrón de <see cref="Concurrencia"/> (CLAUDE.md).
///
/// Lo confirmado (paciente, médico, el cambio de estado o la cita que gana) va con SQL directo y la marca, sin bitácora;
/// el lado que confirma toma los mismos bloqueos que la función real (el paciente FOR UPDATE; la cita, por su llave
/// foránea y el trigger, FOR KEY SHARE). pac.fn_cita_crear, cli.fn_receta_crear y pac.fn_paciente_cambiar_estado corren
/// en transacciones que se revierten o que fallan. Al final se borran las citas, la atención, el paciente y el médico de la marca.
/// </summary>
public sealed class PacientesEstadoConcurrenciaTests
{
    private const string CrearCita =
        "SELECT pac.fn_cita_crear((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @p, @m, @i, 30, NULL, NULL, NULL)";

    private const string CrearReceta =
        """SELECT cli.fn_receta_crear(@a, '[{"medicamento":"Acetaminofén","indicaciones":"1 cada 8 horas"}]'::jsonb, NULL, NULL)""";

    private const string Desactivar =
        "SELECT pac.fn_paciente_cambiar_estado(@p, false, 'Se mudó', (SELECT usuario_id FROM seg.usuario WHERE nombre_usuario = 'admin'), NULL)";

    /// <summary>Desactivar con SQL directo: el mismo bloqueo que pac.fn_paciente_cambiar_estado.</summary>
    private const string DesactivarDirecto =
        """
        SELECT 1 FROM pac.paciente WHERE paciente_id = @p FOR UPDATE;
        UPDATE pac.paciente
           SET activo = false, fecha_estado = cfg.fn_ahora(), motivo_estado = 'Prueba',
               usuario_estado_id = (SELECT usuario_id FROM seg.usuario WHERE nombre_usuario = 'admin')
         WHERE paciente_id = @p;
        """;

    /// <summary>Cita con SQL directo (su llave foránea y el trigger toman el paciente FOR KEY SHARE).</summary>
    private const string CitaDirecta =
        """
        INSERT INTO pac.cita (sucursal_id, paciente_id, medico_id, inicio, fin)
        VALUES ((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @p, @m, @i, @i + interval '30 minutes')
        """;

    private sealed record Datos(int Paciente, int Medico, DateTime Inicio);

    private static async Task ConDatosAsync(Func<Datos, Task> prueba)
    {
        Requerir();
        var marca = Marca();
        try
        {
            Datos datos;
            await using (var cn = await AbrirAsync())
            {
                var paciente = await EscalarAsync<int>(cn, null,
                    "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES (@m, 'Estado', DATE '2000-01-01', 'F') RETURNING paciente_id",
                    ("m", marca));
                var medico = await EscalarAsync<int>(cn, null,
                    "INSERT INTO cat.medico (nombre) VALUES (@n) RETURNING medico_id", ("n", $"{marca} Médico"));
                // El primer día de atención a partir de 30 días, a la hora de inicio de la agenda (parámetros reales)
                var inicio = await EscalarAsync<DateTime>(cn, null,
                    """
                    SELECT d::date + cfg.fn_parametro_valor('AGENDA_HORA_INICIO')::time
                    FROM generate_series(cfg.fn_ahora()::date + 30, cfg.fn_ahora()::date + 37, interval '1 day') AS g(d)
                    WHERE cfg.fn_agenda_atiende(d::date)
                    ORDER BY d LIMIT 1
                    """);
                datos = new Datos(paciente, medico, inicio);
            }

            await prueba(datos);
        }
        finally
        {
            await using var cn = await AbrirAsync();
            await EjecutarAsync(cn, null,
                "DELETE FROM pac.cita WHERE paciente_id IN (SELECT paciente_id FROM pac.paciente WHERE nombres = @m)", ("m", marca));
            await EjecutarAsync(cn, null,
                "DELETE FROM cli.atencion WHERE paciente_id IN (SELECT paciente_id FROM pac.paciente WHERE nombres = @m)", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM pac.paciente WHERE nombres = @m", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cat.medico WHERE nombre LIKE @m || ' %'", ("m", marca));
        }
    }

    private static async Task<T> ConLimiteAsync<T>(Task<T> tarea)
    {
        if (await Task.WhenAny(tarea, Task.Delay(TimeSpan.FromSeconds(20))) != tarea)
            Assert.Fail("La operación no terminó: posible espera circular.");
        return await tarea;
    }

    [Fact]
    public Task Una_cita_espera_a_la_desactivacion_en_curso_y_falla_si_se_confirma() =>
        ConDatosAsync(async d =>
        {
            // 1) La desactivación se revierte: la cita que esperaba se crea
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txA = await cnA.BeginTransactionAsync();
                await EjecutarAsync(cnA, txA, DesactivarDirecto, ("p", d.Paciente));

                await using var txB = await cnB.BeginTransactionAsync();
                var cita = EjecutarAsync(cnB, txB, CrearCita, ("p", d.Paciente), ("m", d.Medico), ("i", d.Inicio));
                await EsperarBloqueoAsync(cnB, cita);
                await txA.RollbackAsync();
                await ConLimiteAsync(cita);
                await txB.RollbackAsync();
            }

            // 2) La desactivación se confirma: la cita que esperaba falla con 51324
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txA = await cnA.BeginTransactionAsync();
                await EjecutarAsync(cnA, txA, DesactivarDirecto, ("p", d.Paciente));

                await using var txB = await cnB.BeginTransactionAsync();
                var cita = EjecutarAsync(cnB, txB, CrearCita, ("p", d.Paciente), ("m", d.Medico), ("i", d.Inicio));
                await EsperarBloqueoAsync(cnB, cita);
                await txA.CommitAsync();
                var error = await Assert.ThrowsAsync<PostgresException>(() => ConLimiteAsync(cita));
                Assert.Equal("51324", error.SqlState);
                await txB.RollbackAsync();
            }
        });

    [Fact]
    public Task Una_receta_espera_a_la_desactivacion_en_curso_y_falla_si_se_confirma() =>
        ConDatosAsync(async d =>
        {
            int atencion;
            await using (var cn = await AbrirAsync())
                atencion = await EscalarAsync<int>(cn, null,
                    "INSERT INTO cli.atencion (sucursal_id, paciente_id, medico_id, motivo) VALUES ((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @p, @m, 'Control') RETURNING atencion_id",
                    ("p", d.Paciente), ("m", d.Medico));

            await using var cnA = await AbrirAsync();
            await using var cnB = await AbrirAsync();
            await using var txA = await cnA.BeginTransactionAsync();
            await EjecutarAsync(cnA, txA, DesactivarDirecto, ("p", d.Paciente));

            await using var txB = await cnB.BeginTransactionAsync();
            var receta = EjecutarAsync(cnB, txB, CrearReceta, ("a", atencion));
            await EsperarBloqueoAsync(cnB, receta);
            await txA.CommitAsync();
            var error = await Assert.ThrowsAsync<PostgresException>(() => ConLimiteAsync(receta));
            Assert.Equal("51324", error.SqlState);
            await txB.RollbackAsync();
        });

    [Fact]
    public Task Desactivar_espera_a_la_cita_en_curso_y_falla_si_la_cita_se_confirma() =>
        ConDatosAsync(async d =>
        {
            // 1) La cita se revierte: la desactivación que esperaba procede
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txB = await cnB.BeginTransactionAsync();
                await EjecutarAsync(cnB, txB, CitaDirecta, ("p", d.Paciente), ("m", d.Medico), ("i", d.Inicio));

                await using var txA = await cnA.BeginTransactionAsync();
                var desactivar = EjecutarAsync(cnA, txA, Desactivar, ("p", d.Paciente));
                await EsperarBloqueoAsync(cnA, desactivar);
                await txB.RollbackAsync();
                await ConLimiteAsync(desactivar);
                await txA.RollbackAsync();
            }

            // 2) La cita se confirma: la desactivación la ve y falla con 51323
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txB = await cnB.BeginTransactionAsync();
                await EjecutarAsync(cnB, txB, CitaDirecta, ("p", d.Paciente), ("m", d.Medico), ("i", d.Inicio));

                await using var txA = await cnA.BeginTransactionAsync();
                var desactivar = EjecutarAsync(cnA, txA, Desactivar, ("p", d.Paciente));
                await EsperarBloqueoAsync(cnA, desactivar);
                await txB.CommitAsync();
                var error = await Assert.ThrowsAsync<PostgresException>(() => ConLimiteAsync(desactivar));
                Assert.Equal("51323", error.SqlState);
                await txA.RollbackAsync();
            }
        });
}
