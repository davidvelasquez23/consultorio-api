using Consultorio.Tests.Infraestructura;
using Npgsql;
using static Consultorio.Tests.Infraestructura.Concurrencia;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Fase 9C: cierre de mes con dos conexiones reales; patrón de <see cref="Concurrencia"/> (CLAUDE.md).
///
/// Lo confirmado va con SQL directo, sin bitácora: una sucursal y una categoría de gasto marcadas "[CONCURRENCIA] …" y
/// filas de cfg.cierre_mes del año 2000 (el lado que confirma toma los mismos candados que las funciones reales). Las
/// funciones reales (registrar un gasto, cerrar el mes) corren en transacciones que se revierten.
///
/// cfg.cierre_mes no se borra (cfg.fn_cierre_mes_proteger, 51145). La limpieza usa la excepción de V048, autorizada por
/// el usuario: cfg.limpiando_pruebas_concurrencia = 'si' solo en su transacción, y solo filas del año 2000. La Fase 10
/// revisa ese mecanismo antes de producción.
///
/// Comparte la colección sin paralelismo de <see cref="InventarioConcurrenciaTests"/>: mientras una fila del 2000 está
/// confirmada, ninguna otra prueba del cierre (ni la fecha del sistema) corre a la vez.
/// </summary>
[Collection(ColeccionInventarioConcurrencia.Nombre)]
public sealed class CierreMesConcurrenciaTests
{
    private const string Admin = "(SELECT usuario_id FROM seg.usuario WHERE nombre_usuario = 'admin')";

    private const string Gasto =
        "SELECT egr.fn_gasto_registrar(@s, @c, DATE '2000-01-15', 25, NULL, NULL, 'Pago de la prueba', NULL, NULL, NULL, NULL, "
        + Admin + ", NULL)";

    private const string Cerrar = "SELECT cfg.fn_mes_cerrar(2000, @mes, " + Admin + ", NULL)";

    /// <summary>Fila de cierre confirmada con SQL directo (sin bitácora).</summary>
    private const string FilaCierre =
        "INSERT INTO cfg.cierre_mes (anio, mes, estado, fecha_cierre) VALUES (2000, 1, @estado, cfg.fn_ahora())";

    /// <summary>Borra lo del año 2000 con la excepción de V048 (solo en esta transacción).</summary>
    private const string Limpiar =
        """
        SELECT set_config('cfg.limpiando_pruebas_concurrencia', 'si', true);
        DELETE FROM cfg.cierre_mes_historial WHERE anio = 2000;
        DELETE FROM cfg.cierre_mes WHERE anio = 2000;
        """;

    private sealed record Datos(int Sucursal, int Categoria);

    private static async Task LimpiarAsync(NpgsqlConnection cn)
    {
        await using var tx = await cn.BeginTransactionAsync();
        await EjecutarAsync(cn, tx, Limpiar);
        await tx.CommitAsync();
    }

