using System.Text.Json;
using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Consultorio.Api.Controllers;

/// <summary>
/// FAC-01 Facturación y FAC-02 hoja matricial (Fase 6A). Todo en la sucursal de la sesión (la base la recibe del
/// token, nunca de los datos enviados). El recibo (RECIBO) y la emisión sin existencia (SIN_STOCK) los vuelve a
/// validar la base. La consulta y la reimpresión (FAC-03) y la anulación (FAC-04) están en <see cref="DocumentosController"/>.
/// </summary>
[Route("api/fac")]
public sealed class FacturacionController(IFacturacionService servicio) : ConsultorioControllerBase
{
    private const string P = "FAC-01";

    /// <summary>CAI activo de la sucursal con sus alertas, próximos números, parámetros, formas de pago, médicos,
    /// impuestos y los permisos RECIBO y SIN_STOCK del usuario.</summary>
    [HttpGet("opciones")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<OpcionesFacturacionDto>>> Opciones() =>
        Ok(ApiResponse.Ok(await servicio.OpcionesAsync(Sesion.RolId)));

    /// <summary>Servicios y artículos activos con su precio sin ISV y la existencia de la sucursal.</summary>
    [HttpGet("items")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<ItemFacturableDto>>>> Items([FromQuery] string? texto) =>
        Ok(ApiResponse.Ok(await servicio.BuscarItemsAsync(texto)));

    /// <summary>Búsqueda rápida de pacientes (nombre, identificación o teléfono) para el cliente del documento.</summary>
    [HttpGet("pacientes")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<PacienteFacDto>>>> Pacientes([FromQuery] string? texto) =>
        Ok(ApiResponse.Ok(await servicio.BuscarPacientesAsync(texto)));

    /// <summary>Paciente y médico de una atención ("Facturar" desde CLI-02), sin contenido clínico.</summary>
    [HttpGet("atenciones/{id:int}")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<AtencionFacDto>>> Atencion(int id) =>
        Ok(ApiResponse.Ok(await servicio.AtencionAsync(id)));

    /// <summary>Emite una factura SAR o un recibo interno. Sin existencia con ADVERTIR responde 409 (SIN_STOCK):
    /// se reenvía con confirmarSinStock = true.</summary>
    [HttpPost("documentos")]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<DocumentoEmitidoDto>>> Emitir([FromBody] DocumentoEmitirRequest request)
    {
        var d = await servicio.EmitirAsync(request, UsuarioId, Ip);
        var mensaje = d.Tipo == "FACTURA" ? $"Factura {d.NumeroDocumento} emitida." : $"Recibo {d.NumeroDocumento} emitido.";
        return Ok(ApiResponse.Ok(d, mensaje));
    }

    /// <summary>FAC-02: hoja del documento que el usuario acaba de emitir (hoy, en esta sucursal), con el total en
    /// letras, en el formato de FORMATO_FACTURA (matricial o carta). Para reimprimir después se usa FAC-03.</summary>
    [HttpGet("documentos/{id:int}/hoja")]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Hoja(int id) =>
        Ok(ApiResponse.Ok(await servicio.HojaEmisionAsync(id, UsuarioId)));
}

/// <summary>
/// FAC-03 Consulta y reimpresión y FAC-04 Anulación (Fase 6B). Solo los documentos de la sucursal de la sesión.
/// La reimpresión siempre es COPIA (matricial o carta) y queda en la bitácora. La anulación (ANULAR, sin caché)
/// devuelve los artículos y anula el egreso de las no cobradas; la base valida el mes y la sucursal.
/// </summary>
[Route("api/fac/documentos")]
public sealed class DocumentosController(IDocumentosService servicio) : ConsultorioControllerBase
{
    /// <summary>Documentos de la sucursal por número, fechas, paciente o cliente, estado y tipo, con tope.</summary>
    [HttpGet]
    [PermisoEnAlguna(Acciones.Ver, "FAC-03", "FAC-04")]
    public async Task<ActionResult<ApiResponse<ListadoConTope<DocumentoListadoDto>>>> Listar([FromQuery] string? numero,
        [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, [FromQuery] string? cliente, [FromQuery] string? estado,
        [FromQuery] string? tipo) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(numero, desde, hasta, cliente, estado, tipo)));

    [HttpGet("{id:int}")]
    [PermisoEnAlguna(Acciones.Ver, "FAC-03", "FAC-04")]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Detalle(int id) =>
        Ok(ApiResponse.Ok(await servicio.DetalleAsync(id)));

    /// <summary>Hoja del documento como COPIA, en el formato elegido (MATRICIAL o CARTA), con el total en letras.</summary>
    [HttpPost("{id:int}/reimpresion")]
    [Permiso("FAC-03", Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Reimprimir(int id, [FromBody] DocumentoReimprimirRequest request) =>
        Ok(ApiResponse.Ok(await servicio.ReimprimirAsync(id, request.Formato, UsuarioId, Ip)));

    /// <summary>Anula con motivo. Factura SAR solo en su mes de emisión; recibo sin límite; solo desde la sucursal
    /// que emitió. La devolución de efectivo desde la caja llega con la Fase 9.</summary>
    [HttpPost("{id:int}/anular")]
    [Permiso("FAC-04", Acciones.Anular)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Anular(int id, [FromBody] DocumentoAnularRequest request)
    {
        var d = await servicio.AnularAsync(id, request.Motivo, UsuarioId, Ip);
        var numero = d.GetProperty("numeroDocumento").GetString();
        var mensaje = d.GetProperty("tipo").GetString() == "FACTURA" ? $"Factura {numero} anulada." : $"Recibo {numero} anulado.";
        return Ok(ApiResponse.Ok(d, mensaje));
    }
}
