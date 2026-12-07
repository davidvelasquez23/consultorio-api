using Consultorio.Tests.Infraestructura;
using Npgsql;
using static Consultorio.Tests.Infraestructura.Concurrencia;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Desactivar una sucursal mientras se crea una cita en ella (nivel 2 del orden de bloqueos):
/// pac.fn_cita_crear toma la sucursal FOR SHARE y la desactivación la toma FOR UPDATE.
/// Dos conexiones reales; patrón de <see cref="Concurrencia"/> (CLAUDE.md).
///
/// Lo confirmado (la sucursal, el paciente, el médico y la desactivación) va con SQL directo, sin bitácora;
/// pac.fn_cita_crear corre siempre en transacciones que se revierten o que fallan. Al final se borran
/// las citas, el paciente, el médico y la sucursal de la marca.
///
/// Corre sola (<see cref="ColeccionSucursalesConcurrencia"/>): mientras existe, su sucursal confirmada es
/// visible para las demás pruebas (el administrador tendría dos y el login le pediría elegir).
/// </summary>
[Collection(ColeccionSucursalesConcurrencia.Nombre)]
public sealed class SucursalesConcurrenciaTests
{
    private const string CrearCita = "SELECT pac.fn_cita_crear(@s, @p, @m, @i, 30, NULL, NULL, NULL)";

    // Lo que hace cfg.fn_sucursal_cambiar_estado (V031), sin bitácora: el candado de los cambios de estado y la
    // sucursal FOR UPDATE.
    private const string Desactivar =
        """
        SELECT pg_advisory_xact_lock(hashtext('cfg.fn_sucursal_cambiar_estado'));
        SELECT 1 FROM cfg.sucursal WHERE sucursal_id = @s FOR UPDATE;
        UPDATE cfg.sucursal SET activo = false WHERE sucursal_id = @s;
        """;

    private sealed record Datos(int Sucursal, int Paciente, int Medico, DateTime Inicio);

    private static async Task ConDatosAsync(Func<Datos, Task> prueba)
    {
        Requerir();
        var marca = Marca();
        try
        {
            Datos datos;
            await using (var cn = await AbrirAsync())
            {
                var sucursal = await EscalarAsync<int>(cn, null,
                    """
                    INSERT INTO cfg.sucursal (codigo, nombre, establecimiento)
                    SELECT @c, @m, (SELECT e FROM (SELECT '5' || lpad(n::text, 2, '0') AS e FROM generate_series(0, 99) n) x
                                    WHERE NOT EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.establecimiento = x.e) LIMIT 1)
                    RETURNING sucursal_id
                    """, ("c", "K" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()), ("m", marca));
                var paciente = await EscalarAsync<int>(cn, null,
                    """
                    INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo)
                    VALUES (@m, 'Sucursal', DATE '2000-01-01', 'F') RETURNING paciente_id
                    """, ("m", marca));
                var medico = await EscalarAsync<int>(cn, null,
                    "INSERT INTO cat.medico (nombre) VALUES (@n) RETURNING medico_id", ("n", $"{marca} Medico"));
                var inicio = await EscalarAsync<DateTime>(cn, null,
                    """
                    SELECT d::date + cfg.fn_parametro_valor('AGENDA_HORA_INICIO')::time
                    FROM generate_series(cfg.fn_ahora()::date + 30, cfg.fn_ahora()::date + 37, interval '1 day') AS g(d)
                    WHERE cfg.fn_agenda_atiende(d::date)
                    ORDER BY d LIMIT 1
                    """);
                datos = new Datos(sucursal, paciente, medico, inicio);
            }

            await prueba(datos);
        }
        finally
        {
            await using var cn = await AbrirAsync();
            await EjecutarAsync(cn, null,
                "DELETE FROM pac.cita WHERE paciente_id IN (SELECT paciente_id FROM pac.paciente WHERE nombres = @m)", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM pac.paciente WHERE nombres = @m", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cat.medico WHERE nombre = @m || ' Medico'", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cfg.sucursal WHERE nombre = @m", ("m", marca));
        }
    }

    private static Task<int> CitaAsync(NpgsqlConnection cn, NpgsqlTransaction tx, Datos d) =>
        EjecutarAsync(cn, tx, CrearCita, ("s", d.Sucursal), ("p", d.Paciente), ("m", d.Medico), ("i", d.Inicio));

    [Fact]
    public Task La_desactivacion_espera_a_la_cita_en_curso_y_la_cita_que_espera_a_la_desactivacion_falla() =>
        ConDatosAsync(async d =>
        {
            // 1) La cita llega primero: la desactivación espera a que termine
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txA = await cnA.BeginTransactionAsync();
                await CitaAsync(cnA, txA, d);

                await using var txB = await cnB.BeginTransactionAsync();
                var desactivar = EjecutarAsync(cnB, txB, Desactivar, ("s", d.Sucursal));
                await EsperarBloqueoAsync(cnB, desactivar);

                await txA.RollbackAsync();
                await desactivar;
                await txB.RollbackAsync();
            }

            // 2) La desactivación llega primero y se confirma: la cita que esperaba falla con 51139
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txB = await cnB.BeginTransactionAsync();
                await EjecutarAsync(cnB, txB, Desactivar, ("s", d.Sucursal));

                await using var txA = await cnA.BeginTransactionAsync();
                var crear = CitaAsync(cnA, txA, d);
                await EsperarBloqueoAsync(cnA, crear);

                await txB.CommitAsync();
                Assert.Equal("51139", (await Assert.ThrowsAsync<PostgresException>(() => crear)).SqlState);
            }

            await using var cn = await AbrirAsync();
            Assert.Equal(0L, await EscalarAsync<long>(cn, null,
                "SELECT count(*) FROM pac.cita WHERE paciente_id = @p", ("p", d.Paciente)));
        });
}

[CollectionDefinition(Nombre, DisableParallelization = true)]
public sealed class ColeccionSucursalesConcurrencia
{
    public const string Nombre = "Sucursales (concurrencia, sin paralelismo)";
}
