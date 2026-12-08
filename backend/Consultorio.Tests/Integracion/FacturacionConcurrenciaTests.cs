using Consultorio.Tests.Infraestructura;
using Npgsql;
using static Consultorio.Tests.Infraestructura.Concurrencia;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Fase 6A: emisiones simultáneas. Dos conexiones reales; patrón de <see cref="Concurrencia"/> (CLAUDE.md).
///
/// Lo confirmado (una sucursal, un CAI, un servicio, un artículo con su categoría y su existencia) va con SQL
/// directo, sin bitácora, y toma los mismos bloqueos que las funciones reales. fac.fn_documento_emitir corre
/// siempre en transacciones que se revierten (escribe en la bitácora). Al final se borra todo lo de la marca.
/// La serie del recibo es una sola fila global: nunca se confirma un número de recibo; se prueba con dos
/// emisiones reales que se revierten.
///
/// Comparte la colección sin paralelismo de <see cref="InventarioConcurrenciaTests"/>.
/// </summary>
[Collection(ColeccionInventarioConcurrencia.Nombre)]
public sealed class FacturacionConcurrenciaTests
{
    private const string Usuario = "(SELECT usuario_id FROM seg.usuario WHERE nombre_usuario = 'admin')";

    private const string EmitirServicio =
        "SELECT fac.fn_documento_emitir(@s, @tipo, NULL, 'Consumidor final', NULL, NULL, NULL, "
        + "jsonb_build_array(jsonb_build_object('servicio_id', @x, 'cantidad', 1)), "
        + "jsonb_build_array(jsonb_build_object('forma_pago_id', (SELECT forma_pago_id FROM cat.forma_pago WHERE es_efectivo), 'monto', 100)), "
        + "false, " + Usuario + ", NULL)";

    private const string EmitirArticulo =
        "SELECT fac.fn_documento_emitir(@s, 'FACTURA', NULL, 'Consumidor final', NULL, NULL, NULL, "
        + "jsonb_build_array(jsonb_build_object('articulo_id', @a, 'cantidad', 1, 'no_cobrado', true), jsonb_build_object('servicio_id', @x, 'cantidad', 1)), "
        + "jsonb_build_array(jsonb_build_object('forma_pago_id', (SELECT forma_pago_id FROM cat.forma_pago WHERE es_efectivo), 'monto', 100)), "
        + "false, " + Usuario + ", NULL)";

    private sealed record Datos(int Sucursal, int Cai, int Servicio, int Articulo);

