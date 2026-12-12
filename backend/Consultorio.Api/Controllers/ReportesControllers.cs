using System.Text.Json;
using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Consultorio.Api.Controllers;

// REP-01 a REP-06 (Fase 8A) y REP-07 a REP-10 (Fase 8B). Cada reporte tiene su consulta (VER) y su impresión (IMPRIMIR: encabezado del consultorio
// con la sucursal del filtro + el reporte). Filtro de sucursal en todos: sucursalId (una de las del usuario) o
// todas=true (solo quien las tiene todas); sin nada, la sucursal de la sesión.

[Route("api/rep")]
public sealed class ReportesController(IReportesService servicio, IGastosService gastos, IFacturacionService facturacion)
    : ConsultorioControllerBase
{
    /// <summary>Sucursales del filtro: las del usuario, si puede elegir "Todas" y si el filtro se muestra.</summary>
    [HttpGet("opciones")]
    [PermisoEnAlguna(Acciones.Ver, "REP-01", "REP-02", "REP-03", "REP-04", "REP-05", "REP-06", "REP-07", "REP-08", "REP-09",
        "REP-10")]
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
        Ok(ApiResponse.Ok(await facturacion.BuscarPacientesAsync(texto, soloActivos: false)));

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

    // ---------- REP-07 Existencias valorizadas ----------

    /// <summary>Categorías de artículo para el filtro.</summary>
    [HttpGet("existencias/opciones")]
    [Permiso("REP-07", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<OpcionFacDto>>>> ExistenciasOpciones() =>
        Ok(ApiResponse.Ok(await servicio.CategoriasArticuloAsync()));

    /// <summary>Existencia actual distinta de cero × costo promedio; las negativas aparte y sin valor.</summary>
    [HttpGet("existencias")]
    [Permiso("REP-07", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Existencias([FromQuery] int? sucursalId, [FromQuery] bool todas,
        [FromQuery] int? categoriaArticuloId, [FromQuery] string? texto) =>
        Ok(ApiResponse.Ok(await servicio.ExistenciasAsync(UsuarioId, new(sucursalId, todas), categoriaArticuloId, texto, false)));

    [HttpGet("existencias/impresion")]
    [Permiso("REP-07", Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> ExistenciasImpresion([FromQuery] int? sucursalId,
        [FromQuery] bool todas, [FromQuery] int? categoriaArticuloId, [FromQuery] string? texto) =>
        Ok(ApiResponse.Ok(await servicio.ExistenciasAsync(UsuarioId, new(sucursalId, todas), categoriaArticuloId, texto, true)));

    // ---------- REP-08 Movimientos de inventario ----------

    /// <summary>Artículos con control de inventario (activos o no), para el filtro.</summary>
    [HttpGet("articulos")]
    [Permiso("REP-08", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<ArticuloRepDto>>>> Articulos([FromQuery] string? texto) =>
        Ok(ApiResponse.Ok(await servicio.BuscarArticulosAsync(texto)));

    /// <summary>tipo: COMPRA, ANULA_COMPRA, VENTA, CONSUMO, AJUSTE o DEV_ANULACION (vacío, todos). Detalle con tope.</summary>
    [HttpGet("movimientos")]
    [Permiso("REP-08", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Movimientos([FromQuery] int? sucursalId, [FromQuery] bool todas,
        [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, [FromQuery] string? tipo, [FromQuery] int? articuloId) =>
        Ok(ApiResponse.Ok(await servicio.MovimientosAsync(UsuarioId, new(sucursalId, todas), desde, hasta, tipo, articuloId, false)));

    [HttpGet("movimientos/impresion")]
    [Permiso("REP-08", Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> MovimientosImpresion([FromQuery] int? sucursalId,
        [FromQuery] bool todas, [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, [FromQuery] string? tipo,
        [FromQuery] int? articuloId) =>
        Ok(ApiResponse.Ok(await servicio.MovimientosAsync(UsuarioId, new(sucursalId, todas), desde, hasta, tipo, articuloId, true)));

    // ---------- REP-09 Consumo interno ----------

    /// <summary>agrupar: ARTICULO o PACIENTE. Solo los consumos de EGR-02; detalle con tope.</summary>
    [HttpGet("consumo")]
    [Permiso("REP-09", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Consumo([FromQuery] int? sucursalId, [FromQuery] bool todas,
        [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, [FromQuery] string? agrupar) =>
        Ok(ApiResponse.Ok(await servicio.ConsumoAsync(UsuarioId, new(sucursalId, todas), desde, hasta, agrupar, false)));

    [HttpGet("consumo/impresion")]
    [Permiso("REP-09", Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> ConsumoImpresion([FromQuery] int? sucursalId,
        [FromQuery] bool todas, [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, [FromQuery] string? agrupar) =>
        Ok(ApiResponse.Ok(await servicio.ConsumoAsync(UsuarioId, new(sucursalId, todas), desde, hasta, agrupar, true)));

    // ---------- REP-10 Artículos más vendidos y consumidos ----------

    /// <summary>top: 10, 20 (por omisión) o 50.</summary>
    [HttpGet("mas-movidos")]
    [Permiso("REP-10", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> MasMovidos([FromQuery] int? sucursalId, [FromQuery] bool todas,
        [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, [FromQuery] int? top) =>
        Ok(ApiResponse.Ok(await servicio.ArticulosAsync(UsuarioId, new(sucursalId, todas), desde, hasta, top, false)));

    [HttpGet("mas-movidos/impresion")]
    [Permiso("REP-10", Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> MasMovidosImpresion([FromQuery] int? sucursalId,
        [FromQuery] bool todas, [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, [FromQuery] int? top) =>
        Ok(ApiResponse.Ok(await servicio.ArticulosAsync(UsuarioId, new(sucursalId, todas), desde, hasta, top, true)));
}

// DSH-01 (Fase 8B): entra quien tenga DSH-01 · VER o el permiso de algún bloque (Inicio muestra los bloques sin exigir
// DSH-01, decisión del usuario). Cada bloque sin permiso llega en null. Siempre de la sucursal de la sesión.
[Route("api/dsh")]
public sealed class DashboardController(IDashboardService servicio, IReportesService reportes) : ConsultorioControllerBase
{
    /// <summary>soloMisCitas (por omisión true): si el usuario está ligado a un médico, solo sus citas de hoy.</summary>
    [HttpGet]
    [PermisoEnAlguna(Acciones.Ver, "DSH-01", "PAC-02", "INV-05", "FAC-01", "CFG-02")]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Obtener([FromQuery] bool soloMisCitas = true) =>
        Ok(ApiResponse.Ok(await servicio.ObtenerAsync(UsuarioId, Sesion.RolId, soloMisCitas)));

    // ---------- Indicadores y gráficas: filtro de sucursal como en los reportes (sucursalId o todas) ----------

    /// <summary>Sucursales del filtro de los indicadores y las gráficas.</summary>
    [HttpGet("opciones")]
    [PermisoEnAlguna(Acciones.Ver, "PAC-01", "CLI-05", "REP-01", "REP-03")]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Opciones() =>
        Ok(ApiResponse.Ok(await reportes.OpcionesAsync(UsuarioId)));

    /// <summary>Día, semana y mes contra el mismo tramo del período anterior. Cada indicador sin permiso llega en null.</summary>
    [HttpGet("indicadores")]
    [PermisoEnAlguna(Acciones.Ver, "PAC-01", "CLI-05", "REP-01", "REP-03")]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Indicadores([FromQuery] int? sucursalId, [FromQuery] bool todas) =>
        Ok(ApiResponse.Ok(await servicio.IndicadoresAsync(UsuarioId, Sesion.RolId, new(sucursalId, todas))));

    /// <summary>periodo: DIA (30 días), SEMANA (12, de lunes a domingo) o MES (12). Atenciones y pacientes nuevos.</summary>
    [HttpGet("graficas/pacientes")]
    [PermisoEnAlguna(Acciones.Ver, "PAC-01", "CLI-05")]
    public async Task<ActionResult<ApiResponse<JsonElement>>> GraficaPacientes([FromQuery] int? sucursalId, [FromQuery] bool todas,
        [FromQuery] string? periodo = "DIA") =>
        Ok(ApiResponse.Ok(await servicio.GraficaPacientesAsync(UsuarioId, new(sucursalId, todas), periodo)));

    /// <summary>Ingresos sin ISV ni anulados por período, como REP-01.</summary>
    [HttpGet("graficas/ingresos")]
    [Permiso("REP-01", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> GraficaIngresos([FromQuery] int? sucursalId, [FromQuery] bool todas,
        [FromQuery] string? periodo = "DIA") =>
        Ok(ApiResponse.Ok(await servicio.GraficaIngresosAsync(UsuarioId, new(sucursalId, todas), periodo, false)));

    /// <summary>Ingresos, gastos (manuales y compras) y utilidad por período, como REP-03.</summary>
    [HttpGet("graficas/utilidad")]
    [Permiso("REP-03", Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> GraficaUtilidad([FromQuery] int? sucursalId, [FromQuery] bool todas,
        [FromQuery] string? periodo = "DIA") =>
        Ok(ApiResponse.Ok(await servicio.GraficaIngresosAsync(UsuarioId, new(sucursalId, todas), periodo, true)));
}
