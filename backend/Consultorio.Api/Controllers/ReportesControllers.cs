using System.Text.Json;
using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Consultorio.Api.Controllers;

// REP-01 a REP-06 (Fase 8A). Cada reporte tiene su consulta (VER) y su impresión (IMPRIMIR: encabezado del consultorio
// con la sucursal del filtro + el reporte). Filtro de sucursal en todos: sucursalId (una de las del usuario) o
// todas=true (solo quien las tiene todas); sin nada, la sucursal de la sesión.

[Route("api/rep")]
public sealed class ReportesController(IReportesService servicio, IGastosService gastos, IFacturacionService facturacion)
    : ConsultorioControllerBase
{
    /// <summary>Sucursales del filtro: las del usuario, si puede elegir "Todas" y si el filtro se muestra.</summary>
    [HttpGet("opciones")]
    [PermisoEnAlguna(Acciones.Ver, "REP-01", "REP-02", "REP-03", "REP-04", "REP-05", "REP-06")]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Opciones() =>
        Ok(ApiResponse.Ok(await servicio.OpcionesAsync(UsuarioId)));

    // ---------- REP-01 Ingresos ----------

    /// <summary>tipo: FACTURA o RECIBO (vacío, los dos); agrupar: DIA, TIPO, FORMA_PAGO, MEDICO o SERVICIO.</summary>
    [HttpGet("ingresos")]
    [Permiso("REP-01", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Ingresos([FromQuery] int? sucursalId, [FromQuery] bool todas,
        [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, [FromQuery] string? tipo, [FromQuery] string? agrupar) =>
        Ok(ApiResponse.Ok(await servicio.IngresosAsync(UsuarioId, new(sucursalId, todas), desde, hasta, tipo, agrupar, false)));

    [HttpGet("ingresos/impresion")]
    [Permiso("REP-01", Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> IngresosImpresion([FromQuery] int? sucursalId,
        [FromQuery] bool todas, [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, [FromQuery] string? tipo,
        [FromQuery] string? agrupar) =>
        Ok(ApiResponse.Ok(await servicio.IngresosAsync(UsuarioId, new(sucursalId, todas), desde, hasta, tipo, agrupar, true)));

    // ---------- REP-02 Egresos ----------

    /// <summary>Categorías de gasto (también las de sistema) y proveedores activos, para los filtros.</summary>
    [HttpGet("egresos/opciones")]
    [Permiso("REP-02", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<OpcionesGastosDto>>> EgresosOpciones() =>
        Ok(ApiResponse.Ok(await gastos.OpcionesAsync()));

    /// <summary>origen: MANUAL, COMPRA, CONSUMO o DOCUMENTO; agrupar: FECHA, CATEGORIA, PROVEEDOR u ORIGEN. Detalle con tope.</summary>
    [HttpGet("egresos")]
    [Permiso("REP-02", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Egresos([FromQuery] int? sucursalId, [FromQuery] bool todas,
        [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, [FromQuery] string? origen, [FromQuery] int? categoriaGastoId,
        [FromQuery] int? proveedorId, [FromQuery] string? agrupar) =>
        Ok(ApiResponse.Ok(await servicio.EgresosAsync(UsuarioId, new(sucursalId, todas), desde, hasta, origen, categoriaGastoId,
            proveedorId, agrupar, false)));

    [HttpGet("egresos/impresion")]
    [Permiso("REP-02", Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> EgresosImpresion([FromQuery] int? sucursalId, [FromQuery] bool todas,
        [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, [FromQuery] string? origen, [FromQuery] int? categoriaGastoId,
        [FromQuery] int? proveedorId, [FromQuery] string? agrupar) =>
        Ok(ApiResponse.Ok(await servicio.EgresosAsync(UsuarioId, new(sucursalId, todas), desde, hasta, origen, categoriaGastoId,
            proveedorId, agrupar, true)));

    // ---------- REP-03 Utilidad ----------

    /// <summary>Meses de desde a hasta (cualquier día del mes), hasta 60.</summary>
    [HttpGet("utilidad")]
    [Permiso("REP-03", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Utilidad([FromQuery] int? sucursalId, [FromQuery] bool todas,
        [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta) =>
        Ok(ApiResponse.Ok(await servicio.UtilidadAsync(UsuarioId, new(sucursalId, todas), desde, hasta, false)));

    [HttpGet("utilidad/impresion")]
    [Permiso("REP-03", Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> UtilidadImpresion([FromQuery] int? sucursalId,
        [FromQuery] bool todas, [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta) =>
        Ok(ApiResponse.Ok(await servicio.UtilidadAsync(UsuarioId, new(sucursalId, todas), desde, hasta, true)));

    // ---------- REP-04 Contador ----------

    [HttpGet("contador")]
    [Permiso("REP-04", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Contador([FromQuery] int? sucursalId, [FromQuery] bool todas,
        [FromQuery] int? anio, [FromQuery] int? mes) =>
        Ok(ApiResponse.Ok(await servicio.ContadorAsync(UsuarioId, new(sucursalId, todas), anio, mes, false)));

    [HttpGet("contador/impresion")]
    [Permiso("REP-04", Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> ContadorImpresion([FromQuery] int? sucursalId,
        [FromQuery] bool todas, [FromQuery] int? anio, [FromQuery] int? mes) =>
        Ok(ApiResponse.Ok(await servicio.ContadorAsync(UsuarioId, new(sucursalId, todas), anio, mes, true)));

    /// <summary>El Excel del mes: hojas Resumen (por CAI), Facturas y Saltos.</summary>
    [HttpGet("contador/excel")]
    [Permiso("REP-04", Acciones.Imprimir)]
    public async Task<IActionResult> ContadorExcel([FromQuery] int? sucursalId, [FromQuery] bool todas, [FromQuery] int? anio,
        [FromQuery] int? mes)
    {
        var a = await servicio.ContadorExcelAsync(UsuarioId, new(sucursalId, todas), anio, mes);
        Response.Headers.CacheControl = "no-store";
        return File(a.Contenido, a.TipoMime, a.NombreArchivo);
    }

    // ---------- REP-05 Recibos ----------

    [HttpGet("recibos")]
    [Permiso("REP-05", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Recibos([FromQuery] int? sucursalId, [FromQuery] bool todas,
        [FromQuery] int? anio, [FromQuery] int? mes) =>
        Ok(ApiResponse.Ok(await servicio.RecibosAsync(UsuarioId, new(sucursalId, todas), anio, mes, false)));

    [HttpGet("recibos/impresion")]
    [Permiso("REP-05", Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> RecibosImpresion([FromQuery] int? sucursalId,
        [FromQuery] bool todas, [FromQuery] int? anio, [FromQuery] int? mes) =>
        Ok(ApiResponse.Ok(await servicio.RecibosAsync(UsuarioId, new(sucursalId, todas), anio, mes, true)));

    // ---------- REP-06 Historial financiero del paciente ----------

    /// <summary>Búsqueda de pacientes para elegir el del reporte.</summary>
    [HttpGet("pacientes")]
    [Permiso("REP-06", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<PacienteFacDto>>>> Pacientes([FromQuery] string? texto) =>
        Ok(ApiResponse.Ok(await facturacion.BuscarPacientesAsync(texto)));

    [HttpGet("historial/{pacienteId:int}")]
    [Permiso("REP-06", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Historial(int pacienteId, [FromQuery] int? sucursalId,
        [FromQuery] bool todas, [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta) =>
        Ok(ApiResponse.Ok(await servicio.HistorialAsync(UsuarioId, new(sucursalId, todas), pacienteId, desde, hasta)));

    /// <summary>La impresión queda en la bitácora (REP-06 · IMPRIMIR, con el paciente y los filtros).</summary>
    [HttpPost("historial/{pacienteId:int}/impresion")]
    [Permiso("REP-06", Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> HistorialImpresion(int pacienteId, [FromQuery] int? sucursalId,
        [FromQuery] bool todas, [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta) =>
        Ok(ApiResponse.Ok(await servicio.HistorialImprimirAsync(UsuarioId, new(sucursalId, todas), pacienteId, desde, hasta, Ip)));
}
