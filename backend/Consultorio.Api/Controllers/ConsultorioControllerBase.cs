using Consultorio.Api.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Consultorio.Api.Controllers;

/// <summary>Base de los controladores: IP de la petición (bitácora) y usuario del token.</summary>
[ApiController]
public abstract class ConsultorioControllerBase : ControllerBase
{
    protected string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();

    protected int UsuarioId => int.Parse(User.FindFirst(ClaimsConsultorio.UsuarioId)!.Value);

    /// <summary>Sesión verificada en la base en esta petición (rol actual, no el del token).</summary>
    protected SesionActual Sesion => SesionActual.De(HttpContext)
        ?? throw new InvalidOperationException("No hay sesión verificada en esta petición.");
}
