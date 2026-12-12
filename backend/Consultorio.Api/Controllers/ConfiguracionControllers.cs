using System.Text.Json;
using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Consultorio.Api.Controllers;

/// <summary>CFG-01 Datos del consultorio, logos y colores empresariales.</summary>
[Route("api/cfg/consultorio")]
public sealed class ConsultorioController(IConsultorioService servicio) : ConsultorioControllerBase
{
    private const string P = "CFG-01";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ConsultorioDto>>> Obtener() =>
        Ok(ApiResponse.Ok(await servicio.ObtenerAsync()));

    [HttpPut]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<ConsultorioDto>>> Editar([FromBody] ConsultorioEditarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(request, UsuarioId, Ip), "Datos del consultorio guardados."));

    /// <summary>tipo: login | factura. Archivo en el campo "archivo" (multipart). PNG o JPEG, máximo 512 KB.</summary>
    [HttpPut("logos/{tipo}")]
    [Permiso(P, Acciones.Editar)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<ConsultorioDto>>> GuardarLogo(string tipo, IFormFile? archivo)
    {
        byte[] bytes = [];
        if (archivo is not null)
        {
            using var ms = new MemoryStream();
            await archivo.CopyToAsync(ms);
            bytes = ms.ToArray();
        }
        return Ok(ApiResponse.Ok(await servicio.GuardarLogoAsync(tipo, bytes, UsuarioId, Ip), "Logo guardado."));
    }

    [HttpDelete("logos/{tipo}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<ConsultorioDto>>> QuitarLogo(string tipo) =>
        Ok(ApiResponse.Ok(await servicio.QuitarLogoAsync(tipo, UsuarioId, Ip), "Logo quitado."));

    [HttpPut("colores")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<ConsultorioDto>>> GuardarColores([FromBody] ColoresRequest request) =>
        Ok(ApiResponse.Ok(await servicio.GuardarColoresAsync(request, UsuarioId, Ip),
            "Colores guardados. Se aplican al recargar la página."));

    [HttpPost("colores/restaurar")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<ConsultorioDto>>> RestaurarColores() =>
        Ok(ApiResponse.Ok(await servicio.RestaurarColoresAsync(UsuarioId, Ip),
            "Colores predeterminados restaurados. Se aplican al recargar la página."));
}

/// <summary>CFG-02 Parámetros SAR (CAI).</summary>
[Route("api/cfg/cai")]
public sealed class CaiController(ICaiService servicio, ISucursalesService sucursales) : ConsultorioControllerBase
{
    private const string P = "CFG-02";

    /// <summary>Los CAI de la sucursal de la sesión.</summary>
    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<CaiDto>>>> Listar() =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync()));

    /// <summary>La sucursal de la sesión: el CAI se registra en ella y lleva su establecimiento.</summary>
    [HttpGet("sucursal")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<SucursalSesionDto>>> Sucursal() =>
        Ok(ApiResponse.Ok(await sucursales.DeLaSesionAsync()));

    /// <summary>Registra un CAI nuevo: queda activo y el anterior inactivo.</summary>
    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<CaiDto>>> Crear([FromBody] CaiGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearAsync(request, UsuarioId, Ip), "CAI registrado."));

    /// <summary>Corrige el CAI activo mientras no tenga facturas.</summary>
    [HttpPut("{caiId:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<CaiDto>>> Corregir(int caiId, [FromBody] CaiGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CorregirAsync(caiId, request, UsuarioId, Ip), "CAI corregido."));
}

/// <summary>CFG-03 Tipos de documento.</summary>
[Route("api/cfg/tipos-documento")]
public sealed class TiposDocumentoController(ITiposDocumentoService servicio) : ConsultorioControllerBase
{
    private const string P = "CFG-03";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<TipoDocumentoDto>>>> Listar() =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync()));

    [HttpPut("{tipoDocumentoId:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<TipoDocumentoDto>>> Editar(int tipoDocumentoId,
        [FromBody] TipoDocumentoEditarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(tipoDocumentoId, request, UsuarioId, Ip), "Tipo de documento guardado."));
}

/// <summary>CFG-04 Parámetros generales.</summary>
[Route("api/cfg/parametros")]
public sealed class ParametrosController(IParametrosService servicio) : ConsultorioControllerBase
{
    private const string P = "CFG-04";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ParametroDto>>>> Listar() =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync()));

    [HttpPut]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ParametroDto>>>> Guardar([FromBody] ParametrosGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.GuardarAsync(request, UsuarioId, Ip), "Parámetros guardados."));
}

/// <summary>CFG-06 Sucursales.</summary>
[Route("api/cfg/sucursales")]
public sealed class SucursalesController(ISucursalesService servicio) : ConsultorioControllerBase
{
    private const string P = "CFG-06";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<SucursalDto>>>> Listar([FromQuery] string? texto, [FromQuery] bool? activo) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(texto, activo)));

    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<SucursalDto>>> Crear([FromBody] SucursalGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearAsync(request, UsuarioId, Ip), "Sucursal creada."));

    [HttpPut("{id:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<SucursalDto>>> Editar(int id, [FromBody] SucursalGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(id, request, UsuarioId, Ip), "Sucursal actualizada."));

    /// <summary>Activar o desactivar usa EDITAR. No se desactiva la última activa.</summary>
    [HttpPut("{id:int}/estado")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<SucursalDto>>> CambiarEstado(int id, [FromBody] EstadoRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CambiarEstadoAsync(id, request.Activo, UsuarioId, Ip),
            request.Activo ? "Sucursal activada." : "Sucursal desactivada."));
}

/// <summary>CFG-05 Cierre de mes (Fase 9C): general para toda la empresa. Cerrar en orden (EDITAR), reabrir solo el
/// último con motivo (ANULAR), historial con la foto de REP-03 de cada cierre (VER).</summary>
[Route("api/cfg/cierre-mes")]
public sealed class CierreMesController(ICierreMesService servicio) : ConsultorioControllerBase
{
    private const string P = "CFG-05";

    /// <summary>Último cerrado, siguiente por cerrar, si se puede cerrar, vista previa y avisos.</summary>
    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Estado() =>
        Ok(ApiResponse.Ok(await servicio.EstadoAsync()));

    [HttpGet("historial")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<CierreMesHistorialDto>>>> Historial() =>
        Ok(ApiResponse.Ok(await servicio.HistorialAsync()));

    /// <summary>La foto de REP-03 guardada en un cierre del historial.</summary>
    [HttpGet("historial/{id:int}")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Foto(int id) =>
        Ok(ApiResponse.Ok(await servicio.FotoAsync(id)));

    [HttpPost("cerrar")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Cerrar([FromBody] CierreMesRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CerrarAsync(request, UsuarioId, Ip), $"Mes {request.Mes:00}/{request.Anio} cerrado."));

    [HttpPost("reabrir")]
    [Permiso(P, Acciones.Anular)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Reabrir([FromBody] ReaperturaMesRequest request) =>
        Ok(ApiResponse.Ok(await servicio.ReabrirAsync(request, UsuarioId, Ip), $"Mes {request.Mes:00}/{request.Anio} reabierto."));
}
