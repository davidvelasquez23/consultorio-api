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
        return Ok(ApiResponse.Ok(resultado, resultado.RequiereSucursal
            ? "Elija la sucursal en que va a trabajar."
            : $"Bienvenido, {resultado.Usuario!.NombreCompleto}."));
    }

    /// <summary>Usuario de la sesión actual, con su sucursal y las que tiene. Cualquier usuario autenticado.</summary>
    [HttpGet("yo")]
    [CualquierUsuario]
    public async Task<ActionResult<ApiResponse<UsuarioActualDto>>> Yo() =>
        Ok(ApiResponse.Ok(await auth.ObtenerActualAsync(UsuarioId, Sesion.SucursalId)));

    /// <summary>
    /// Cambia la sucursal de la sesión (Fase 4C): token nuevo, sin cerrar la sesión; queda en la bitácora.
    /// Solo a una sucursal asignada y activa.
    /// </summary>
    [HttpPost("sucursal")]
    [CualquierUsuario]
    public async Task<ActionResult<ApiResponse<LoginResponse>>> CambiarSucursal([FromBody] CambiarSucursalRequest request)
    {
        var version = int.Parse(User.FindFirst(ClaimsConsultorio.VersionSesion)!.Value);
        var resultado = await auth.CambiarSucursalAsync(UsuarioId, version, request, Ip);
        return Ok(ApiResponse.Ok(resultado, $"Trabajando en {resultado.Usuario!.Sucursal?.Nombre}."));
    }

    /// <summary>
    /// SEG-05: cambia la contraseña propia. Devuelve un token nuevo; las demás sesiones (y el
    /// token anterior) dejan de valer. Permitido aunque el usuario deba cambiar su contraseña.
    /// </summary>
    [HttpPost("cambiar-contrasena")]
    [CualquierUsuario]
    public async Task<ActionResult<ApiResponse<LoginResponse>>> CambiarContrasena([FromBody] CambiarContrasenaRequest request) =>
        Ok(ApiResponse.Ok(await auth.CambiarContrasenaAsync(UsuarioId, Sesion.SucursalId, request, Ip), "Contraseña cambiada."));
}
