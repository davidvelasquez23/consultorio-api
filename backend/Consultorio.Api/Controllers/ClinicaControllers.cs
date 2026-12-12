using System.Text.Json;
using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Consultorio.Api.Controllers;

// CLI-01 a CLI-05. Las impresiones (IMP-01 a IMP-04) usan IMPRIMIR de su pantalla de origen, se
// piden con POST (cada una queda en la bitácora) y devuelven solo datos clínicos, sin montos.

/// <summary>
/// Paciente del expediente: búsqueda y datos del encabezado, con VER en PAC-01 o en cualquier
/// pantalla CLI (revisión de la 4B). Solo lectura; crear y editar siguen en PAC-01.
/// </summary>
[Route("api/cli/pacientes")]
public sealed class ExpedientePacientesController(IPacientesService servicio) : ConsultorioControllerBase
{
    [HttpGet]
    [PermisoEnAlguna(Acciones.Ver, "PAC-01", "CLI-01", "CLI-02", "CLI-03", "CLI-04", "CLI-05")]
    public async Task<ActionResult<ApiResponse<ListadoConTope<PacienteDto>>>> Listar([FromQuery] string? texto) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(texto, null))); // también inactivos: el expediente se sigue consultando

    [HttpGet("{id:int}")]
    [PermisoEnAlguna(Acciones.Ver, "PAC-01", "CLI-01", "CLI-02", "CLI-03", "CLI-04", "CLI-05")]
    public async Task<ActionResult<ApiResponse<PacienteDto>>> Obtener(int id) =>
        Ok(ApiResponse.Ok(await servicio.ObtenerAsync(id)));
}

