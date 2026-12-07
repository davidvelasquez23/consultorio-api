using Consultorio.Tests.Infraestructura;
using Npgsql;
using static Consultorio.Tests.Infraestructura.Concurrencia;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Desactivar una categoría mientras otra conexión activa un artículo de esa categoría
/// (orden de bloqueos categoría → artículo). Dos conexiones reales; ver <see cref="Concurrencia"/>.
///
/// La bitácora no se puede borrar, así que nada de lo que confirma la prueba pasa por funciones
/// que la escriben: las funciones reales corren en transacciones que se revierten, y el lado que
/// confirma lo hace con SQL directo que toma los mismos bloqueos (UPDATE de la categoría, o
/// FOR SHARE de la categoría + UPDATE del artículo). Al final se borran la categoría y el artículo.
/// </summary>
public sealed class CatalogosConcurrenciaTests
{
    private const string DesactivarCategoria = "SELECT cat.fn_categoria_articulo_cambiar_estado(@c, false, NULL, NULL)";
    private const string ActivarArticulo = "SELECT cat.fn_articulo_cambiar_estado(@a, true, NULL, NULL)";

    /// <summary>Crea y confirma una categoría activa con un artículo inactivo; los borra al final.</summary>
    private static async Task ConDatosAsync(Func<int, int, Task> prueba)
    {
        Requerir();
        var marca = Marca();
        int? categoriaId = null, articuloId = null;
        try
        {
            await using (var cn = await AbrirAsync())
            {
                categoriaId = await EscalarAsync<int>(cn, null,
                    "INSERT INTO cat.categoria_articulo (nombre) VALUES (@m) RETURNING categoria_articulo_id", ("m", marca));
                articuloId = await EscalarAsync<int>(cn, null,
                    """
                    INSERT INTO cat.articulo (nombre, categoria_articulo_id, impuesto_id, precio, activo)
                    VALUES (@m, @c, (SELECT impuesto_id FROM cat.impuesto WHERE codigo = 'ISV15'), 10, false)
                    RETURNING articulo_id
                    """, ("m", marca), ("c", categoriaId.Value));
            }

            await prueba(categoriaId.Value, articuloId.Value);
        }
        finally
        {
            await using var cn = await AbrirAsync();
            await EjecutarAsync(cn, null, "DELETE FROM cat.articulo WHERE nombre = @m", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cat.categoria_articulo WHERE nombre = @m", ("m", marca));
        }
    }

    private static async Task<string> SqlStateAsync(Task operacion) =>
        (await Assert.ThrowsAsync<PostgresException>(() => operacion)).SqlState;

    [Fact]
    public Task Activar_un_articulo_espera_a_quien_desactiva_su_categoria_y_luego_la_ve_inactiva() =>
        ConDatosAsync(async (c, a) =>
        {
            // 1. Funciones reales: la desactivación (FOR UPDATE) detiene la activación (FOR SHARE).
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txA = await cnA.BeginTransactionAsync();
                await EjecutarAsync(cnA, txA, DesactivarCategoria, ("c", c));

                await using var txB = await cnB.BeginTransactionAsync();
                var activar = EjecutarAsync(cnB, txB, ActivarArticulo, ("a", a));
                await EsperarBloqueoAsync(cnB, activar);

                await txA.RollbackAsync();
                await activar; // la categoría sigue activa: activa el artículo
                await txB.RollbackAsync();
            }

            // 2. La desactivación se confirma mientras la activación espera: esta ve la categoría inactiva.
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txA = await cnA.BeginTransactionAsync();
                await EjecutarAsync(cnA, txA,
                    "UPDATE cat.categoria_articulo SET activo = false WHERE categoria_articulo_id = @c", ("c", c));

                await using var txB = await cnB.BeginTransactionAsync();
                var activar = EjecutarAsync(cnB, txB, ActivarArticulo, ("a", a));
                await EsperarBloqueoAsync(cnB, activar);

                await txA.CommitAsync();
                Assert.Equal("51210", await SqlStateAsync(activar));
            }

            await using var cn = await AbrirAsync();
            Assert.False(await EscalarAsync<bool>(cn, null, "SELECT activo FROM cat.articulo WHERE articulo_id = @a", ("a", a)));
        });

    [Fact]
    public Task Desactivar_una_categoria_espera_a_quien_activa_un_articulo_y_luego_lo_ve_activo() =>
        ConDatosAsync(async (c, a) =>
        {
            // 1. Funciones reales: la activación (FOR SHARE de la categoría) detiene la desactivación (FOR UPDATE).
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txB = await cnB.BeginTransactionAsync();
                await EjecutarAsync(cnB, txB, ActivarArticulo, ("a", a));

                await using var txA = await cnA.BeginTransactionAsync();
                var desactivar = EjecutarAsync(cnA, txA, DesactivarCategoria, ("c", c));
                await EsperarBloqueoAsync(cnA, desactivar);

                await txB.RollbackAsync();
                await desactivar; // el artículo sigue inactivo: desactiva la categoría
                await txA.RollbackAsync();
            }

            // 2. La activación se confirma mientras la desactivación espera: esta ve el artículo activo.
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txB = await cnB.BeginTransactionAsync();
                await EjecutarAsync(cnB, txB,
                    "SELECT 1 FROM cat.categoria_articulo WHERE categoria_articulo_id = @c FOR SHARE", ("c", c));
                await EjecutarAsync(cnB, txB, "UPDATE cat.articulo SET activo = true WHERE articulo_id = @a", ("a", a));

                await using var txA = await cnA.BeginTransactionAsync();
                var desactivar = EjecutarAsync(cnA, txA, DesactivarCategoria, ("c", c));
                await EsperarBloqueoAsync(cnA, desactivar);

                await txB.CommitAsync();
                Assert.Equal("51207", await SqlStateAsync(desactivar));
            }

            await using var cn = await AbrirAsync();
            Assert.True(await EscalarAsync<bool>(cn, null,
                "SELECT activo FROM cat.categoria_articulo WHERE categoria_articulo_id = @c", ("c", c)));
        });
}
