using Consultorio.Tests.Infraestructura;
using Npgsql;
using static Consultorio.Tests.Infraestructura.Concurrencia;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Dos citas simultáneas en el mismo horario: solo una se guarda (por médico y por paciente).
/// Dos conexiones reales; patrón de <see cref="Concurrencia"/> (CLAUDE.md).
///
/// Lo confirmado (pacientes, médicos y la cita que gana) se inserta con SQL directo, sin bitácora;
/// pac.fn_cita_crear corre siempre en transacciones que se revierten o que fallan. Al final se
/// borran las citas, los pacientes y los médicos de la marca. El horario se toma de los
/// parámetros reales (no se cambian): el primer día de atención a partir de 30 días, a la hora de inicio.
/// </summary>
public sealed class AgendaConcurrenciaTests
{
    private const string CrearCita = "SELECT pac.fn_cita_crear((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @p, @m, @i, 30, NULL, NULL, NULL)";

    private sealed record Datos(int Paciente1, int Paciente2, int Medico1, int Medico2, DateTime Inicio);

    private static async Task ConDatosAsync(Func<Datos, Task> prueba)
    {
        Requerir();
        var marca = Marca();
        try
        {
            Datos datos;
            await using (var cn = await AbrirAsync())
            {
                async Task<int> Paciente(string sufijo) => await EscalarAsync<int>(cn, null,
                    """
                    INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo)
                    VALUES (@m, @s, DATE '2000-01-01', 'F') RETURNING paciente_id
                    """, ("m", marca), ("s", sufijo));
                async Task<int> Medico(string sufijo) => await EscalarAsync<int>(cn, null,
                    "INSERT INTO cat.medico (nombre) VALUES (@n) RETURNING medico_id", ("n", $"{marca} {sufijo}"));
                var inicio = await EscalarAsync<DateTime>(cn, null,
                    """
                    SELECT d::date + cfg.fn_parametro_valor('AGENDA_HORA_INICIO')::time
                    FROM generate_series(cfg.fn_ahora()::date + 30, cfg.fn_ahora()::date + 37, interval '1 day') AS g(d)
                    WHERE cfg.fn_agenda_atiende(d::date)
                    ORDER BY d LIMIT 1
                    """);
                datos = new Datos(await Paciente("Uno"), await Paciente("Dos"), await Medico("Uno"), await Medico("Dos"), inicio);
            }

            await prueba(datos);
        }
        finally
        {
            await using var cn = await AbrirAsync();
            await EjecutarAsync(cn, null,
                "DELETE FROM pac.cita WHERE paciente_id IN (SELECT paciente_id FROM pac.paciente WHERE nombres = @m)", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM pac.paciente WHERE nombres = @m", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cat.medico WHERE nombre LIKE @m || ' %'", ("m", marca));
        }
    }

    private static Task<int> CitaAsync(NpgsqlConnection cn, NpgsqlTransaction tx, int paciente, int medico, DateTime inicio) =>
        EjecutarAsync(cn, tx, CrearCita, ("p", paciente), ("m", medico), ("i", inicio));

    /// <summary>
    /// 1) Funciones reales: la segunda espera a la primera y, si esta se revierte, se guarda.
    /// 2) La primera se confirma mientras la segunda espera: la segunda falla con el código esperado.
    /// </summary>
    private static async Task CompetirAsync(Datos d, (int Paciente, int Medico) primera, (int Paciente, int Medico) segunda,
        string codigoEsperado)
    {
        await using (var cnA = await AbrirAsync())
        await using (var cnB = await AbrirAsync())
        {
            await using var txA = await cnA.BeginTransactionAsync();
            await CitaAsync(cnA, txA, primera.Paciente, primera.Medico, d.Inicio);

            await using var txB = await cnB.BeginTransactionAsync();
            var crear = CitaAsync(cnB, txB, segunda.Paciente, segunda.Medico, d.Inicio.AddMinutes(10));
            await EsperarBloqueoAsync(cnB, crear);

            await txA.RollbackAsync();
            await crear; // la primera no quedó: la segunda se guarda
            await txB.RollbackAsync();
        }

        await using (var cnA = await AbrirAsync())
        await using (var cnB = await AbrirAsync())
        {
            await using var txA = await cnA.BeginTransactionAsync();
            await EjecutarAsync(cnA, txA,
                "INSERT INTO pac.cita (sucursal_id, paciente_id, medico_id, inicio, fin) VALUES ((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @p, @m, @i, @f)",
                ("p", primera.Paciente), ("m", primera.Medico), ("i", d.Inicio), ("f", d.Inicio.AddMinutes(30)));

            await using var txB = await cnB.BeginTransactionAsync();
            var crear = CitaAsync(cnB, txB, segunda.Paciente, segunda.Medico, d.Inicio.AddMinutes(10));
            await EsperarBloqueoAsync(cnB, crear);

            await txA.CommitAsync();
            Assert.Equal(codigoEsperado, (await Assert.ThrowsAsync<PostgresException>(() => crear)).SqlState);
        }

        await using var cn = await AbrirAsync();
        Assert.Equal(1L, await EscalarAsync<long>(cn, null,
            "SELECT count(*) FROM pac.cita WHERE paciente_id IN (@p1, @p2) AND estado = 'PROGRAMADA'",
            ("p1", d.Paciente1), ("p2", d.Paciente2)));
    }

    [Fact]
    public Task Dos_citas_simultaneas_del_mismo_medico_en_el_mismo_horario_solo_guardan_una() =>
        ConDatosAsync(d => CompetirAsync(d, (d.Paciente1, d.Medico1), (d.Paciente2, d.Medico1), "51317"));

    [Fact]
    public Task Dos_citas_simultaneas_del_mismo_paciente_en_el_mismo_horario_solo_guardan_una() =>
        ConDatosAsync(d => CompetirAsync(d, (d.Paciente1, d.Medico1), (d.Paciente1, d.Medico2), "51318"));
}
