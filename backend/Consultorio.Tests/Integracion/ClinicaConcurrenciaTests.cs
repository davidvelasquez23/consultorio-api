using Npgsql;
using static Consultorio.Tests.Infraestructura.Concurrencia;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Concurrencia del expediente: dos atenciones simultáneas desde la misma cita (solo una se guarda) y
/// dos recetas simultáneas (números distintos). Patrón de <see cref="Infraestructura.Concurrencia"/> (CLAUDE.md).
///
/// Lo confirmado (paciente, médico, cita y la atención que gana) se inserta con SQL directo, sin
/// bitácora; cli.fn_atencion_crear y cli.fn_receta_crear corren en transacciones que se revierten o
/// que fallan. Al final se borra todo lo de la marca.
/// </summary>
public sealed class ClinicaConcurrenciaTests
{
    private const string CrearAtencion =
        "SELECT cli.fn_atencion_crear(@p, @m, @c, 'Control', NULL, NULL, NULL, NULL, NULL, NULL)";

    private sealed record Datos(int Paciente, int Medico, int Cita);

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
                    "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES (@m, 'Prueba', DATE '2000-01-01', 'F') RETURNING paciente_id",
                    ("m", marca));
                var medico = await EscalarAsync<int>(cn, null, "INSERT INTO cat.medico (nombre) VALUES (@m) RETURNING medico_id", ("m", marca));
                // Cita de hoy, ya empezada: se puede atender
                var cita = await EscalarAsync<int>(cn, null,
                    """
                    INSERT INTO pac.cita (paciente_id, medico_id, inicio, fin)
                    VALUES (@p, @m, cfg.fn_ahora()::date + time '00:05', cfg.fn_ahora()::date + time '00:35') RETURNING cita_id
                    """, ("p", paciente), ("m", medico));
                datos = new Datos(paciente, medico, cita);
            }

            await prueba(datos);
        }
        finally
        {
            await using var cn = await AbrirAsync();
            await EjecutarAsync(cn, null,
                "DELETE FROM cli.atencion WHERE paciente_id IN (SELECT paciente_id FROM pac.paciente WHERE nombres = @m)", ("m", marca));
            await EjecutarAsync(cn, null,
                "DELETE FROM pac.cita WHERE paciente_id IN (SELECT paciente_id FROM pac.paciente WHERE nombres = @m)", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM pac.paciente WHERE nombres = @m", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cat.medico WHERE nombre = @m", ("m", marca));
        }
    }

    private static Task<int> AtenderAsync(NpgsqlConnection cn, NpgsqlTransaction tx, Datos d) =>
        EscalarAsync<int>(cn, tx, CrearAtencion, ("p", d.Paciente), ("m", d.Medico), ("c", d.Cita));

    [Fact]
    public Task Dos_atenciones_simultaneas_desde_la_misma_cita_solo_guardan_una() => ConDatosAsync(async d =>
    {
        // 1) Funciones reales: la segunda espera el bloqueo de la cita; si la primera se revierte, se guarda.
        await using (var cnA = await AbrirAsync())
        await using (var cnB = await AbrirAsync())
        {
            await using var txA = await cnA.BeginTransactionAsync();
            await AtenderAsync(cnA, txA, d);

            await using var txB = await cnB.BeginTransactionAsync();
            var atender = AtenderAsync(cnB, txB, d);
            await EsperarBloqueoAsync(cnB, atender);

            await txA.RollbackAsync();
            await atender;
            await txB.RollbackAsync();
        }

        // 2) La primera se confirma (SQL directo con el mismo bloqueo de la cita) mientras la segunda espera: falla con 51319.
        await using (var cnA = await AbrirAsync())
        await using (var cnB = await AbrirAsync())
        {
            await using var txA = await cnA.BeginTransactionAsync();
            await EjecutarAsync(cnA, txA, "SELECT 1 FROM pac.cita WHERE cita_id = @c FOR UPDATE", ("c", d.Cita));
            await EjecutarAsync(cnA, txA, "UPDATE pac.cita SET estado = 'ATENDIDA' WHERE cita_id = @c", ("c", d.Cita));
            await EjecutarAsync(cnA, txA,
                "INSERT INTO cli.atencion (paciente_id, medico_id, cita_id, motivo) VALUES (@p, @m, @c, 'Control')",
                ("p", d.Paciente), ("m", d.Medico), ("c", d.Cita));

            await using var txB = await cnB.BeginTransactionAsync();
            var atender = AtenderAsync(cnB, txB, d);
            await EsperarBloqueoAsync(cnB, atender);

            await txA.CommitAsync();
            Assert.Equal("51319", (await Assert.ThrowsAsync<PostgresException>(() => atender)).SqlState);
        }

        await using var cn = await AbrirAsync();
        Assert.Equal(1L, await EscalarAsync<long>(cn, null, "SELECT count(*) FROM cli.atencion WHERE cita_id = @c", ("c", d.Cita)));
    });

    [Fact]
    public Task Dos_recetas_simultaneas_reciben_numeros_distintos_sin_esperarse() => ConDatosAsync(async d =>
    {
        int atencion;
        await using (var cn = await AbrirAsync())
            atencion = await EscalarAsync<int>(cn, null,
                "INSERT INTO cli.atencion (paciente_id, medico_id, motivo) VALUES (@p, @m, 'Control') RETURNING atencion_id",
                ("p", d.Paciente), ("m", d.Medico));

        async Task<long> RecetaAsync(NpgsqlConnection cn, NpgsqlTransaction tx)
        {
            var id = await EscalarAsync<int>(cn, tx,
                """SELECT cli.fn_receta_crear(@a, '[{"medicamento":"Suero oral","indicaciones":"Libre demanda"}]', NULL, NULL)""",
                ("a", atencion));
            return await EscalarAsync<long>(cn, tx, "SELECT numero FROM cli.receta WHERE receta_id = @id", ("id", id));
        }

        await using var cnA = await AbrirAsync();
        await using var cnB = await AbrirAsync();
        await using var txA = await cnA.BeginTransactionAsync();
        await using var txB = await cnB.BeginTransactionAsync();

        // Las dos quedan abiertas a la vez: la secuencia no bloquea y no repite números.
        var numeroA = await RecetaAsync(cnA, txA);
        var numeroB = await RecetaAsync(cnB, txB);
        Assert.NotEqual(numeroA, numeroB);

        await txA.RollbackAsync();
        await txB.RollbackAsync();
    });
}
