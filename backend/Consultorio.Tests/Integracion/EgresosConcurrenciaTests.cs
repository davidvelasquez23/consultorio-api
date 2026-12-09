using Consultorio.Tests.Infraestructura;
using Npgsql;
using static Consultorio.Tests.Infraestructura.Concurrencia;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Fase 7: gasto manual y compra con el mismo proveedor y número, dos consumos del mismo artículo, y consumo con
/// compra simultánea. Dos conexiones reales; patrón de <see cref="Concurrencia"/> (CLAUDE.md).
///
/// Lo confirmado (sucursal, proveedor, categorías, artículo, existencias y, en su caso, el encabezado de una compra
/// sin líneas) va con SQL directo, sin bitácora, movimientos ni egresos (los egresos no se pueden borrar), tomando los
/// mismos bloqueos que las funciones reales; egr.fn_gasto_registrar, egr.fn_consumo_registrar e inv.fn_compra_registrar
/// corren siempre en transacciones que se revierten o que fallan. Al final se borra todo lo de la marca.
///
/// Comparte la colección sin paralelismo de <see cref="InventarioConcurrenciaTests"/>: toca existencias y costos.
/// </summary>
[Collection(ColeccionInventarioConcurrencia.Nombre)]
public sealed class EgresosConcurrenciaTests
{
    private const string Usuario = "(SELECT usuario_id FROM seg.usuario WHERE nombre_usuario = 'admin')";

    private const string RegistrarGasto =
        "SELECT egr.fn_gasto_registrar(@s, @c, cfg.fn_ahora()::date, 10, @p, @f, 'Gasto concurrente', NULL, NULL, NULL, NULL, "
        + Usuario + ", NULL)";

    private const string RegistrarCompra =
        "SELECT inv.fn_compra_registrar(@s, @p, @f, cfg.fn_ahora()::date, jsonb_build_array(jsonb_build_object('articulo_id', @x, 'cantidad', @n, 'total', @t)), "
        + Usuario + ", NULL)";

    private const string RegistrarConsumo =
        "SELECT egr.fn_consumo_registrar(@s, NULL, NULL, NULL, jsonb_build_array(jsonb_build_object('articulo_id', @x, 'cantidad', @n)), "
        + Usuario + ", NULL)";

    private sealed record Datos(int Sucursal, int Proveedor, int Categoria, int X);

