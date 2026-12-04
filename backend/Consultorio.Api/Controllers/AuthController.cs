using Consultorio.Api.Dtos;
using Consultorio.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Consultorio.Api.Controllers;

/// <summary>SEG-01 (login).</summary>
[Route("api/auth")]
public sealed class AuthController(IAuthService auth) : ConsultorioControllerBase
{
    /// <summary>Inicia sesión y devuelve el JWT. Anónimo (es la pantalla SEG-01).</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<LoginResponse>>> Login([FromBody] LoginRequest? request)
    {
        var resultado = await auth.LoginAsync(request ?? new LoginRequest(), Ip);
        return Ok(ApiResponse.Ok(resultado, $"Bienvenido, {resultado.Usuario.NombreCompleto}."));
    }
}
