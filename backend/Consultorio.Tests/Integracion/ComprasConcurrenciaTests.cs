using Consultorio.Tests.Infraestructura;
using Npgsql;
using static Consultorio.Tests.Infraestructura.Concurrencia;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Fase 5B: compras simultáneas con otras compras y con ajustes sobre el mismo artículo, y dos compras con el
/// mismo proveedor y factura. Dos o tres conexiones reales; patrón de <see cref="Concurrencia"/> (CLAUDE.md).
///
/// Lo confirmado (sucursales, proveedor, categoría, artículo, existencias, y en su caso el encabezado de una
/// compra sin líneas) va con SQL directo, sin bitácora ni movimientos, tomando los mismos bloqueos que las
/// funciones reales; inv.fn_compra_registrar e inv.fn_ajuste_registrar corren siempre en transacciones que se
/// revierten o que fallan. Al final se borra todo lo de la marca.
///
/// Comparte la colección sin paralelismo de <see cref="InventarioConcurrenciaTests"/>: el ajuste usa el
/// correlativo global.
/// </summary>
[Collection(ColeccionInventarioConcurrencia.Nombre)]
public sealed class ComprasConcurrenciaTests
{
    private const string Usuario = "(SELECT usuario_id FROM seg.usuario WHERE nombre_usuario = 'admin')";

    private const string RegistrarCompra =
        "SELECT inv.fn_compra_registrar(@s, @p, @f, cfg.fn_ahora()::date, jsonb_build_array(jsonb_build_object('articulo_id', @x, 'cantidad', @n, 'total', @t)), "
        + Usuario + ", NULL)";

    private const string RegistrarAjuste =
        "SELECT inv.fn_ajuste_registrar(@s, 'MERMA_VENCIMIENTO', NULL, jsonb_build_array(jsonb_build_object('articulo_id', @x, 'cantidad', @n)), "
        + Usuario + ", NULL)";

    private sealed record Datos(int S1, int S2, int Proveedor, int X);