    private static async Task ConDatosAsync(Func<Datos, Task> prueba)
    {
        Requerir();
        var marca = Marca();
        try
        {
            Datos datos;
            await using (var cn = await AbrirAsync())
            {
                // Restos de una ejecución interrumpida
                await LimpiarAsync(cn);
                var s = await EscalarAsync<int>(cn, null,
                    """
                    INSERT INTO cfg.sucursal (codigo, nombre, establecimiento)
                    SELECT @c, @m, (SELECT e FROM (SELECT '7' || lpad(n::text, 2, '0') AS e FROM generate_series(0, 99) n) x
                                    WHERE NOT EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.establecimiento = x.e) LIMIT 1)
                    RETURNING sucursal_id
                    """, ("c", "K" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()), ("m", marca));
                var c = await EscalarAsync<int>(cn, null,
                    "INSERT INTO cat.categoria_gasto (nombre) VALUES (@m) RETURNING categoria_gasto_id", ("m", marca));
                datos = new Datos(s, c);
            }

            await prueba(datos);
        }
        finally
        {
            await using var cn = await AbrirAsync();
            await LimpiarAsync(cn);
            await EjecutarAsync(cn, null, "DELETE FROM cat.categoria_gasto WHERE nombre = @m", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cfg.sucursal WHERE nombre = @m", ("m", marca));
        }
    }

    private static async Task<T> ConLimiteAsync<T>(Task<T> tarea)
    {
        if (await Task.WhenAny(tarea, Task.Delay(TimeSpan.FromSeconds(20))) != tarea)
            Assert.Fail("La operación no terminó: posible espera circular.");
        return await tarea;
    }

    [Fact]
    public Task Una_operacion_espera_al_cierre_en_curso_y_al_confirmarse_falla_porque_el_mes_quedo_cerrado() =>
        ConDatosAsync(async d =>
        {
            await using var cnA = await AbrirAsync();
            await using var cnB = await AbrirAsync();

            // A: cierra enero de 2000 con SQL directo y el mismo candado exclusivo del mes que cfg.fn_mes_cerrar
            await using var txA = await cnA.BeginTransactionAsync();
            await EjecutarAsync(cnA, txA, "SELECT pg_advisory_xact_lock(hashtext('cfg.cierre_mes'), 200001)");
            await EjecutarAsync(cnA, txA, FilaCierre, ("estado", "CERRADO"));

            // B: un gasto de ese mes espera el candado compartido del mes
            await using var txB = await cnB.BeginTransactionAsync();
            var gasto = EscalarAsync<int>(cnB, txB, Gasto, ("s", d.Sucursal), ("c", d.Categoria));
            await EsperarBloqueoAsync(cnB, gasto);

            // A confirma: B ve el mes cerrado
            await txA.CommitAsync();
            var error = await Assert.ThrowsAsync<PostgresException>(() => ConLimiteAsync(gasto));
            Assert.Equal("51123", error.SqlState);
            await txB.RollbackAsync();
        });

    [Fact]
    public Task El_cierre_espera_a_la_operacion_en_curso_del_mes_y_luego_cierra() =>
        ConDatosAsync(async d =>
        {
            // Enero de 2000 reabierto: es el siguiente por cerrar (el inicio es la fila más antigua)
            await using (var cn = await AbrirAsync())
                await EjecutarAsync(cn, null, FilaCierre, ("estado", "REABIERTO"));

            await using var cnA = await AbrirAsync();
            await using var cnB = await AbrirAsync();

            // A: un gasto de enero de 2000 en curso (candado compartido del mes)
            await using var txA = await cnA.BeginTransactionAsync();
            await EscalarAsync<int>(cnA, txA, Gasto, ("s", d.Sucursal), ("c", d.Categoria));

            // B: el cierre real de enero espera el candado exclusivo del mes
            await using var txB = await cnB.BeginTransactionAsync();
            var cierre = EscalarAsync<int>(cnB, txB, Cerrar, ("mes", 1));
            await EsperarBloqueoAsync(cnB, cierre);

            // A se revierte: B cierra (versión 2, porque estaba reabierto)
            await txA.RollbackAsync();
            Assert.True(await ConLimiteAsync(cierre) > 0);
            Assert.Equal(("CERRADO", 2), await LeerEstadoAsync(cnB, txB));
            await txB.RollbackAsync();
        });

    [Fact]
    public Task Cerrar_espera_a_una_reapertura_en_curso_y_despues_ya_no_es_el_mes_siguiente() =>
        ConDatosAsync(async d =>
        {
            await using (var cn = await AbrirAsync())
                await EjecutarAsync(cn, null, FilaCierre, ("estado", "CERRADO"));

            await using var cnA = await AbrirAsync();
            await using var cnB = await AbrirAsync();

            // A: reabre enero de 2000 con SQL directo y el mismo candado de acción que cfg.fn_mes_reabrir
            await using var txA = await cnA.BeginTransactionAsync();
            await EjecutarAsync(cnA, txA,
                """
                SELECT pg_advisory_xact_lock(hashtext('cfg.cierre_mes_accion'), 0);
                SELECT pg_advisory_xact_lock(hashtext('cfg.cierre_mes'), 200001);
                UPDATE cfg.cierre_mes SET estado = 'REABIERTO', fecha_reapertura = cfg.fn_ahora(), motivo_reapertura = 'Prueba'
                WHERE anio = 2000 AND mes = 1;
                """);

            // B: cerrar febrero (el siguiente mientras enero está cerrado) espera el candado de acción
            await using var txB = await cnB.BeginTransactionAsync();
            var cierre = EscalarAsync<int>(cnB, txB, Cerrar, ("mes", 2));
            await EsperarBloqueoAsync(cnB, cierre);

            // A confirma: el siguiente vuelve a ser enero y B falla
            await txA.CommitAsync();
            var error = await Assert.ThrowsAsync<PostgresException>(() => ConLimiteAsync(cierre));
            Assert.Equal("51141", error.SqlState);
            await txB.RollbackAsync();
            _ = d;
        });

    private static async Task<(string, int)> LeerEstadoAsync(NpgsqlConnection cn, NpgsqlTransaction tx)
    {
        await using var cmd = new NpgsqlCommand("SELECT estado, version FROM cfg.cierre_mes WHERE anio = 2000 AND mes = 1", cn, tx);
        await using var r = await cmd.ExecuteReaderAsync();
        Assert.True(await r.ReadAsync());
        return (r.GetString(0), r.GetInt32(1));
    }
}