    /// <summary>Una sucursal, un proveedor, una categoría de gasto y un artículo con costo 2 y 5 unidades, confirmados.</summary>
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
                    SELECT @c, @m || ' 1', (SELECT e FROM (SELECT '6' || lpad(n::text, 2, '0') AS e FROM generate_series(0, 99) n) x
                                    WHERE NOT EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.establecimiento = x.e) LIMIT 1)
                    RETURNING sucursal_id
                    """, ("c", "K" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()), ("m", marca));
                var proveedor = await EscalarAsync<int>(cn, null,
                    "INSERT INTO cat.proveedor (nombre) VALUES (@m) RETURNING proveedor_id", ("m", marca));
                var categoriaGasto = await EscalarAsync<int>(cn, null,
                    "INSERT INTO cat.categoria_gasto (nombre) VALUES (@m) RETURNING categoria_gasto_id", ("m", marca));
                var categoria = await EscalarAsync<int>(cn, null,
                    "INSERT INTO cat.categoria_articulo (nombre) VALUES (@m) RETURNING categoria_articulo_id", ("m", marca));
                var x = await EscalarAsync<int>(cn, null,
                    """
                    INSERT INTO cat.articulo (nombre, categoria_articulo_id, impuesto_id, precio, costo_promedio)
                    VALUES (@n, @c, (SELECT min(impuesto_id) FROM cat.impuesto), 10, 2) RETURNING articulo_id
                    """, ("n", marca + " X"), ("c", categoria));
                await EjecutarAsync(cn, null, "INSERT INTO inv.existencia (articulo_id, sucursal_id, cantidad) VALUES (@x, @s, 5)",
                    ("x", x), ("s", sucursal));
                datos = new Datos(sucursal, proveedor, categoriaGasto, x);
            }

            await prueba(datos);
        }
        finally
        {
            await using var cn = await AbrirAsync();
            await EjecutarAsync(cn, null, "DELETE FROM inv.compra WHERE proveedor_id IN (SELECT proveedor_id FROM cat.proveedor WHERE nombre = @m)",
                ("m", marca));
            await EjecutarAsync(cn, null,
                "DELETE FROM inv.existencia WHERE articulo_id IN (SELECT articulo_id FROM cat.articulo WHERE nombre LIKE @m || ' %')",
                ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cat.articulo WHERE nombre LIKE @m || ' %'", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cat.categoria_articulo WHERE nombre = @m", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cat.categoria_gasto WHERE nombre = @m", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cat.proveedor WHERE nombre = @m", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cfg.sucursal WHERE nombre LIKE @m || ' %'", ("m", marca));
        }
    }

    private static async Task<T> ConLimiteAsync<T>(Task<T> tarea)
    {
        if (await Task.WhenAny(tarea, Task.Delay(TimeSpan.FromSeconds(20))) != tarea)
            Assert.Fail("La operación no terminó: posible espera circular.");
        return await tarea;
    }

    private static Task<int> ExistenciaAsync(NpgsqlConnection cn, NpgsqlTransaction? tx, int x, int s) =>
        EscalarAsync<int>(cn, tx, "SELECT cantidad FROM inv.existencia WHERE articulo_id = @x AND sucursal_id = @s", ("x", x), ("s", s));

    // ---------- Proveedor + número de documento ----------

    [Fact]
    public Task El_gasto_espera_a_la_compra_con_el_mismo_proveedor_y_numero_y_se_rechaza() =>
        ConDatosAsync(async d =>
        {
            await using var cnB = await AbrirAsync();
            await using var cnA = await AbrirAsync();

            // B: registra (y confirma) la compra de la factura R-55, con el candado del par que toman compras y gastos
            await using var txB = await cnB.BeginTransactionAsync();
            await EjecutarAsync(cnB, txB,
                """
                SELECT pg_advisory_xact_lock(hashtext('inv.compra'), hashtext(@p || ':' || upper(@f)));
                INSERT INTO inv.compra (sucursal_id, proveedor_id, numero_factura, fecha, total, usuario_creacion_id)
                VALUES (@s, @p, @f, cfg.fn_ahora()::date, 0, (SELECT usuario_id FROM seg.usuario WHERE nombre_usuario = 'admin'));
                """, ("s", d.Sucursal), ("p", d.Proveedor), ("f", "R-55"));

            // A: un gasto manual con el mismo par (en minúsculas); espera el candado
            await using var txA = await cnA.BeginTransactionAsync();
            var gasto = EscalarAsync<int>(cnA, txA, RegistrarGasto, ("s", d.Sucursal), ("c", d.Categoria), ("p", d.Proveedor), ("f", "r-55"));
            await EsperarBloqueoAsync(cnA, gasto);

            await txB.CommitAsync();
            Assert.Equal("51709", (await Assert.ThrowsAsync<PostgresException>(() => ConLimiteAsync(gasto))).SqlState);
            await txA.RollbackAsync();
        });

    [Fact]
    public Task La_compra_espera_al_gasto_con_el_mismo_proveedor_y_numero() =>
        ConDatosAsync(async d =>
        {
            await using var cnB = await AbrirAsync();
            await using var cnA = await AbrirAsync();

            // B: el gasto real (sin confirmar: los egresos no se borran) tiene el candado del par
            await using var txB = await cnB.BeginTransactionAsync();
            Assert.True(await EscalarAsync<int>(cnB, txB, RegistrarGasto,
                ("s", d.Sucursal), ("c", d.Categoria), ("p", d.Proveedor), ("f", "G-9")) > 0);

            // A: la compra con el mismo par espera
            await using var txA = await cnA.BeginTransactionAsync();
            var compra = EscalarAsync<int>(cnA, txA, RegistrarCompra,
                ("s", d.Sucursal), ("p", d.Proveedor), ("f", "g-9"), ("x", d.X), ("n", 1), ("t", 1m));
            await EsperarBloqueoAsync(cnA, compra);

            // Revertido el gasto, el par queda libre y la compra entra
            await txB.RollbackAsync();
            Assert.True(await ConLimiteAsync(compra) > 0);
            await txA.RollbackAsync();
        });

    // ---------- Consumo interno ----------

    [Fact]
    public Task Dos_consumos_del_mismo_articulo_no_sacan_mas_de_lo_que_hay() =>
        ConDatosAsync(async d =>
        {
            await using var cnB = await AbrirAsync();
            await using var cnA = await AbrirAsync();

            // B: un consumo confirmado de 3 de las 5 unidades (artículo FOR SHARE, existencia FOR UPDATE)
            await using var txB = await cnB.BeginTransactionAsync();
            await EjecutarAsync(cnB, txB,
                """
                SELECT 1 FROM cat.articulo WHERE articulo_id = @x FOR SHARE;
                SELECT 1 FROM inv.existencia WHERE articulo_id = @x AND sucursal_id = @s FOR UPDATE;
                UPDATE inv.existencia SET cantidad = cantidad - 3 WHERE articulo_id = @x AND sucursal_id = @s;
                """, ("x", d.X), ("s", d.Sucursal));

            // A: otro consumo de 3; espera la existencia
            await using var txA = await cnA.BeginTransactionAsync();
            var consumo = EscalarAsync<int>(cnA, txA, RegistrarConsumo, ("s", d.Sucursal), ("x", d.X), ("n", 3));
            await EsperarBloqueoAsync(cnA, consumo);

            await txB.CommitAsync();
            Assert.Equal("51512", (await Assert.ThrowsAsync<PostgresException>(() => ConLimiteAsync(consumo))).SqlState);
            await txA.RollbackAsync();

            await using var cn = await AbrirAsync();
            Assert.Equal(2, await ExistenciaAsync(cn, null, d.X, d.Sucursal));
        });

    [Fact]
    public Task El_consumo_espera_a_la_compra_del_articulo_y_se_valora_con_el_costo_nuevo() =>
        ConDatosAsync(async d =>
        {
            await using var cnB = await AbrirAsync();
            await using var cnA = await AbrirAsync();

            // B: una compra confirmada de 5 unidades a L 8 (artículo FOR NO KEY UPDATE, existencia FOR UPDATE)
            await using var txB = await cnB.BeginTransactionAsync();
            await EjecutarAsync(cnB, txB,
                """
                SELECT 1 FROM cat.articulo WHERE articulo_id = @x FOR NO KEY UPDATE;
                SELECT 1 FROM inv.existencia WHERE articulo_id = @x AND sucursal_id = @s FOR UPDATE;
                UPDATE inv.existencia SET cantidad = cantidad + 5 WHERE articulo_id = @x AND sucursal_id = @s;
                UPDATE cat.articulo SET costo_promedio = inv.fn_costo_promedio_calcular(5, costo_promedio, 5, 40) WHERE articulo_id = @x;
                """, ("x", d.X), ("s", d.Sucursal));

            // A: consumo de 8 (más que las 5 de antes); espera el artículo
            await using var txA = await cnA.BeginTransactionAsync();
            var consumo = EscalarAsync<int>(cnA, txA, RegistrarConsumo, ("s", d.Sucursal), ("x", d.X), ("n", 8));
            await EsperarBloqueoAsync(cnA, consumo);

            await txB.CommitAsync();
            var id = await ConLimiteAsync(consumo);

            // Ve las 10 unidades y el costo nuevo: (5·2 + 40) / 10 = 5 → 8 × 5 = 40
            Assert.Equal(2, await ExistenciaAsync(cnA, txA, d.X, d.Sucursal));
            Assert.Equal(40m, await EscalarAsync<decimal>(cnA, txA, "SELECT total FROM egr.consumo WHERE consumo_id = @id", ("id", id)));
            await txA.RollbackAsync();
        });

    [Fact]
    public Task La_compra_espera_al_consumo_que_tiene_el_articulo_y_no_hay_espera_circular() =>
        ConDatosAsync(async d =>
        {
            await using var cnB = await AbrirAsync();
            await using var cnA = await AbrirAsync();

            // B: el consumo real (sin confirmar) tiene el artículo FOR SHARE y la existencia FOR UPDATE
            await using var txB = await cnB.BeginTransactionAsync();
            Assert.True(await EscalarAsync<int>(cnB, txB, RegistrarConsumo, ("s", d.Sucursal), ("x", d.X), ("n", 2)) > 0);

            // A: una compra del mismo artículo espera (necesita el artículo FOR NO KEY UPDATE)
            await using var txA = await cnA.BeginTransactionAsync();
            var compra = EscalarAsync<int>(cnA, txA, RegistrarCompra,
                ("s", d.Sucursal), ("p", d.Proveedor), ("f", "F-C1"), ("x", d.X), ("n", 5), ("t", 10m));
            await EsperarBloqueoAsync(cnA, compra);

            await txB.RollbackAsync();
            Assert.True(await ConLimiteAsync(compra) > 0);
            Assert.Equal(10, await ExistenciaAsync(cnA, txA, d.X, d.Sucursal));
            await txA.RollbackAsync();
        });
}
