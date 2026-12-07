using Consultorio.Tests.Infraestructura;
using Npgsql;
using static Consultorio.Tests.Infraestructura.Concurrencia;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Fase 5A: ajustes simultáneos sobre las mismas existencias (nivel 9 del orden de bloqueos). Dos conexiones
/// reales; patrón de <see cref="Concurrencia"/> (CLAUDE.md).
///
/// Lo confirmado (sucursal, categoría, artículos y existencias) va con SQL directo, sin bitácora ni movimientos;
/// inv.fn_ajuste_registrar corre siempre en transacciones que se revierten o que fallan. El lado que confirma
/// toma los mismos bloqueos (existencia FOR UPDATE). Al final se borra todo lo de la marca.
///
/// Corre sola (<see cref="ColeccionInventarioConcurrencia"/>): el correlativo de ajustes es uno para todas
/// las sucursales, y otra prueba que lo tuviera tomado haría esperar a la función por otra razón.
/// </summary>
[Collection(ColeccionInventarioConcurrencia.Nombre)]
public sealed class InventarioConcurrenciaTests
{
    private const string Registrar =
        "SELECT inv.fn_ajuste_registrar(@s, 'MERMA_VENCIMIENTO', NULL, @lineas::jsonb, (SELECT usuario_id FROM seg.usuario WHERE nombre_usuario = 'admin'), NULL)";

    private sealed record Datos(int Sucursal, int X, int Y);

    /// <summary>Sucursal y dos artículos (x &lt; y) con 5 unidades cada uno en esa sucursal, confirmados.</summary>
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
                    SELECT @c, @m, (SELECT e FROM (SELECT '6' || lpad(n::text, 2, '0') AS e FROM generate_series(0, 99) n) x
                                    WHERE NOT EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.establecimiento = x.e) LIMIT 1)
                    RETURNING sucursal_id
                    """, ("c", "K" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()), ("m", marca));
                var categoria = await EscalarAsync<int>(cn, null,
                    "INSERT INTO cat.categoria_articulo (nombre) VALUES (@m) RETURNING categoria_articulo_id", ("m", marca));
                async Task<int> ArticuloAsync(string sufijo) => await EscalarAsync<int>(cn, null,
                    """
                    INSERT INTO cat.articulo (nombre, categoria_articulo_id, impuesto_id, precio, costo_promedio)
                    VALUES (@n, @c, (SELECT min(impuesto_id) FROM cat.impuesto), 10, 2) RETURNING articulo_id
                    """, ("n", $"{marca} {sufijo}"), ("c", categoria));
                var x = await ArticuloAsync("X");
                var y = await ArticuloAsync("Y");
                await EjecutarAsync(cn, null,
                    "INSERT INTO inv.existencia (articulo_id, sucursal_id, cantidad) VALUES (@x, @s, 5), (@y, @s, 5)",
                    ("x", x), ("y", y), ("s", sucursal));
                datos = new Datos(sucursal, Math.Min(x, y), Math.Max(x, y));
            }

            await prueba(datos);
        }
        finally
        {
            await using var cn = await AbrirAsync();
            await EjecutarAsync(cn, null,
                "DELETE FROM inv.existencia WHERE articulo_id IN (SELECT articulo_id FROM cat.articulo WHERE nombre LIKE @m || ' %')",
                ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cat.articulo WHERE nombre LIKE @m || ' %'", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cat.categoria_articulo WHERE nombre = @m", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cfg.sucursal WHERE nombre = @m", ("m", marca));
        }
    }

    private static string Lineas(params (int Articulo, int Cantidad)[] lineas) =>
        InventarioBaseTests.Lineas(lineas);

    // Lo que hace un ajuste confirmado sobre x, sin bitácora ni movimientos: la existencia FOR UPDATE y el cambio.
    private const string RestarX =
        """
        SELECT 1 FROM inv.existencia WHERE articulo_id = @x AND sucursal_id = @s FOR UPDATE;
        UPDATE inv.existencia SET cantidad = cantidad - @n WHERE articulo_id = @x AND sucursal_id = @s;
        """;

    [Fact]
    public Task Dos_ajustes_que_restan_el_mismo_articulo_el_segundo_espera_y_ve_lo_que_dejo_el_primero() =>
        ConDatosAsync(async d =>
        {
            // 1) El ajuste llega primero: el otro espera a que termine (y, al revertirse, sigue)
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txA = await cnA.BeginTransactionAsync();
                await EscalarAsync<int>(cnA, txA, Registrar, ("s", d.Sucursal), ("lineas", Lineas((d.X, -4))));

                await using var txB = await cnB.BeginTransactionAsync();
                var restar = EjecutarAsync(cnB, txB, RestarX, ("x", d.X), ("s", d.Sucursal), ("n", 4));
                await EsperarBloqueoAsync(cnB, restar);

                await txA.RollbackAsync();
                await restar;
                await txB.RollbackAsync();
            }

            // 2) El otro llega primero y confirma: el ajuste que esperaba ve la existencia nueva y no la deja negativa
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txB = await cnB.BeginTransactionAsync();
                await EjecutarAsync(cnB, txB, RestarX, ("x", d.X), ("s", d.Sucursal), ("n", 4));

                await using var txA = await cnA.BeginTransactionAsync();
                var ajuste = EscalarAsync<int>(cnA, txA, Registrar, ("s", d.Sucursal), ("lineas", Lineas((d.X, -4))));
                await EsperarBloqueoAsync(cnA, ajuste);

                await txB.CommitAsync();
                Assert.Equal("51512", (await Assert.ThrowsAsync<PostgresException>(() => ajuste)).SqlState);
            }

            await using var cn = await AbrirAsync();
            Assert.Equal(1, await EscalarAsync<int>(cn, null,
                "SELECT cantidad FROM inv.existencia WHERE articulo_id = @x AND sucursal_id = @s", ("x", d.X), ("s", d.Sucursal)));
        });

    [Fact]
    public Task Las_existencias_se_bloquean_por_articulo_ascendente_sin_importar_el_orden_de_las_lineas() =>
        ConDatosAsync(async d =>
        {
            await using var cnA = await AbrirAsync();
            await using var cnB = await AbrirAsync();

            // B toma x
            await using var txB = await cnB.BeginTransactionAsync();
            await EjecutarAsync(cnB, txB, "SELECT 1 FROM inv.existencia WHERE articulo_id = @x AND sucursal_id = @s FOR UPDATE",
                ("x", d.X), ("s", d.Sucursal));

            // El ajuste trae primero y, luego x: debe esperar en x sin haber tomado y
            await using var txA = await cnA.BeginTransactionAsync();
            var ajuste = EscalarAsync<int>(cnA, txA, Registrar, ("s", d.Sucursal), ("lineas", Lineas((d.Y, -1), (d.X, -1))));
            await EsperarBloqueoAsync(cnA, ajuste);

            // Por eso B toma y sin esperar (si el ajuste la tuviera, sería un deadlock)
            await EjecutarAsync(cnB, txB, "SET LOCAL lock_timeout = '3s'");
            await EjecutarAsync(cnB, txB, "SELECT 1 FROM inv.existencia WHERE articulo_id = @y AND sucursal_id = @s FOR UPDATE",
                ("y", d.Y), ("s", d.Sucursal));
            await txB.RollbackAsync();

            Assert.True(await ajuste > 0);
            await txA.RollbackAsync();
        });
}

[CollectionDefinition(Nombre, DisableParallelization = true)]
public sealed class ColeccionInventarioConcurrencia
{
    public const string Nombre = "Inventario (concurrencia, sin paralelismo)";
}
