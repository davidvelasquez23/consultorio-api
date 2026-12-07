using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Consultorio.Api.Controllers;

// MNT-01 a MNT-08. Activar o desactivar usa EDITAR (especificación §4.3).

/// <summary>MNT-01 Médicos, con firma y sello.</summary>
[Route("api/cat/medicos")]
public sealed class MedicosController(IMedicosService servicio) : ConsultorioControllerBase
{
    private const string P = "MNT-01";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<MedicoDto>>>> Listar([FromQuery] string? texto, [FromQuery] bool? activo) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(texto, activo)));

    [HttpGet("{id:int}")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<MedicoDto>>> Obtener(int id) =>
        Ok(ApiResponse.Ok(await servicio.ObtenerAsync(id)));

    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<MedicoDto>>> Crear([FromBody] MedicoGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearAsync(request, UsuarioId, Ip), "Médico creado."));

    [HttpPut("{id:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<MedicoDto>>> Editar(int id, [FromBody] MedicoGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(id, request, UsuarioId, Ip), "Médico actualizado."));

    [HttpPut("{id:int}/estado")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<MedicoDto>>> CambiarEstado(int id, [FromBody] EstadoRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CambiarEstadoAsync(id, request.Activo, UsuarioId, Ip),
            request.Activo ? "Médico activado." : "Médico desactivado."));

    /// <summary>tipo: firma | sello. Archivo en el campo "archivo" (multipart). PNG o JPEG, máximo 512 KB.</summary>
    [HttpPut("{id:int}/imagenes/{tipo}")]
    [Permiso(P, Acciones.Editar)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<MedicoDto>>> GuardarImagen(int id, string tipo, IFormFile? archivo)
    {
        byte[] bytes = [];
        if (archivo is not null)
        {
            using var ms = new MemoryStream();
            await archivo.CopyToAsync(ms);
            bytes = ms.ToArray();
        }
        return Ok(ApiResponse.Ok(await servicio.GuardarImagenAsync(id, tipo, bytes, UsuarioId, Ip), "Imagen guardada."));
    }

    [HttpDelete("{id:int}/imagenes/{tipo}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<MedicoDto>>> QuitarImagen(int id, string tipo) =>
        Ok(ApiResponse.Ok(await servicio.QuitarImagenAsync(id, tipo, UsuarioId, Ip), "Imagen quitada."));
}

/// <summary>MNT-02 Servicios.</summary>
[Route("api/cat/servicios")]
public sealed class ServiciosController(IServiciosService servicio) : ConsultorioControllerBase
{
    private const string P = "MNT-02";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<ServicioDto>>>> Listar([FromQuery] string? texto, [FromQuery] bool? activo) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(texto, activo)));

    /// <summary>Impuestos para el formulario (sin exigir MNT-05).</summary>
    [HttpGet("opciones")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<OpcionesServicioDto>>> Opciones() =>
        Ok(ApiResponse.Ok(await servicio.OpcionesAsync()));

    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<ServicioDto>>> Crear([FromBody] ServicioGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearAsync(request, UsuarioId, Ip), "Servicio creado."));

    [HttpPut("{id:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<ServicioDto>>> Editar(int id, [FromBody] ServicioGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(id, request, UsuarioId, Ip), "Servicio actualizado."));

    [HttpPut("{id:int}/estado")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<ServicioDto>>> CambiarEstado(int id, [FromBody] EstadoRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CambiarEstadoAsync(id, request.Activo, UsuarioId, Ip),
            request.Activo ? "Servicio activado." : "Servicio desactivado."));
}

/// <summary>MNT-03 Artículos.</summary>
[Route("api/cat/articulos")]
public sealed class ArticulosController(IArticulosService servicio) : ConsultorioControllerBase
{
    private const string P = "MNT-03";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<ArticuloDto>>>> Listar([FromQuery] string? texto,
        [FromQuery] int? categoriaArticuloId, [FromQuery] bool? activo) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(texto, categoriaArticuloId, activo)));

    /// <summary>Categorías e impuestos para el filtro y el formulario (sin exigir MNT-04 ni MNT-05).</summary>
    [HttpGet("opciones")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<OpcionesArticuloDto>>> Opciones() =>
        Ok(ApiResponse.Ok(await servicio.OpcionesAsync()));

    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<ArticuloDto>>> Crear([FromBody] ArticuloGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearAsync(request, UsuarioId, Ip), "Artículo creado."));

    [HttpPut("{id:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<ArticuloDto>>> Editar(int id, [FromBody] ArticuloGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(id, request, UsuarioId, Ip), "Artículo actualizado."));

    [HttpPut("{id:int}/estado")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<ArticuloDto>>> CambiarEstado(int id, [FromBody] EstadoRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CambiarEstadoAsync(id, request.Activo, UsuarioId, Ip),
            request.Activo ? "Artículo activado." : "Artículo desactivado."));
}

/// <summary>MNT-04 Categorías de artículos.</summary>
[Route("api/cat/categorias-articulo")]
public sealed class CategoriasArticuloController(ICategoriasArticuloService servicio) : ConsultorioControllerBase
{
    private const string P = "MNT-04";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<CategoriaArticuloDto>>>> Listar([FromQuery] string? texto,
        [FromQuery] bool? activo) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(texto, activo)));

    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<CategoriaArticuloDto>>> Crear([FromBody] NombreRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearAsync(request, UsuarioId, Ip), "Categoría creada."));

    [HttpPut("{id:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<CategoriaArticuloDto>>> Editar(int id, [FromBody] NombreRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(id, request, UsuarioId, Ip), "Categoría actualizada."));

    [HttpPut("{id:int}/estado")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<CategoriaArticuloDto>>> CambiarEstado(int id, [FromBody] EstadoRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CambiarEstadoAsync(id, request.Activo, UsuarioId, Ip),
            request.Activo ? "Categoría activada." : "Categoría desactivada."));
}

/// <summary>MNT-05 Impuestos: no se crean ni se desactivan (F3B-4).</summary>
[Route("api/cat/impuestos")]
public sealed class ImpuestosController(IImpuestosService servicio) : ConsultorioControllerBase
{
    private const string P = "MNT-05";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ImpuestoDto>>>> Listar() =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync()));

    [HttpPut("{id:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<ImpuestoDto>>> Editar(int id, [FromBody] ImpuestoEditarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(id, request, UsuarioId, Ip),
            "Impuesto actualizado. El cambio aplica solo a los documentos nuevos."));
}

/// <summary>MNT-06 Formas de pago.</summary>
[Route("api/cat/formas-pago")]
public sealed class FormasPagoController(IFormasPagoService servicio) : ConsultorioControllerBase
{
    private const string P = "MNT-06";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<FormaPagoDto>>>> Listar([FromQuery] string? texto, [FromQuery] bool? activo) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(texto, activo)));

    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<FormaPagoDto>>> Crear([FromBody] NombreRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearAsync(request, UsuarioId, Ip), "Forma de pago creada."));

    [HttpPut("{id:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<FormaPagoDto>>> Editar(int id, [FromBody] NombreRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(id, request, UsuarioId, Ip), "Forma de pago actualizada."));

    [HttpPut("{id:int}/estado")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<FormaPagoDto>>> CambiarEstado(int id, [FromBody] EstadoRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CambiarEstadoAsync(id, request.Activo, UsuarioId, Ip),
            request.Activo ? "Forma de pago activada." : "Forma de pago desactivada."));
}

/// <summary>MNT-07 Categorías de gasto.</summary>
[Route("api/cat/categorias-gasto")]
public sealed class CategoriasGastoController(ICategoriasGastoService servicio) : ConsultorioControllerBase
{
    private const string P = "MNT-07";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<CategoriaGastoDto>>>> Listar([FromQuery] string? texto,
        [FromQuery] bool? activo) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(texto, activo)));

    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<CategoriaGastoDto>>> Crear([FromBody] NombreRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearAsync(request, UsuarioId, Ip), "Categoría creada."));

    [HttpPut("{id:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<CategoriaGastoDto>>> Editar(int id, [FromBody] NombreRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(id, request, UsuarioId, Ip), "Categoría actualizada."));

    [HttpPut("{id:int}/estado")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<CategoriaGastoDto>>> CambiarEstado(int id, [FromBody] EstadoRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CambiarEstadoAsync(id, request.Activo, UsuarioId, Ip),
            request.Activo ? "Categoría activada." : "Categoría desactivada."));
}

/// <summary>MNT-08 Proveedores.</summary>
[Route("api/cat/proveedores")]
public sealed class ProveedoresController(IProveedoresService servicio) : ConsultorioControllerBase
{
    private const string P = "MNT-08";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<ProveedorDto>>>> Listar([FromQuery] string? texto, [FromQuery] bool? activo) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(texto, activo)));

    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<ProveedorDto>>> Crear([FromBody] ProveedorGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearAsync(request, UsuarioId, Ip), "Proveedor creado."));

    [HttpPut("{id:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<ProveedorDto>>> Editar(int id, [FromBody] ProveedorGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(id, request, UsuarioId, Ip), "Proveedor actualizado."));

    [HttpPut("{id:int}/estado")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<ProveedorDto>>> CambiarEstado(int id, [FromBody] EstadoRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CambiarEstadoAsync(id, request.Activo, UsuarioId, Ip),
            request.Activo ? "Proveedor activado." : "Proveedor desactivado."));
}
