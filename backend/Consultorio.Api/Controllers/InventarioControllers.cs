using System.Text.Json;
using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Consultorio.Api.Controllers;

// INV-01 a INV-05 (fases 5A y 5B). Todo es de la sucursal de la sesión (la base la recibe
// del token, nunca de los datos enviados). Las impresiones se piden con POST: quedan en la bitácora.

/// <summary>INV-01 Existencias, INV-05 Alertas y opciones de filtro de las pantallas de inventario.</summary>
[Route("api/inv")]
public sealed class ExistenciasController(IExistenciasService servicio) : ConsultorioControllerBase
{
    /// <summary>Categorías de artículos y motivos de ajuste.</summary>
    [HttpGet("opciones")]
    [PermisoEnAlguna(Acciones.Ver, "INV-01", "INV-03", "INV-04", "INV-05")]
    public async Task<ActionResult<ApiResponse<OpcionesInventarioDto>>> Opciones() =>
        Ok(ApiResponse.Ok(await servicio.OpcionesAsync()));

    /// <summary>Existencias de la sucursal; estado: NORMAL, BAJO_MINIMO o AGOTADO.</summary>
    [HttpGet("existencias")]
    [Permiso("INV-01", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<ExistenciaDto>>>> Existencias([FromQuery] string? texto,
        [FromQuery] int? categoriaArticuloId, [FromQuery] string? estado) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(texto, categoriaArticuloId, estado)));

    /// <summary>Artículos activos bajo mínimo o agotados, primero los agotados.</summary>
    [HttpGet("alertas")]
    [Permiso("INV-05", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<ExistenciaDto>>>> Alertas([FromQuery] string? texto,
        [FromQuery] int? categoriaArticuloId) =>
        Ok(ApiResponse.Ok(await servicio.AlertasAsync(texto, categoriaArticuloId)));

    /// <summary>Búsqueda de artículos con su existencia, para una línea de compra o de ajuste, o para el kárdex.</summary>
    [HttpGet("articulos")]
    [PermisoEnAlguna(Acciones.Ver, "INV-02", "INV-03", "INV-04")]
    public async Task<ActionResult<ApiResponse<ListadoConTope<ExistenciaDto>>>> Articulos([FromQuery] string? texto) =>
        Ok(ApiResponse.Ok(await servicio.BuscarArticulosAsync(texto)));
}

/// <summary>INV-03 Ajustes.</summary>
[Route("api/inv/ajustes")]
public sealed class AjustesController(IAjustesService servicio) : ConsultorioControllerBase
{
    private const string P = "INV-03";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<AjusteDto>>>> Listar([FromQuery] DateOnly? desde,
        [FromQuery] DateOnly? hasta, [FromQuery] string? motivo) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(desde, hasta, motivo)));

    [HttpGet("{id:int}")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<AjusteDto>>> Obtener(int id) =>
        Ok(ApiResponse.Ok(await servicio.ObtenerAsync(id)));

    /// <summary>Registra el ajuste con la fecha de hoy. No se edita ni se anula.</summary>
    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<AjusteDto>>> Crear([FromBody] AjusteCrearRequest request)
    {
        var ajuste = await servicio.CrearAsync(request, UsuarioId, Ip);
        return Ok(ApiResponse.Ok(ajuste, $"Ajuste N.º {ajuste.Numero} registrado."));
    }

    [HttpPost("{id:int}/impresion")]
    [Permiso(P, Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Imprimir(int id) =>
        Ok(ApiResponse.Ok(await servicio.ImprimirAsync(id, UsuarioId, Ip)));
}

/// <summary>INV-04 Kárdex.</summary>
[Route("api/inv/kardex")]
public sealed class KardexController(IKardexService servicio) : ConsultorioControllerBase
{
    private const string P = "INV-04";

    /// <summary>Movimientos del artículo en la sucursal; por defecto, el mes en curso.</summary>
    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<KardexDto>>> Consultar([FromQuery] int articuloId, [FromQuery] DateOnly? desde,
        [FromQuery] DateOnly? hasta) =>
        Ok(ApiResponse.Ok(await servicio.ConsultarAsync(articuloId, desde, hasta)));

    [HttpPost("impresion")]
    [Permiso(P, Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Imprimir([FromBody] KardexImprimirRequest request) =>
        Ok(ApiResponse.Ok(await servicio.ImprimirAsync(request, UsuarioId, Ip)));
}

/// <summary>INV-02 Compras (Fase 5B). La compra suma a la existencia de la sucursal de la sesión, recalcula el
/// costo promedio global y genera su egreso; se anula con motivo, solo desde su sucursal.</summary>
[Route("api/inv/compras")]
public sealed class ComprasController(IComprasService servicio) : ConsultorioControllerBase
{
    private const string P = "INV-02";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<CompraDto>>>> Listar([FromQuery] DateOnly? desde,
        [FromQuery] DateOnly? hasta, [FromQuery] int? proveedorId, [FromQuery] string? factura, [FromQuery] string? estado) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(desde, hasta, proveedorId, factura, estado)));

    [HttpGet("{id:int}")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<CompraDto>>> Obtener(int id) =>
        Ok(ApiResponse.Ok(await servicio.ObtenerAsync(id)));

    /// <summary>Proveedores activos (formulario y filtro).</summary>
    [HttpGet("proveedores")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<ProveedorDto>>>> Proveedores([FromQuery] string? texto) =>
        Ok(ApiResponse.Ok(await servicio.ProveedoresAsync(texto)));

    /// <summary>Registra la compra con la fecha de la factura del proveedor (pasada o de hoy, en un mes abierto).</summary>
    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<CompraDto>>> Crear([FromBody] CompraCrearRequest request)
    {
        var compra = await servicio.CrearAsync(request, UsuarioId, Ip);
        return Ok(ApiResponse.Ok(compra, $"Compra registrada: {compra.Proveedor}, factura {compra.NumeroFactura}."));
    }

    /// <summary>Anula la compra con motivo: saca la existencia que entró y anula su egreso; el costo promedio no se revierte.</summary>
    [HttpPost("{id:int}/anular")]
    [Permiso(P, Acciones.Anular)]
    public async Task<ActionResult<ApiResponse<CompraDto>>> Anular(int id, [FromBody] CompraAnularRequest request)
    {
        var compra = await servicio.AnularAsync(id, request, UsuarioId, Ip);
        return Ok(ApiResponse.Ok(compra, $"Compra anulada: {compra.Proveedor}, factura {compra.NumeroFactura}."));
    }
}