/// <summary>CLI-01 Antecedentes.</summary>
[Route("api/cli/antecedentes")]
public sealed class AntecedentesController(IAntecedentesService servicio) : ConsultorioControllerBase
{
    private const string P = "CLI-01";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AntecedenteDto>>>> Listar([FromQuery] int pacienteId) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(pacienteId)));

    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<AntecedenteDto>>> Crear([FromBody] AntecedenteCrearRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearAsync(request, UsuarioId, Ip), "Antecedente agregado."));

    /// <summary>Editar o marcar que ya no aplica (vigente = false). Los antecedentes no se borran.</summary>
    [HttpPut("{id:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<AntecedenteDto>>> Editar(int id, [FromBody] AntecedenteEditarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(id, request, UsuarioId, Ip), "Antecedente actualizado."));
}

/// <summary>CLI-02 Atención e IMP-02 Nota de consulta.</summary>
[Route("api/cli/atenciones")]
public sealed class AtencionesController(IAtencionesService servicio, INotasConstanciasService notasConstancias)
    : ConsultorioControllerBase
{
    private const string P = "CLI-02";

    /// <summary>Si el usuario puede agregar una nota aclaratoria o emitir una constancia o incapacidad (Fase 9A).</summary>
    [HttpGet("{id:int}/acciones")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<AtencionAccionesDto>>> AccionesAsync(int id) =>
        Ok(ApiResponse.Ok(await notasConstancias.AccionesAsync(id, UsuarioId)));

    /// <summary>Médicos activos, médico del usuario, si es administrador y rangos de los signos vitales.</summary>
    [HttpGet("opciones")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<AtencionOpcionesDto>>> Opciones() =>
        Ok(ApiResponse.Ok(await servicio.OpcionesAsync(UsuarioId)));

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<AtencionDto>>>> Listar([FromQuery] int pacienteId) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(pacienteId, UsuarioId)));

    [HttpGet("{id:int}")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<AtencionDto>>> Obtener(int id) =>
        Ok(ApiResponse.Ok(await servicio.ObtenerAsync(id, UsuarioId)));

    /// <summary>Con citaId, la cita pasa a ATENDIDA en la misma transacción.</summary>
    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<AtencionDto>>> Crear([FromBody] AtencionCrearRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearAsync(request, UsuarioId, Ip), "Atención guardada."));

    /// <summary>Solo el mismo día, por el médico de la atención o el administrador.</summary>
    [HttpPut("{id:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<AtencionDto>>> Editar(int id, [FromBody] AtencionEditarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(id, request, UsuarioId, Ip), "Atención actualizada."));

    /// <summary>IMP-02: nota de consulta con sus notas aclaratorias.</summary>
    [HttpPost("{id:int}/impresion")]
    [Permiso(P, Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Imprimir(int id) =>
        Ok(ApiResponse.Ok(await servicio.ImprimirAsync(id, UsuarioId, Ip)));
}

/// <summary>
/// CLI-02 Notas aclaratorias (Fase 9A): solo para atenciones de días anteriores, por el médico de la atención o el
/// administrador; no se editan ni se anulan.
/// </summary>
[Route("api/cli/notas")]
public sealed class NotasAclaratoriasController(INotasConstanciasService servicio) : ConsultorioControllerBase
{
    private const string P = "CLI-02";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<NotaAclaratoriaDto>>>> Listar([FromQuery] int atencionId) =>
        Ok(ApiResponse.Ok(await servicio.ListarNotasAsync(atencionId)));

    [HttpPost]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<NotaAclaratoriaDto>>> Crear([FromBody] NotaAclaratoriaCrearRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearNotaAsync(request, UsuarioId, Ip), "Nota aclaratoria agregada."));
}

/// <summary>
/// CLI-02 Constancias e incapacidades e IMP-04 (Fase 9A). Las emite un médico ligado y activo, a su nombre (la
/// incapacidad, solo el médico de la atención); se anulan con motivo por quien las emitió o el administrador.
/// </summary>
[Route("api/cli/constancias")]
public sealed class ConstanciasController(INotasConstanciasService servicio) : ConsultorioControllerBase
{
    private const string P = "CLI-02";

    /// <summary>Constancias de un paciente o de una atención.</summary>
    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<ConstanciaDto>>>> Listar([FromQuery] int? pacienteId,
        [FromQuery] int? atencionId) =>
        Ok(ApiResponse.Ok(await servicio.ListarConstanciasAsync(pacienteId, atencionId, UsuarioId)));

    [HttpGet("{id:int}")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ConstanciaDto>>> Obtener(int id) =>
        Ok(ApiResponse.Ok(await servicio.ObtenerConstanciaAsync(id, UsuarioId)));

    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<ConstanciaDto>>> Crear([FromBody] ConstanciaCrearRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearConstanciaAsync(request, UsuarioId, Ip),
            request.Tipo.Trim().Equals("INCAPACIDAD", StringComparison.OrdinalIgnoreCase) ? "Incapacidad emitida." : "Constancia emitida."));

    /// <summary>No se edita: se anula con motivo.</summary>
    [HttpPost("{id:int}/anular")]
    [Permiso(P, Acciones.Anular)]
    public async Task<ActionResult<ApiResponse<ConstanciaDto>>> Anular(int id, [FromBody] AnularRequest request) =>
        Ok(ApiResponse.Ok(await servicio.AnularConstanciaAsync(id, request.Motivo, UsuarioId, Ip), "Constancia anulada."));

    /// <summary>IMP-04, con la firma y el sello del médico. Una anulada no se imprime.</summary>
    [HttpPost("{id:int}/impresion")]
    [Permiso(P, Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Imprimir(int id) =>
        Ok(ApiResponse.Ok(await servicio.ImprimirConstanciaAsync(id, UsuarioId, Ip)));
}

/// <summary>CLI-03 Recetas e IMP-01.</summary>
[Route("api/cli/recetas")]
public sealed class RecetasController(IRecetasService servicio) : ConsultorioControllerBase
{
    private const string P = "CLI-03";

    /// <summary>Recetas de un paciente o de una atención.</summary>
    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<RecetaDto>>>> Listar([FromQuery] int? pacienteId,
        [FromQuery] int? atencionId) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(pacienteId, atencionId)));

    [HttpGet("{id:int}")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<RecetaDto>>> Obtener(int id) =>
        Ok(ApiResponse.Ok(await servicio.ObtenerAsync(id)));

    /// <summary>Artículos activos para tomar el medicamento (sin precios), sin exigir MNT-03.</summary>
    [HttpGet("articulos")]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<ArticuloRecetaDto>>>> BuscarArticulos([FromQuery] string? texto) =>
        Ok(ApiResponse.Ok(await servicio.BuscarArticulosAsync(texto)));

    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<RecetaDto>>> Crear([FromBody] RecetaCrearRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearAsync(request, UsuarioId, Ip), "Receta guardada."));

    /// <summary>La receta no se edita: se anula con motivo.</summary>
    [HttpPost("{id:int}/anular")]
    [Permiso(P, Acciones.Anular)]
    public async Task<ActionResult<ApiResponse<RecetaDto>>> Anular(int id, [FromBody] AnularRequest request) =>
        Ok(ApiResponse.Ok(await servicio.AnularAsync(id, request.Motivo, UsuarioId, Ip), "Receta anulada."));

    /// <summary>IMP-01. Una receta anulada no se imprime.</summary>
    [HttpPost("{id:int}/impresion")]
    [Permiso(P, Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Imprimir(int id) =>
        Ok(ApiResponse.Ok(await servicio.ImprimirAsync(id, UsuarioId, Ip)));
}

/// <summary>CLI-04 Adjuntos: PDF, JPG o PNG de hasta 10 MB; se descargan solo por aquí, con permiso.</summary>
[Route("api/cli/adjuntos")]
public sealed class AdjuntosController(IAdjuntosService servicio) : ConsultorioControllerBase
{
    private const string P = "CLI-04";

    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<AdjuntoDto>>>> Listar([FromQuery] int pacienteId) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(pacienteId)));

    /// <summary>Multipart: archivo, pacienteId, atencionId (opcional) y descripcion (opcional).</summary>
    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 12 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<AdjuntoDto>>> Subir([FromForm] int pacienteId, [FromForm] int? atencionId,
        [FromForm] string? descripcion, IFormFile? archivo)
    {
        byte[] bytes = [];
        if (archivo is not null)
        {
            using var ms = new MemoryStream();
            await archivo.CopyToAsync(ms);
            bytes = ms.ToArray();
        }
        return Ok(ApiResponse.Ok(await servicio.SubirAsync(pacienteId, atencionId, descripcion, archivo?.FileName, bytes,
            UsuarioId, Ip), "Adjunto guardado."));
    }

    /// <summary>El archivo se conserva.</summary>
    [HttpPost("{id:int}/anular")]
    [Permiso(P, Acciones.Anular)]
    public async Task<ActionResult<ApiResponse<AdjuntoDto>>> Anular(int id, [FromBody] AnularRequest request) =>
        Ok(ApiResponse.Ok(await servicio.AnularAsync(id, request.Motivo, UsuarioId, Ip), "Adjunto anulado; el archivo se conserva."));

    /// <summary>El archivo para descargar, con su registro en la bitácora (F4B-9).</summary>
    [HttpGet("{id:int}/archivo")]
    [Permiso(P, Acciones.Ver)]
    public async Task<IActionResult> Descargar(int id)
    {
        var a = await servicio.AbrirAsync(id, verEnNavegador: false, UsuarioId, Ip);
        Encabezados();
        return File(a.Contenido, a.TipoMime, a.NombreArchivo);
    }

    /// <summary>El archivo para verlo en el navegador (inline); en la bitácora como VER.</summary>
    [HttpGet("{id:int}/ver")]
    [Permiso(P, Acciones.Ver)]
    public async Task<IActionResult> Ver(int id)
    {
        var a = await servicio.AbrirAsync(id, verEnNavegador: true, UsuarioId, Ip);
        Encabezados();
        Response.Headers.ContentDisposition = new System.Net.Mime.ContentDisposition { Inline = true, FileName = a.NombreArchivo }.ToString();
        return File(a.Contenido, a.TipoMime);
    }

    private void Encabezados()
    {
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "no-store";
    }
}

/// <summary>CLI-05 Historial e IMP-03 Expediente completo.</summary>
[Route("api/cli/historial")]
public sealed class HistorialController(IHistorialService servicio) : ConsultorioControllerBase
{
    private const string P = "CLI-05";

    /// <summary>Línea de tiempo del paciente; por defecto el último año.</summary>
    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<HistorialDto>>> Listar([FromQuery] int pacienteId, [FromQuery] DateOnly? desde,
        [FromQuery] DateOnly? hasta) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(pacienteId, desde, hasta, Sesion.RolId)));

    /// <summary>IMP-03: expediente completo por rango de fechas (sin rango máximo; por defecto el último año).</summary>
    [HttpPost("impresion")]
    [Permiso(P, Acciones.Imprimir)]
    public async Task<ActionResult<ApiResponse<JsonElement>>> Imprimir([FromQuery] int pacienteId, [FromQuery] DateOnly? desde,
        [FromQuery] DateOnly? hasta) =>
        Ok(ApiResponse.Ok(await servicio.ImprimirExpedienteAsync(pacienteId, desde, hasta, UsuarioId, Ip)));

    /// <summary>
    /// Borra físicamente el historial clínico del paciente (excepción a "nada se borra"). Permiso
    /// CLI-05 · ELIMINAR, verificado sin caché. Los datos del paciente y sus citas se conservan.
    /// </summary>
    [HttpPost("eliminar")]
    [Permiso(P, Acciones.Eliminar)]
    public async Task<ActionResult<ApiResponse<HistorialEliminadoDto>>> Eliminar([FromBody] HistorialEliminarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EliminarAsync(request, UsuarioId, Ip), "Historial clínico eliminado."));
}
