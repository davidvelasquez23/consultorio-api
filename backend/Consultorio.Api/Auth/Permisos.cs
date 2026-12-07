using System.Collections.Concurrent;
using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Repositories;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Consultorio.Api.Auth;

/// <summary>Acciones de la matriz de permisos (especificación §4.1).</summary>
public static class Acciones
{
    public const string Ver = "VER";
    public const string Crear = "CREAR";
    public const string Editar = "EDITAR";
    public const string Anular = "ANULAR";
    public const string Imprimir = "IMPRIMIR";
    public const string Recibo = "RECIBO";
    public const string SinStock = "SIN_STOCK";
    /// <summary>Borrado real (CLI-05: eliminar el historial clínico). Como ANULAR, sin caché.</summary>
    public const string Eliminar = "ELIMINAR";
}

/// <summary>
/// Datos de la sesión verificados en la base en cada petición (seg.fn_sesion_obtener).
/// El rol sale de la base, no del token. La sucursal sale del token y la base verifica que siga
/// asignada al usuario y activa (Fase 4C).
/// </summary>
public sealed record SesionActual(int UsuarioId, int RolId, bool DebeCambiarContrasena, bool EsAdministrador, int SucursalId)
{
    private const string Clave = "consultorio.sesion";

    public static SesionActual? De(HttpContext http) => http.Items[Clave] as SesionActual;

    public void Guardar(HttpContext http) => http.Items[Clave] = this;
}

/// <summary>
/// Exige el permiso pantalla × acción del rol del usuario. Va en cada endpoint
/// (o <see cref="CualquierUsuarioAttribute"/>, o [AllowAnonymous]). Si el usuario debe
/// cambiar su contraseña, no pasa hasta cambiarla.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class PermisoAttribute(string pantalla, string accion) : Attribute, IAsyncAuthorizationFilter
{
    public string Pantalla { get; } = pantalla;
    public string Accion { get; } = accion;

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var sesion = SesionActual.De(context.HttpContext);
        if (sesion is null) return; // sin token: lo rechaza la autenticación (401)

        if (sesion.DebeCambiarContrasena)
        {
            context.Result = Prohibido(Seguridad.MsgDebeCambiarContrasena);
            return;
        }

        var permisos = context.HttpContext.RequestServices.GetRequiredService<IPermisoService>();
        if (!await permisos.TieneAsync(sesion.RolId, Pantalla, Accion))
            context.Result = Prohibido(Seguridad.MsgSinPermiso);
    }

    private static ObjectResult Prohibido(string mensaje) =>
        new(ApiResponse.Fail(mensaje)) { StatusCode = StatusCodes.Status403Forbidden };
}

/// <summary>
/// Exige la acción en <b>al menos una</b> de las pantallas. Por ejemplo, buscar pacientes desde el
/// expediente: VER en PAC-01 o en cualquier pantalla CLI. Igual que <see cref="PermisoAttribute"/>
/// en lo demás (contraseña pendiente, 403).
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class PermisoEnAlgunaAttribute(string accion, params string[] pantallas) : Attribute, IAsyncAuthorizationFilter
{
    public string Accion { get; } = accion;
    public IReadOnlyList<string> Pantallas { get; } = pantallas;

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var sesion = SesionActual.De(context.HttpContext);
        if (sesion is null) return;

        if (sesion.DebeCambiarContrasena)
        {
            context.Result = Prohibido(Seguridad.MsgDebeCambiarContrasena);
            return;
        }

        var permisos = context.HttpContext.RequestServices.GetRequiredService<IPermisoService>();
        foreach (var pantalla in Pantallas)
            if (await permisos.TieneAsync(sesion.RolId, pantalla, Accion))
                return;
        context.Result = Prohibido(Seguridad.MsgSinPermiso);
    }

    private static ObjectResult Prohibido(string mensaje) =>
        new(ApiResponse.Fail(mensaje)) { StatusCode = StatusCodes.Status403Forbidden };
}

/// <summary>
/// Endpoint para cualquier usuario autenticado, sin permiso de pantalla (su sesión, su menú,
/// la fecha, el cambio de su contraseña). Lo exige la prueba que recorre los endpoints.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public sealed class CualquierUsuarioAttribute : Attribute;

public interface IPermisoService
{
    Task<bool> TieneAsync(int rolId, string pantalla, string accion);
    void Invalidar(int rolId);
}

/// <summary>
/// Permisos del rol con caché de 5 minutos (especificación §4.1). ANULAR se valida siempre
/// en la base, sin caché. Guardar la matriz de un rol invalida su caché.
/// </summary>
public sealed class PermisoService(CachePermisos cache, IPermisoRepository repositorio) : IPermisoService
{
    public async Task<bool> TieneAsync(int rolId, string pantalla, string accion)
    {
        if (accion is Acciones.Anular or Acciones.Eliminar)
            return await repositorio.TieneAsync(rolId, pantalla, accion);

        var permisos = await cache.ObtenerAsync(rolId, () => repositorio.ObtenerDelRolAsync(rolId));
        return permisos.Contains(CachePermisos.Clave(pantalla, accion));
    }

    public void Invalidar(int rolId) => cache.Invalidar(rolId);
}

/// <summary>Caché en memoria por rol, con vencimiento medido con <see cref="TimeProvider"/>.</summary>
public sealed class CachePermisos(TimeProvider reloj)
{
    public static readonly TimeSpan Duracion = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<int, (DateTimeOffset Vence, IReadOnlySet<string> Permisos)> _porRol = new();

    public static string Clave(string pantalla, string accion) => $"{pantalla}|{accion}";

    public async Task<IReadOnlySet<string>> ObtenerAsync(int rolId, Func<Task<IReadOnlyList<(string Pantalla, string Accion)>>> cargar)
    {
        var ahora = reloj.GetUtcNow();
        if (_porRol.TryGetValue(rolId, out var e) && ahora < e.Vence) return e.Permisos;

        var permisos = (await cargar()).Select(p => Clave(p.Pantalla, p.Accion)).ToHashSet();
        _porRol[rolId] = (ahora + Duracion, permisos);
        return permisos;
    }

    public void Invalidar(int rolId) => _porRol.TryRemove(rolId, out _);
}
