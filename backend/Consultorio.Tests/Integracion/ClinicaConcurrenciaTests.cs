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
        "SELECT cli.fn_atencion_crear((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @p, @m, @c, 'Control', NULL, NULL, NULL, NULL, NULL, NULL)";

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
                    INSERT INTO pac.cita (sucursal_id, paciente_id, medico_id, inicio, fin)
                    VALUES ((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @p, @m, cfg.fn_ahora()::date + time '00:05', cfg.fn_ahora()::date + time '00:35') RETURNING cita_id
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
                "INSERT INTO cli.atencion (sucursal_id, paciente_id, medico_id, cita_id, motivo) VALUES ((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @p, @m, @c, 'Control')",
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
    public Task Una_atencion_que_se_crea_mientras_se_elimina_el_historial_espera_y_no_queda_a_medias() => ConDatosAsync(async d =>
    {
        string nombre;
        await using (var cn = await AbrirAsync())
        {
            nombre = await EscalarAsync<string>(cn, null, "SELECT nombres || ' ' || apellidos FROM pac.paciente WHERE paciente_id = @p",
                ("p", d.Paciente));
            await EjecutarAsync(cn, null, "INSERT INTO cli.atencion (sucursal_id, paciente_id, medico_id, motivo) VALUES ((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @p, @m, 'Anterior')",
                ("p", d.Paciente), ("m", d.Medico));
        }
        const string Nueva = "SELECT cli.fn_atencion_crear((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @p, @m, NULL, 'Nueva', NULL, NULL, NULL, NULL, NULL, NULL)";

        // 1) Función real: la atención nueva espera el bloqueo del paciente; si el borrado se revierte, se crea.
        await using (var cnA = await AbrirAsync())
        await using (var cnB = await AbrirAsync())
        {
            await using var txA = await cnA.BeginTransactionAsync();
            await EjecutarAsync(cnA, txA, "SELECT cli.fn_historial_eliminar(@p, 'Prueba', @n, NULL, NULL)", ("p", d.Paciente), ("n", nombre));

            await using var txB = await cnB.BeginTransactionAsync();
            var crear = EscalarAsync<int>(cnB, txB, Nueva, ("p", d.Paciente), ("m", d.Medico));
            await EsperarBloqueoAsync(cnB, crear);

            await txA.RollbackAsync();
            await crear;
            Assert.Equal(2L, await EscalarAsync<long>(cnB, txB, "SELECT count(*) FROM cli.atencion WHERE paciente_id = @p", ("p", d.Paciente)));
            await txB.RollbackAsync();
        }

        // 2) El borrado se confirma (SQL directo con el mismo bloqueo) mientras la nueva espera: queda solo la nueva.
        await using (var cnA = await AbrirAsync())
        await using (var cnB = await AbrirAsync())
        {
            await using var txA = await cnA.BeginTransactionAsync();
            await EjecutarAsync(cnA, txA, "SELECT 1 FROM pac.paciente WHERE paciente_id = @p FOR UPDATE", ("p", d.Paciente));
            await EjecutarAsync(cnA, txA, "DELETE FROM cli.atencion WHERE paciente_id = @p", ("p", d.Paciente));

            await using var txB = await cnB.BeginTransactionAsync();
            var crear = EscalarAsync<int>(cnB, txB, Nueva, ("p", d.Paciente), ("m", d.Medico));
            await EsperarBloqueoAsync(cnB, crear);

            await txA.CommitAsync();
            await crear;
            Assert.Equal(["Nueva"], (await EscalarAsync<string[]>(cnB, txB,
                "SELECT array_agg(motivo) FROM cli.atencion WHERE paciente_id = @p", ("p", d.Paciente))));
            await txB.RollbackAsync();
        }
    });

    [Fact]
    public Task Dos_recetas_simultaneas_reciben_numeros_distintos_sin_esperarse() => ConDatosAsync(async d =>
    {
        int atencion;
        await using (var cn = await AbrirAsync())
            atencion = await EscalarAsync<int>(cn, null,
                "INSERT INTO cli.atencion (sucursal_id, paciente_id, medico_id, motivo) VALUES ((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @p, @m, 'Control') RETURNING atencion_id",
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

    // ---------- Fase 9A: constancias y notas aclaratorias ----------

    /// <summary>
    /// Atención de ayer y usuario ligado al médico, confirmados con SQL directo (sin bitácora). Al final se borran
    /// el usuario y, con ConDatosAsync, lo demás de la marca.
    /// </summary>
    private static Task ConMedicoLigadoAsync(Func<Datos, int, int, Task> prueba) => ConDatosAsync(async d =>
    {
        int atencion, usuario;
        string marca;
        await using (var cn = await AbrirAsync())
        {
            marca = await EscalarAsync<string>(cn, null, "SELECT nombres FROM pac.paciente WHERE paciente_id = @p", ("p", d.Paciente));
            atencion = await EscalarAsync<int>(cn, null,
                "INSERT INTO cli.atencion (sucursal_id, paciente_id, medico_id, motivo, fecha) VALUES ((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @p, @m, 'Control', cfg.fn_ahora() - interval '1 day') RETURNING atencion_id",
                ("p", d.Paciente), ("m", d.Medico));
            usuario = await EscalarAsync<int>(cn, null,
                """
                WITH u AS (
                    INSERT INTO seg.usuario (nombre_usuario, nombre_completo, contrasena_hash, rol_id, medico_id)
                    VALUES (@u, @n, 'x', (SELECT min(rol_id) FROM seg.rol WHERE NOT es_sistema), @m) RETURNING usuario_id),
                -- Con su sucursal en la misma sentencia: ninguna otra prueba ve un usuario sin sucursal
                us AS (INSERT INTO seg.usuario_sucursal (usuario_id, sucursal_id)
                       SELECT usuario_id, (SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI') FROM u)
                SELECT usuario_id FROM u
                """, ("u", "conc_" + Guid.NewGuid().ToString("N")), ("n", marca), ("m", d.Medico));
        }
        try
        {
            await prueba(d, atencion, usuario);
        }
        finally
        {
            await using var cn = await AbrirAsync();
            await EjecutarAsync(cn, null, "DELETE FROM seg.usuario_sucursal WHERE usuario_id = @u", ("u", usuario));
            await EjecutarAsync(cn, null, "DELETE FROM seg.usuario WHERE usuario_id = @u", ("u", usuario));
        }
    });

    [Fact]
    public Task Dos_constancias_simultaneas_reciben_numeros_distintos_sin_esperarse() => ConMedicoLigadoAsync(async (_, atencion, usuario) =>
    {
        async Task<long> ConstanciaAsync(NpgsqlConnection cn, NpgsqlTransaction tx)
        {
            var id = await EscalarAsync<int>(cn, tx,
                "SELECT cli.fn_constancia_crear((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @a, 'INCAPACIDAD', NULL, 2, NULL, @u, NULL)",
                ("a", atencion), ("u", usuario));
            return await EscalarAsync<long>(cn, tx, "SELECT numero FROM cli.constancia WHERE constancia_id = @id", ("id", id));
        }

        await using var cnA = await AbrirAsync();
        await using var cnB = await AbrirAsync();
        await using var txA = await cnA.BeginTransactionAsync();
        await using var txB = await cnB.BeginTransactionAsync();

        var numeroA = await ConstanciaAsync(cnA, txA);
        var numeroB = await ConstanciaAsync(cnB, txB);
        Assert.NotEqual(numeroA, numeroB);

        await txA.RollbackAsync();
        await txB.RollbackAsync();
    });

    [Fact]
    public Task Una_nota_que_se_crea_mientras_se_elimina_el_historial_espera_y_no_queda_huerfana() => ConMedicoLigadoAsync(async (d, atencion, usuario) =>
    {
        string nombre;
        await using (var cn = await AbrirAsync())
            nombre = await EscalarAsync<string>(cn, null, "SELECT nombres || ' ' || apellidos FROM pac.paciente WHERE paciente_id = @p",
                ("p", d.Paciente));
        Task<int> NotaAsync(NpgsqlConnection cn, NpgsqlTransaction tx) =>
            EscalarAsync<int>(cn, tx, "SELECT cli.fn_nota_crear(@a, 'Aclaración', @u, NULL)", ("a", atencion), ("u", usuario));

        // 1) Funciones reales: la nota espera el bloqueo de la atención; si el borrado se revierte, se crea.
        await using (var cnA = await AbrirAsync())
        await using (var cnB = await AbrirAsync())
        {
            await using var txA = await cnA.BeginTransactionAsync();
            await EjecutarAsync(cnA, txA, "SELECT cli.fn_historial_eliminar(@p, 'Prueba', @n, NULL, NULL)", ("p", d.Paciente), ("n", nombre));

            await using var txB = await cnB.BeginTransactionAsync();
            var nota = NotaAsync(cnB, txB);
            await EsperarBloqueoAsync(cnB, nota);

            await txA.RollbackAsync();
            await nota;
            await txB.RollbackAsync();
        }

        // 2) El borrado se confirma (SQL directo con el mismo bloqueo) mientras la nota espera: la nota falla (51410).
        await using (var cnA = await AbrirAsync())
        await using (var cnB = await AbrirAsync())
        {
            await using var txA = await cnA.BeginTransactionAsync();
            await EjecutarAsync(cnA, txA, "SELECT 1 FROM cli.atencion WHERE atencion_id = @a FOR UPDATE", ("a", atencion));
            await EjecutarAsync(cnA, txA, "DELETE FROM cli.atencion WHERE atencion_id = @a", ("a", atencion));

            await using var txB = await cnB.BeginTransactionAsync();
            var nota = NotaAsync(cnB, txB);
            await EsperarBloqueoAsync(cnB, nota);

            await txA.CommitAsync();
            Assert.Equal("51410", (await Assert.ThrowsAsync<PostgresException>(() => nota)).SqlState);
        }

        await using var cn2 = await AbrirAsync();
        Assert.Equal(0L, await EscalarAsync<long>(cn2, null, "SELECT count(*) FROM cli.nota_aclaratoria WHERE atencion_id = @a", ("a", atencion)));
    });
}
