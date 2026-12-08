using System.Text.Json;
using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Consultorio.Api.Controllers;

/// <summary>
/// FAC-01 Facturación y FAC-02 hoja matricial (Fase 6A). Todo en la sucursal de la sesión (la base la recibe del
/// token, nunca de los datos enviados). El recibo (RECIBO) y la emisión sin existencia (SIN_STOCK) los vuelve a
/// validar la base. La consulta y la reimpresión (FAC-03) y la anulación (FAC-04) llegan en la Fase 6B.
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

    /// <summary>FAC-02: datos de la hoja matricial del documento que el usuario acaba de emitir (hoy, en esta
    /// sucursal), con el total en letras. Para reimprimir después se usa FAC-03 (Fase 6B).</summary>
    [HttpGet("documentos/{id:int}/hoja")]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Hoja(int id) =>
        Ok(ApiResponse.Ok(await servicio.HojaEmisionAsync(id, UsuarioId)));
}
