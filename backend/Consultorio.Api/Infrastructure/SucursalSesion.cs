using Consultorio.Api.Auth;

namespace Consultorio.Api.Infrastructure;

/// <summary>
/// Sucursal de la sesión de la petición en curso (Fase 4C): sale del token, verificada en la base
/// (seg.fn_sesion_obtener). Las operaciones por sucursal la toman de aquí, nunca de los datos enviados.
/// </summary>
public interface ISucursalSesion
{
    /// <summary>La sucursal de la sesión, o null si la petición no tiene sesión (login, anónimas).</summary>
    int? SucursalId { get; }
}

public static class SucursalSesionExtensiones
{
    /// <summary>La sucursal de la sesión; sin sesión es un error de programación (endpoint sin token).</summary>
    public static int Requerida(this ISucursalSesion sesion) =>
        sesion.SucursalId ?? throw new InvalidOperationException("La petición no tiene una sucursal de sesión.");
}

public sealed class SucursalSesionHttp(IHttpContextAccessor http) : ISucursalSesion
{
    public int? SucursalId => http.HttpContext is { } contexto ? SesionActual.De(contexto)?.SucursalId : null;
}

/// <summary>
/// Cómo se le pasa la sucursal a la base: un GUC local a la transacción, que leen
/// <c>cfg.fn_sucursal_sesion()</c>, la bitácora y el encabezado de las impresiones.
/// </summary>
public static class GucSucursal
{
    public const string Parametro = "__sucursal_sesion";

    /// <summary>Con <c>true</c> (local), el valor muere con la transacción: no pasa a otra petición por el pool.</summary>
    public const string Fijar = "SELECT set_config('consultorio.sucursal_id', @" + Parametro + ", true)";
}
