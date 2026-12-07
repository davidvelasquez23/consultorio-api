using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Consultorio.Api.Controllers;

/// <summary>SEG-01 (login) y datos de la sesión.</summary>
[Route("api/auth")]
public sealed class AuthController(IAuthService auth) : ConsultorioControllerBase
{
    /// <summary>Inicia sesión y devuelve el JWT. Anónimo y con límite de peticiones por IP.</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(Seguridad.PoliticaLimiteLogin)]
    public async Task<ActionResult<ApiResponse<LoginResponse>>> Login([FromBody] LoginRequest? request)
    {
        var resultado = await auth.LoginAsync(request ?? new LoginRequest(), Ip);
        return Ok(ApiResponse.Ok(resultado, $"Bienvenido, {resultado.Usuario.NombreCompleto}."));
    }

    /// <summary>Usuario de la sesión actual. Cualquier usuario autenticado.</summary>
    [HttpGet("yo")]
    public async Task<ActionResult<ApiResponse<UsuarioActualDto>>> Yo() =>
        Ok(ApiResponse.Ok(await auth.ObtenerActualAsync(UsuarioId)));
}