    /// <summary>Sucursal con un CAI activo (del 1 al 100), un servicio exento de L 100 y un artículo (costo 2, 5 unidades).</summary>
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
                    """, ("c", "F" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()), ("m", marca));
                var cai = await EscalarAsync<int>(cn, null,
                    $"""
                    INSERT INTO cfg.cai (sucursal_id, tipo_documento_id, cai, establecimiento, punto_emision, tipo, rango_inicial,
                                         rango_final, numero_siguiente, fecha_limite, usuario_creacion_id)
                    SELECT @s, t.tipo_documento_id, @cai, s.establecimiento, '001', '01', 1, 100, 1, cfg.fn_ahora()::date + 30, {Usuario}
                    FROM cfg.tipo_documento t, cfg.sucursal s WHERE t.codigo = 'FACTURA' AND s.sucursal_id = @s
                    RETURNING cai_id
                    """, ("s", s), ("cai", Fac.CaiAleatorio()));
                var servicio = await EscalarAsync<int>(cn, null,
                    "INSERT INTO cat.servicio (nombre, precio, impuesto_id) VALUES (@m, 100, (SELECT impuesto_id FROM cat.impuesto WHERE codigo = 'EXENTO')) RETURNING servicio_id",
                    ("m", marca));
                var categoria = await EscalarAsync<int>(cn, null,
                    "INSERT INTO cat.categoria_articulo (nombre) VALUES (@m) RETURNING categoria_articulo_id", ("m", marca));
                var articulo = await EscalarAsync<int>(cn, null,
                    """
                    INSERT INTO cat.articulo (nombre, categoria_articulo_id, impuesto_id, precio, costo_promedio)
                    VALUES (@m, @c, (SELECT impuesto_id FROM cat.impuesto WHERE codigo = 'EXENTO'), 10, 2) RETURNING articulo_id
                    """, ("m", marca), ("c", categoria));
                await EjecutarAsync(cn, null, "INSERT INTO inv.existencia (articulo_id, sucursal_id, cantidad) VALUES (@a, @s, 5)",
                    ("a", articulo), ("s", s));
                datos = new Datos(s, cai, servicio, articulo);
            }

            await prueba(datos);
        }
        finally
        {
            await using var cn = await AbrirAsync();
            await EjecutarAsync(cn, null,
                "DELETE FROM inv.existencia WHERE sucursal_id IN (SELECT sucursal_id FROM cfg.sucursal WHERE nombre = @m)", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cat.articulo WHERE nombre = @m", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cat.categoria_articulo WHERE nombre = @m", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cat.servicio WHERE nombre = @m", ("m", marca));
            await EjecutarAsync(cn, null,
                "DELETE FROM cfg.cai WHERE sucursal_id IN (SELECT sucursal_id FROM cfg.sucursal WHERE nombre = @m)", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cfg.sucursal WHERE nombre = @m", ("m", marca));
        }
    }

    private static async Task<T> ConLimiteAsync<T>(Task<T> tarea)
    {
        if (await Task.WhenAny(tarea, Task.Delay(TimeSpan.FromSeconds(20))) != tarea)
            Assert.Fail("La operación no terminó: posible espera circular.");
        return await tarea;
    }

    private static Task<string> NumeroAsync(NpgsqlConnection cn, NpgsqlTransaction tx, int documento) =>
        EscalarAsync<string>(cn, tx, "SELECT numero_documento FROM fac.documento WHERE documento_id = @d", ("d", documento));

    [Fact]
    public Task Una_factura_espera_a_la_emision_en_curso_con_el_mismo_CAI_y_toma_el_numero_siguiente() =>
        ConDatosAsync(async d =>
        {
            await using var cnA = await AbrirAsync();
            await using var cnB = await AbrirAsync();

            // A: una emisión confirmada (SQL directo con el mismo bloqueo del CAI): consume el número 1
            await using var txA = await cnA.BeginTransactionAsync();
            await EjecutarAsync(cnA, txA,
                """
                SELECT 1 FROM cfg.cai WHERE cai_id = @cai FOR UPDATE;
                UPDATE cfg.cai SET numero_siguiente = numero_siguiente + 1, facturas_emitidas = facturas_emitidas + 1 WHERE cai_id = @cai;
                """, ("cai", d.Cai));

            // B: la emisión real espera el CAI
            await using var txB = await cnB.BeginTransactionAsync();
            var emision = EscalarAsync<int>(cnB, txB, EmitirServicio, ("s", d.Sucursal), ("tipo", "FACTURA"), ("x", d.Servicio));
            await EsperarBloqueoAsync(cnB, emision);

            await txA.CommitAsync();
            var id = await ConLimiteAsync(emision);
            Assert.EndsWith("-00000002", await NumeroAsync(cnB, txB, id)); // sin duplicar el 1
            Assert.Equal((3, 2), (await EscalarAsync<int>(cnB, txB, "SELECT numero_siguiente FROM cfg.cai WHERE cai_id = @c", ("c", d.Cai)),
                await EscalarAsync<int>(cnB, txB, "SELECT facturas_emitidas FROM cfg.cai WHERE cai_id = @c", ("c", d.Cai))));
            await txB.RollbackAsync();
        });

    [Fact]
    public Task Si_la_emision_en_curso_se_revierte_la_siguiente_toma_su_numero_sin_dejar_hueco() =>
        ConDatosAsync(async d =>
        {
            foreach (var tipo in new[] { "FACTURA", "RECIBO" })
            {
                await using var cnA = await AbrirAsync();
                await using var cnB = await AbrirAsync();

                // A: emisión real que toma el número y luego se revierte
                await using var txA = await cnA.BeginTransactionAsync();
                var idA = await EscalarAsync<int>(cnA, txA, EmitirServicio, ("s", d.Sucursal), ("tipo", tipo), ("x", d.Servicio));
                var numeroA = await NumeroAsync(cnA, txA, idA);

                // B: espera a A (CAI o serie del recibo FOR UPDATE)
                await using var txB = await cnB.BeginTransactionAsync();
                var emision = EscalarAsync<int>(cnB, txB, EmitirServicio, ("s", d.Sucursal), ("tipo", tipo), ("x", d.Servicio));
                await EsperarBloqueoAsync(cnB, emision);

                await txA.RollbackAsync();
                var idB = await ConLimiteAsync(emision);
                Assert.Equal(numeroA, await NumeroAsync(cnB, txB, idB));
                await txB.RollbackAsync();
            }
        });

    [Fact]
    public Task La_emision_espera_a_la_compra_en_curso_del_articulo_y_usa_el_costo_nuevo() =>
        ConDatosAsync(async d =>
        {
            await using var cnA = await AbrirAsync();
            await using var cnB = await AbrirAsync();

            // A: una compra confirmada (mismos bloqueos que inv.fn_compra_registrar): artículo FOR NO KEY UPDATE, costo nuevo 3
            await using var txA = await cnA.BeginTransactionAsync();
            await EjecutarAsync(cnA, txA,
                """
                SELECT 1 FROM cat.articulo WHERE articulo_id = @a FOR NO KEY UPDATE;
                UPDATE cat.articulo SET costo_promedio = 3 WHERE articulo_id = @a;
                """, ("a", d.Articulo));

            // B: emisión con el artículo como no cobrado: toma el artículo FOR SHARE antes de las existencias y espera
            await using var txB = await cnB.BeginTransactionAsync();
            var emision = EscalarAsync<int>(cnB, txB, EmitirArticulo, ("s", d.Sucursal), ("a", d.Articulo), ("x", d.Servicio));
            await EsperarBloqueoAsync(cnB, emision);

            await txA.CommitAsync();
            var id = await ConLimiteAsync(emision);
            Assert.Equal(3m, await EscalarAsync<decimal>(cnB, txB,
                "SELECT costo_unitario FROM fac.documento_linea WHERE documento_id = @d AND articulo_id = @a", ("d", id), ("a", d.Articulo)));
            Assert.Equal(3m, await EscalarAsync<decimal>(cnB, txB,
                "SELECT monto FROM egr.egreso WHERE origen = 'DOCUMENTO' AND origen_id = @d", ("d", id)));
            Assert.Equal(4, await EscalarAsync<int>(cnB, txB,
                "SELECT cantidad FROM inv.existencia WHERE articulo_id = @a AND sucursal_id = @s", ("a", d.Articulo), ("s", d.Sucursal)));
            await txB.RollbackAsync();
        });
}
