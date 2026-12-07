using Consultorio.Api.Auth;
using Consultorio.Api.Models;
using Consultorio.Api.Repositories;

namespace Consultorio.Tests.Unitarias;

/// <summary>Regla: los permisos se cachean 5 minutos; ANULAR siempre se valida sin caché.</summary>
public sealed class CachePermisosTests
{
    private sealed class RelojManual : TimeProvider
    {
        public DateTimeOffset Ahora { get; set; } = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Ahora;
    }

    /// <summary>Repositorio falso: cuenta las consultas y permite cambiar los permisos "en la base".</summary>
    private sealed class RepositorioFalso : IPermisoRepository
    {
        public HashSet<(string, string)> EnBase { get; } = [("SEG-02", "VER"), ("FAC-04", "ANULAR")];
        public int CargasDelRol { get; private set; }
        public int ConsultasDirectas { get; private set; }

        public Task<bool> TieneAsync(int rolId, string pantalla, string accion)
        {
            ConsultasDirectas++;
            return Task.FromResult(EnBase.Contains((pantalla, accion)));
        }

        public Task<IReadOnlyList<(string Pantalla, string Accion)>> ObtenerDelRolAsync(int rolId)
        {
            CargasDelRol++;
            return Task.FromResult<IReadOnlyList<(string, string)>>(EnBase.ToList());
        }

        public Task<IReadOnlyList<(string Pantalla, string Accion)>> ObtenerAsignadosAsync(int rolId) => throw new NotSupportedException();
        public Task<IReadOnlyList<PantallaFila>> ListarPantallasAsync() => throw new NotSupportedException();
        public Task<IReadOnlyList<PantallaFila>> MenuAsync(int rolId) => throw new NotSupportedException();
        public Task GuardarAsync(int rolId, string permisosJson, int usuarioAccionId, string? direccionIp) => throw new NotSupportedException();
    }

    private static (PermisoService Servicio, RepositorioFalso Repo, RelojManual Reloj) Crear()
    {
        var reloj = new RelojManual();
        var repo = new RepositorioFalso();
        return (new PermisoService(new CachePermisos(reloj), repo), repo, reloj);
    }

    [Fact]
    public async Task Dentro_de_5_minutos_usa_la_cache_aunque_la_base_cambie()
    {
        var (servicio, repo, reloj) = Crear();

        Assert.True(await servicio.TieneAsync(1, "SEG-02", "VER"));
        repo.EnBase.Remove(("SEG-02", "VER"));
        reloj.Ahora += TimeSpan.FromMinutes(4) + TimeSpan.FromSeconds(59);

        Assert.True(await servicio.TieneAsync(1, "SEG-02", "VER"));
        Assert.Equal(1, repo.CargasDelRol);
    }

    [Fact]
    public async Task A_los_5_minutos_se_vence_y_recarga()
    {
        var (servicio, repo, reloj) = Crear();
        await servicio.TieneAsync(1, "SEG-02", "VER");
        repo.EnBase.Remove(("SEG-02", "VER"));

        reloj.Ahora += TimeSpan.FromMinutes(5);

        Assert.False(await servicio.TieneAsync(1, "SEG-02", "VER"));
        Assert.Equal(2, repo.CargasDelRol);
    }

    [Fact]
    public async Task ANULAR_siempre_consulta_la_base_sin_cache()
    {
        var (servicio, repo, _) = Crear();

        Assert.True(await servicio.TieneAsync(1, "FAC-04", "ANULAR"));
        repo.EnBase.Remove(("FAC-04", "ANULAR"));
        Assert.False(await servicio.TieneAsync(1, "FAC-04", "ANULAR"));

        Assert.Equal(2, repo.ConsultasDirectas);
        Assert.Equal(0, repo.CargasDelRol);
    }

    [Fact]
    public async Task ELIMINAR_siempre_consulta_la_base_sin_cache()
    {
        var (servicio, repo, _) = Crear();
        repo.EnBase.Add(("CLI-05", "ELIMINAR"));

        Assert.True(await servicio.TieneAsync(1, "CLI-05", "ELIMINAR"));
        repo.EnBase.Remove(("CLI-05", "ELIMINAR"));
        Assert.False(await servicio.TieneAsync(1, "CLI-05", "ELIMINAR"));

        Assert.Equal(2, repo.ConsultasDirectas);
        Assert.Equal(0, repo.CargasDelRol);
    }

    [Fact]
    public async Task Invalidar_el_rol_recarga_de_inmediato_y_no_toca_otros_roles()
    {
        var (servicio, repo, _) = Crear();
        await servicio.TieneAsync(1, "SEG-02", "VER");
        await servicio.TieneAsync(2, "SEG-02", "VER");
        repo.EnBase.Remove(("SEG-02", "VER"));

        servicio.Invalidar(1);

        Assert.False(await servicio.TieneAsync(1, "SEG-02", "VER"));
        Assert.True(await servicio.TieneAsync(2, "SEG-02", "VER"));
        Assert.Equal(3, repo.CargasDelRol);
    }
}
