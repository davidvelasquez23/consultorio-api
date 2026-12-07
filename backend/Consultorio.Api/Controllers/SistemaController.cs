using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Consultorio.Api.Controllers;

/// <summary>Datos del sistema que necesita el frontend: fecha de Honduras y datos públicos del consultorio.</summary>
[Route("api/sistema")]
public sealed class SistemaController(ISistemaService sistema) : ConsultorioControllerBase
{
    /// <summary>"Hoy" de Honduras y el último mes cerrado. Cualquier usuario autenticado.</summary>
    [HttpGet("fecha")]
    [CualquierUsuario]
    public async Task<ActionResult<ApiResponse<FechaSistemaDto>>> Fecha() =>
        Ok(ApiResponse.Ok(await sistema.ObtenerFechaAsync()));

    /// <summary>Nombre, logo y colores del consultorio para la pantalla de login. Sin token.</summary>
    [HttpGet("consultorio-publico")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<ConsultorioPublicoDto>>> ConsultorioPublico() =>
        Ok(ApiResponse.Ok(await sistema.ObtenerConsultorioPublicoAsync()));
}