    /// <summary>Dos sucursales, un proveedor y un artículo con costo 2 y 5 unidades en cada sucursal, confirmados.</summary>
    private static async Task ConDatosAsync(Func<Datos, Task> prueba)
    {
        Requerir();
        var marca = Marca();
        try
        {
            Datos datos;
            await using (var cn = await AbrirAsync())
            {
                async Task<int> SucursalAsync(string sufijo) => await EscalarAsync<int>(cn, null,
                    """
                    INSERT INTO cfg.sucursal (codigo, nombre, establecimiento)
                    SELECT @c, @m || ' ' || @sufijo, (SELECT e FROM (SELECT '6' || lpad(n::text, 2, '0') AS e FROM generate_series(0, 99) n) x
                                    WHERE NOT EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.establecimiento = x.e) LIMIT 1)
                    RETURNING sucursal_id
                    """, ("c", "K" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()), ("m", marca), ("sufijo", sufijo));
                var s1 = await SucursalAsync("1");
                var s2 = await SucursalAsync("2");
                var proveedor = await EscalarAsync<int>(cn, null,
                    "INSERT INTO cat.proveedor (nombre) VALUES (@m) RETURNING proveedor_id", ("m", marca));
                var categoria = await EscalarAsync<int>(cn, null,
                    "INSERT INTO cat.categoria_articulo (nombre) VALUES (@m) RETURNING categoria_articulo_id", ("m", marca));
                var x = await EscalarAsync<int>(cn, null,
                    """
                    INSERT INTO cat.articulo (nombre, categoria_articulo_id, impuesto_id, precio, costo_promedio)
                    VALUES (@n, @c, (SELECT min(impuesto_id) FROM cat.impuesto), 10, 2) RETURNING articulo_id
                    """, ("n", marca + " X"), ("c", categoria));
                await EjecutarAsync(cn, null,
                    "INSERT INTO inv.existencia (articulo_id, sucursal_id, cantidad) VALUES (@x, @s1, 5), (@x, @s2, 5)",
                    ("x", x), ("s1", s1), ("s2", s2));
                datos = new Datos(s1, s2, proveedor, x);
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

    private static Task<decimal> CostoAsync(NpgsqlConnection cn, NpgsqlTransaction? tx, int x) =>
        EscalarAsync<decimal>(cn, tx, "SELECT costo_promedio FROM cat.articulo WHERE articulo_id = @x", ("x", x));

    private static Task<int> ExistenciaAsync(NpgsqlConnection cn, NpgsqlTransaction? tx, int x, int s) =>
        EscalarAsync<int>(cn, tx, "SELECT cantidad FROM inv.existencia WHERE articulo_id = @x AND sucursal_id = @s", ("x", x), ("s", s));

    [Fact]
    public Task La_compra_espera_al_ajuste_de_otra_sucursal_y_calcula_el_costo_con_la_existencia_total_nueva() =>
        ConDatosAsync(async d =>
        {
            await using var cnB = await AbrirAsync();
            await using var cnA = await AbrirAsync();

            // B: un ajuste confirmado que suma 10 en la sucursal 2 (artículo FOR SHARE, existencia FOR UPDATE)
            await using var txB = await cnB.BeginTransactionAsync();
            await EjecutarAsync(cnB, txB,
                """
                SELECT 1 FROM cat.articulo WHERE articulo_id = @x FOR SHARE;
                SELECT 1 FROM inv.existencia WHERE articulo_id = @x AND sucursal_id = @s FOR UPDATE;
                UPDATE inv.existencia SET cantidad = cantidad + 10 WHERE articulo_id = @x AND sucursal_id = @s;
                """, ("x", d.X), ("s", d.S2));

            // A: compra de 10 unidades por L 100 en la sucursal 1; espera al ajuste (el artículo FOR NO KEY UPDATE)
            await using var txA = await cnA.BeginTransactionAsync();
            var compra = EscalarAsync<int>(cnA, txA, RegistrarCompra,
                ("s", d.S1), ("p", d.Proveedor), ("f", "F-1"), ("x", d.X), ("n", 10), ("t", 100m));
            await EsperarBloqueoAsync(cnA, compra);

            await txB.CommitAsync();
            Assert.True(await ConLimiteAsync(compra) > 0);

            // Existencia total que vio: 5 + 15 = 20 al costo 2 → (20·2 + 100) / 30
            Assert.Equal(4.666667m, await CostoAsync(cnA, txA, d.X));
            Assert.Equal(15, await ExistenciaAsync(cnA, txA, d.X, d.S1));
            await txA.RollbackAsync();
        });

    [Fact]
    public Task Dos_compras_y_un_ajuste_simultaneos_sobre_el_mismo_articulo_terminan_con_existencia_y_costo_correctos() =>
        ConDatosAsync(async d =>
        {
            await using var cnB = await AbrirAsync();
            await using var cnA = await AbrirAsync();
            await using var cnC = await AbrirAsync();

            // B: una compra confirmada de 10 unidades a L 5 en la sucursal 2 (mismos bloqueos que la función)
            await using var txB = await cnB.BeginTransactionAsync();
            await EjecutarAsync(cnB, txB,
                """
                SELECT 1 FROM cat.articulo WHERE articulo_id = @x FOR NO KEY UPDATE;
                SELECT 1 FROM inv.existencia WHERE articulo_id = @x AND sucursal_id = @s FOR UPDATE;
                UPDATE inv.existencia SET cantidad = cantidad + 10 WHERE articulo_id = @x AND sucursal_id = @s;
                UPDATE cat.articulo SET costo_promedio = inv.fn_costo_promedio_calcular(10, costo_promedio, 10, 50) WHERE articulo_id = @x;
                """, ("x", d.X), ("s", d.S2));

            // A: compra de 10 a L 8 en la sucursal 1; C: ajuste que resta 1 en la sucursal 1. Ambos esperan a B.
            await using var txA = await cnA.BeginTransactionAsync();
            var compra = EscalarAsync<int>(cnA, txA, RegistrarCompra,
                ("s", d.S1), ("p", d.Proveedor), ("f", "F-A"), ("x", d.X), ("n", 10), ("t", 80m));
            await EsperarBloqueoAsync(cnA, compra);
            await using var txC = await cnC.BeginTransactionAsync();
            var ajuste = EscalarAsync<int>(cnC, txC, RegistrarAjuste, ("s", d.S1), ("x", d.X), ("n", -1));
            await EsperarBloqueoAsync(cnC, ajuste);

            await txB.CommitAsync();

            // A va primero (llegó antes): ve la existencia total 20 al costo 3.5 → (20·3.5 + 80) / 30 = 5
            Assert.True(await ConLimiteAsync(compra) > 0);
            Assert.Equal(5m, await CostoAsync(cnA, txA, d.X));
            Assert.Equal(15, await ExistenciaAsync(cnA, txA, d.X, d.S1));

            // El ajuste sigue esperando a la compra (que tiene el artículo); se revierte la compra y el ajuste sigue
            await EsperarBloqueoAsync(cnC, ajuste);
            await txA.RollbackAsync();
            Assert.True(await ConLimiteAsync(ajuste) > 0);
            Assert.Equal(4, await ExistenciaAsync(cnC, txC, d.X, d.S1));
            Assert.Equal(3.5m, await CostoAsync(cnC, txC, d.X)); // el ajuste no cambia el costo
            await txC.RollbackAsync();

            await using var cn = await AbrirAsync();
            Assert.Equal(3.5m, await CostoAsync(cn, null, d.X));
            Assert.Equal(5, await ExistenciaAsync(cn, null, d.X, d.S1));
            Assert.Equal(15, await ExistenciaAsync(cn, null, d.X, d.S2));
        });

    [Fact]
    public Task Dos_compras_con_el_mismo_proveedor_y_factura_solo_entra_una() =>
        ConDatosAsync(async d =>
        {
            await using var cnB = await AbrirAsync();
            await using var cnA = await AbrirAsync();

            // B: registra (y confirma) la factura F-77, con el mismo candado del par que toma la función
            await using var txB = await cnB.BeginTransactionAsync();
            await EjecutarAsync(cnB, txB,
                """
                SELECT pg_advisory_xact_lock(hashtext('inv.compra'), hashtext(@p || ':' || upper(@f)));
                INSERT INTO inv.compra (sucursal_id, proveedor_id, numero_factura, fecha, total, usuario_creacion_id)
                VALUES (@s, @p, @f, cfg.fn_ahora()::date, 0, (SELECT usuario_id FROM seg.usuario WHERE nombre_usuario = 'admin'));
                """, ("s", d.S2), ("p", d.Proveedor), ("f", "F-77"));

            // A: la misma factura (en minúsculas) desde otra sucursal; espera el candado del par
            await using var txA = await cnA.BeginTransactionAsync();
            var compra = EscalarAsync<int>(cnA, txA, RegistrarCompra,
                ("s", d.S1), ("p", d.Proveedor), ("f", "f-77"), ("x", d.X), ("n", 1), ("t", 1m));
            await EsperarBloqueoAsync(cnA, compra);

            await txB.CommitAsync();
            Assert.Equal("51524", (await Assert.ThrowsAsync<PostgresException>(() => ConLimiteAsync(compra))).SqlState);
            await txA.RollbackAsync();
        });
}
