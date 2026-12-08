using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Fase 4C: cambio de estado de sucursales que toca el estado global (desactiva todas las demás dentro de su
/// transacción y toma el candado de cfg.fn_sucursal_cambiar_estado). Corre sin paralelismo
/// (<see cref="ColeccionSucursalesConcurrencia"/>): en paralelo, sus bloqueos sobre la Principal y las demás
/// sucursales chocaban con las pruebas que las tienen FOR SHARE (deadlocks y esperas de más de 30 s).
/// </summary>
[Collection(ColeccionSucursalesConcurrencia.Nombre)]
public sealed class SucursalesEstadoTests
{
    private static Task<PostgresException> FallaAsync(DbPrueba db, string sql, object? p = null) =>
        Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, p));

    [Fact]
    public async Task No_se_desactiva_la_ultima_sucursal_activa()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var principal = await db.SucursalPrincipalAsync();
        var otra = await db.CrearSucursalAsync();
        // Dentro de la transacción: solo quedan Principal y la de prueba activas
        await db.ExecuteAsync("UPDATE cfg.sucursal SET activo = false WHERE sucursal_id NOT IN (@principal, @otra)", new { principal, otra });
        const string estado = "SELECT cfg.fn_sucursal_cambiar_estado(@id, @activo, NULL, NULL)";

        await db.ExecuteAsync(estado, new { id = principal, activo = false });
        Assert.Equal("51138", (await FallaAsync(db, estado, new { id = otra, activo = false })).SqlState);

        await db.ExecuteAsync(estado, new { id = principal, activo = true });
        await db.ExecuteAsync(estado, new { id = otra, activo = false });
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE pantalla_codigo = 'CFG-06' AND accion = 'DESACTIVAR' AND entidad_id = @otra", new { otra }));
        Assert.Equal(1, await db.ScalarAsync<int>("SELECT cfg.fn_sucursales_activas()"));
    }
}
