using Microsoft.AspNetCore.Mvc;

namespace Consultorio.Api.Controllers;

/// <summary>Base de los controladores: IP de la petición para la bitácora.</summary>
[ApiController]
public abstract class ConsultorioControllerBase : ControllerBase
{
    protected string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();
}
