using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Consultorio.Api.Controllers;

// EGR-01 Gastos y EGR-02 Consumo interno (Fase 7). Todo es de la sucursal de la sesión (la base la
// recibe del token, nunca de los datos enviados). Los comprobantes solo se leen por la API, con permiso.

/// <summary>EGR-01: egresos de los cuatro orígenes; solo los manuales se crean, editan y anulan aquí.</summary>
[Route("api/egr/gastos")]
public sealed class GastosController(IGastosService servicio) : ConsultorioControllerBase
{
    private const string P = "EGR-01";
    private const int TopeMultipart = 12 * 1024 * 1024;

    /// <summary>origen: MANUAL, COMPRA, DOCUMENTO o CONSUMO; estado: VIGENTE o ANULADO; texto: descripción o número.</summary>
    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<EgresoDto>>>> Listar([FromQuery] DateOnly? desde,
        [FromQuery] DateOnly? hasta, [FromQuery] string? origen, [FromQuery] int? categoriaGastoId, [FromQuery] int? proveedorId,
        [FromQuery] string? estado, [FromQuery] string? texto) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(desde, hasta, origen, categoriaGastoId, proveedorId, estado, texto)));

    [HttpGet("{id:int}")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<EgresoDto>>> Obtener(int id) =>
        Ok(ApiResponse.Ok(await servicio.ObtenerAsync(id)));

    /// <summary>Categorías de gasto activas (las de sistema solo para el filtro) y proveedores activos.</summary>
    [HttpGet("opciones")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<OpcionesGastosDto>>> Opciones() =>
        Ok(ApiResponse.Ok(await servicio.OpcionesAsync()));

    /// <summary>Multipart: los campos del gasto y, opcional, el comprobante en "archivo" (PDF, JPG o PNG de hasta 10 MB).</summary>
    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(TopeMultipart)]
    [RequestFormLimits(MultipartBodyLengthLimit = TopeMultipart)]
    public async Task<ActionResult<ApiResponse<EgresoDto>>> Crear([FromForm] GastoGuardarRequest request, IFormFile? archivo)
    {
        var gasto = await servicio.CrearAsync(request, archivo?.FileName, await LeerAsync(archivo), UsuarioId, Ip);
        return Ok(ApiResponse.Ok(gasto, $"Gasto registrado: {gasto.Descripcion}."));
    }

    /// <summary>Fecha y monto solo en el mes en curso; categoría, proveedor, número y descripción mientras el mes esté abierto
    /// (la descripción siempre).</summary>
    [HttpPut("{id:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<EgresoDto>>> Editar(int id, [FromBody] GastoGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(id, request, UsuarioId, Ip), "Gasto actualizado."));

    [HttpPost("{id:int}/anular")]
    [Permiso(P, Acciones.Anular)]
    public async Task<ActionResult<ApiResponse<EgresoDto>>> Anular(int id, [FromBody] AnularRequest request) =>
        Ok(ApiResponse.Ok(await servicio.AnularAsync(id, request.Motivo, UsuarioId, Ip), "Gasto anulado."));

    /// <summary>Multipart con "archivo": agrega o reemplaza el comprobante (el anterior se conserva). Vale aunque el mes esté cerrado.</summary>
    [HttpPost("{id:int}/comprobante")]
    [Permiso(P, Acciones.Editar)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(TopeMultipart)]
    [RequestFormLimits(MultipartBodyLengthLimit = TopeMultipart)]
    public async Task<ActionResult<ApiResponse<EgresoDto>>> Comprobante(int id, IFormFile? archivo) =>
        Ok(ApiResponse.Ok(await servicio.ComprobanteAsync(id, archivo?.FileName, await LeerAsync(archivo) ?? [], UsuarioId, Ip),
            "Comprobante guardado."));

    /// <summary>El comprobante para descargar, con su registro en la bitácora.</summary>
    [HttpGet("comprobantes/{comprobanteId:int}/archivo")]
    [Permiso(P, Acciones.Ver)]
    public async Task<IActionResult> Descargar(int comprobanteId)
    {
        var a = await servicio.AbrirComprobanteAsync(comprobanteId, verEnNavegador: false, UsuarioId, Ip);
        Encabezados();
        return File(a.Contenido, a.TipoMime, a.NombreArchivo);
    }

    /// <summary>El comprobante para verlo en el navegador (inline); en la bitácora como VER.</summary>
    [HttpGet("comprobantes/{comprobanteId:int}/ver")]
    [Permiso(P, Acciones.Ver)]
    public async Task<IActionResult> Ver(int comprobanteId)
    {
        var a = await servicio.AbrirComprobanteAsync(comprobanteId, verEnNavegador: true, UsuarioId, Ip);
        Encabezados();
        Response.Headers.ContentDisposition = new System.Net.Mime.ContentDisposition { Inline = true, FileName = a.NombreArchivo }.ToString();
        return File(a.Contenido, a.TipoMime);
    }

    private static async Task<byte[]?> LeerAsync(IFormFile? archivo)
    {
        if (archivo is null) return null;
        using var ms = new MemoryStream();
        await archivo.CopyToAsync(ms);
        return ms.ToArray();
    }

    private void Encabezados()
    {
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "no-store";
    }
}

/// <summary>EGR-02: insumos usados en la sucursal, valorados al costo promedio.</summary>
[Route("api/egr/consumos")]
public sealed class ConsumosController(IConsumosService servicio) : ConsultorioControllerBase
{
    private const string P = "EGR-02";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<ConsumoDto>>>> Listar([FromQuery] DateOnly? desde,
        [FromQuery] DateOnly? hasta, [FromQuery] int? pacienteId, [FromQuery] string? estado) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(desde, hasta, pacienteId, estado)));

    [HttpGet("{id:int}")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ConsumoDto>>> Obtener(int id) =>
        Ok(ApiResponse.Ok(await servicio.ObtenerAsync(id)));

    /// <summary>Artículos activos con control de inventario, con su existencia en la sucursal.</summary>
    [HttpGet("articulos")]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<ExistenciaDto>>>> Articulos([FromQuery] string? texto) =>
        Ok(ApiResponse.Ok(await servicio.BuscarArticulosAsync(texto)));

    /// <summary>Búsqueda de pacientes para ligar el consumo: solo activos; con todos=true también inactivos (filtro).</summary>
    [HttpGet("pacientes")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<PacienteFacDto>>>> Pacientes([FromQuery] string? texto,
        [FromQuery] bool? todos) =>
        Ok(ApiResponse.Ok(await servicio.BuscarPacientesAsync(texto, todos ?? false)));

    /// <summary>La atención y su paciente, para abrir EGR-02 desde "Insumos usados" de CLI-02.</summary>
    [HttpGet("atenciones/{id:int}")]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<AtencionFacDto>>> Atencion(int id) =>
        Ok(ApiResponse.Ok(await servicio.AtencionAsync(id)));

    /// <summary>Registra el consumo con la fecha de hoy: saca la existencia y genera su egreso si el valor es mayor que 0.</summary>
    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<ConsumoDto>>> Crear([FromBody] ConsumoCrearRequest request)
    {
        var consumo = await servicio.CrearAsync(request, UsuarioId, Ip);
        return Ok(ApiResponse.Ok(consumo, $"Consumo N.º {consumo.ConsumoId} registrado."));
    }

    /// <summary>Anula con motivo: devuelve la existencia al costo de cada línea y anula su egreso.</summary>
    [HttpPost("{id:int}/anular")]
    [Permiso(P, Acciones.Anular)]
    public async Task<ActionResult<ApiResponse<ConsumoDto>>> Anular(int id, [FromBody] AnularRequest request)
    {
        var consumo = await servicio.AnularAsync(id, request.Motivo, UsuarioId, Ip);
        return Ok(ApiResponse.Ok(consumo, $"Consumo N.º {consumo.ConsumoId} anulado."));
    }
}
