using Consultorio.Tests.Infraestructura;
using Npgsql;
using static Consultorio.Tests.Infraestructura.Concurrencia;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Fase 9B: caja con dos conexiones reales; patrón de <see cref="Concurrencia"/> (CLAUDE.md).
///
/// Lo confirmado es solo una sucursal y un usuario, con SQL directo y la marca; se borran al final. Las cajas no se
/// pueden borrar (fac.fn_caja_proteger, 51660), así que nunca se confirma una: las dos funciones reales corren en
/// transacciones que se revierten y la prueba demuestra que la segunda espera a la primera y termina bien después.
///
/// Comparte la colección sin paralelismo de <see cref="InventarioConcurrenciaTests"/>.
/// </summary>
[Collection(ColeccionInventarioConcurrencia.Nombre)]
public sealed class CajaConcurrenciaTests
{
    private const string Abrir = "SELECT fac.fn_caja_abrir(@s, 50, @u, NULL)";

    private sealed record Datos(int Sucursal, int Usuario);

    private static async Task ConDatosAsync(Func<Datos, Task> prueba)
    {
        Requerir();
        var marca = Marca();
        try
        {
            Datos datos;
            await using (var cn = await AbrirAsync())
            {
                var s = await EscalarAsync<int>(cn, null,
                    """
                    INSERT INTO cfg.sucursal (codigo, nombre, establecimiento)
                    SELECT @c, @m, (SELECT e FROM (SELECT '7' || lpad(n::text, 2, '0') AS e FROM generate_series(0, 99) n) x
                                    WHERE NOT EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.establecimiento = x.e) LIMIT 1)
                    RETURNING sucursal_id
                    """, ("c", "K" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()), ("m", marca));
                var u = await EscalarAsync<int>(cn, null,
                    """
                    INSERT INTO seg.usuario (nombre_usuario, nombre_completo, contrasena_hash, rol_id, debe_cambiar_contrasena)
                    VALUES (@n, @m, 'x', (SELECT rol_id FROM seg.rol WHERE nombre = 'Recepción'), false)
                    RETURNING usuario_id
                    """, ("n", DbPrueba.NombreUnico("caj")), ("m", marca));
                datos = new Datos(s, u);
            }

            await prueba(datos);
        }
        finally
        {
            await using var cn = await AbrirAsync();
            await EjecutarAsync(cn, null, "DELETE FROM seg.usuario WHERE nombre_completo = @m", ("m", marca));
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
    public Task Dos_aperturas_simultaneas_del_mismo_usuario_se_esperan_y_queda_una_sola_caja() =>
        ConDatosAsync(async d =>
        {
            await using var cnA = await AbrirAsync();
            await using var cnB = await AbrirAsync();

            // A: abre su caja (sin confirmar)
            await using var txA = await cnA.BeginTransactionAsync();
            await EscalarAsync<int>(cnA, txA, Abrir, ("s", d.Sucursal), ("u", d.Usuario));

            // B: la misma apertura espera el candado de la caja del usuario
            await using var txB = await cnB.BeginTransactionAsync();
            var apertura = EscalarAsync<int>(cnB, txB, Abrir, ("s", d.Sucursal), ("u", d.Usuario));
            await EsperarBloqueoAsync(cnB, apertura);

            // A se revierte: B abre la suya y es la única abierta del usuario
            await txA.RollbackAsync();
            var caja = await ConLimiteAsync(apertura);
            Assert.Equal(1L, await EscalarAsync<long>(cnB, txB,
                "SELECT count(*) FROM fac.caja_sesion WHERE usuario_id = @u AND estado = 'ABIERTA'", ("u", d.Usuario)));
            Assert.True(caja > 0);
            await txB.RollbackAsync();
        });

    [Fact]
    public Task Desactivar_la_sucursal_espera_a_la_apertura_en_curso_y_la_apertura_espera_a_la_desactivacion() =>
        ConDatosAsync(async d =>
        {
            const string Desactivar = "SELECT cfg.fn_sucursal_cambiar_estado(@s, false, NULL, NULL)";

            // 1) Apertura en curso (sucursal FOR SHARE): la desactivación espera; al revertirse, desactiva
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txA = await cnA.BeginTransactionAsync();
                await EscalarAsync<int>(cnA, txA, Abrir, ("s", d.Sucursal), ("u", d.Usuario));

                await using var txB = await cnB.BeginTransactionAsync();
                var desactivacion = EjecutarAsync(cnB, txB, Desactivar, ("s", d.Sucursal));
                await EsperarBloqueoAsync(cnB, desactivacion);
                await txA.RollbackAsync();
                await ConLimiteAsync(desactivacion);
                Assert.False(await EscalarAsync<bool>(cnB, txB, "SELECT activo FROM cfg.sucursal WHERE sucursal_id = @s", ("s", d.Sucursal)));
                await txB.RollbackAsync();
            }

            // 2) Desactivación en curso (sucursal FOR UPDATE): la apertura espera y, al confirmarse, falla con 51139
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txA = await cnA.BeginTransactionAsync();
                // Mismo bloqueo que cfg.fn_sucursal_cambiar_estado, con SQL directo (sin bitácora): se confirma
                await EjecutarAsync(cnA, txA,
                    """
                    SELECT 1 FROM cfg.sucursal WHERE sucursal_id = @s FOR UPDATE;
                    UPDATE cfg.sucursal SET activo = false WHERE sucursal_id = @s;
                    """, ("s", d.Sucursal));

                await using var txB = await cnB.BeginTransactionAsync();
                var apertura = EscalarAsync<int>(cnB, txB, Abrir, ("s", d.Sucursal), ("u", d.Usuario));
                await EsperarBloqueoAsync(cnB, apertura);
                await txA.CommitAsync();
                var e = await Assert.ThrowsAsync<PostgresException>(() => ConLimiteAsync(apertura));
                Assert.Equal("51139", e.SqlState);
                await txB.RollbackAsync();
            }
        });
}
