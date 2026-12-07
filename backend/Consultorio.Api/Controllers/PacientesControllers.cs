using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Consultorio.Api.Controllers;

// PAC-01 y PAC-02. Los pacientes no se desactivan (F4A-5). En la agenda, reprogramar, cancelar y
// marcar atendida usan EDITAR (PAC-02 no tiene ANULAR).

/// <summary>PAC-01 Pacientes.</summary>
[Route("api/pac/pacientes")]
public sealed class PacientesController(IPacientesService servicio) : ConsultorioControllerBase
{
    private const string P = "PAC-01";

    /// <summary>Búsqueda rápida sin tildes: nombre (cada palabra), identificación o teléfono.</summary>
    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<PacienteDto>>>> Listar([FromQuery] string? texto) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(texto)));

    [HttpGet("{id:int}")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<PacienteDto>>> Obtener(int id) =>
        Ok(ApiResponse.Ok(await servicio.ObtenerAsync(id)));

    /// <summary>409 (confirmación DUPLICADO) si ya hay un paciente con los mismos nombres, apellidos y fecha.</summary>
    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<PacienteDto>>> Crear([FromBody] PacienteGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearAsync(request, UsuarioId, Ip), "Paciente creado."));

    [HttpPut("{id:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<PacienteDto>>> Editar(int id, [FromBody] PacienteGuardarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.EditarAsync(id, request, UsuarioId, Ip), "Paciente actualizado."));
}

/// <summary>PAC-02 Agenda.</summary>
[Route("api/pac/citas")]
public sealed class CitasController(IAgendaService servicio, IPacientesService pacientes) : ConsultorioControllerBase
{
    private const string P = "PAC-02";

    /// <summary>Tope de la búsqueda de pacientes desde la agenda.</summary>
    public const int LimitePacientes = 20;

    /// <summary>Médicos activos, horario, duración, días de atención y médico del usuario.</summary>
    [HttpGet("opciones")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<AgendaOpcionesDto>>> Opciones() =>
        Ok(ApiResponse.Ok(await servicio.OpcionesAsync(UsuarioId)));

    /// <summary>Buscar el paciente de una cita (sin exigir PAC-01).</summary>
    [HttpGet("pacientes")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<PacienteDto>>>> BuscarPacientes([FromQuery] string? texto) =>
        Ok(ApiResponse.Ok(await pacientes.ListarAsync(texto, LimitePacientes)));

    /// <summary>Citas que empiezan entre desde y hasta (incluidas, máximo 31 días).</summary>
    [HttpGet]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<ListadoConTope<CitaDto>>>> Listar([FromQuery] DateOnly? desde,
        [FromQuery] DateOnly? hasta, [FromQuery] int? medicoId, [FromQuery] int? pacienteId, [FromQuery] string? estado) =>
        Ok(ApiResponse.Ok(await servicio.ListarAsync(desde, hasta, medicoId, pacienteId, estado)));

    [HttpGet("{id:int}")]
    [Permiso(P, Acciones.Ver)]
    public async Task<ActionResult<ApiResponse<CitaDto>>> Obtener(int id) =>
        Ok(ApiResponse.Ok(await servicio.ObtenerAsync(id)));

    [HttpPost]
    [Permiso(P, Acciones.Crear)]
    public async Task<ActionResult<ApiResponse<CitaDto>>> Crear([FromBody] CitaCrearRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CrearAsync(request, UsuarioId, Ip), "Cita agendada."));

    /// <summary>Reprogramar (médico, fecha, hora, duración) o cambiar el motivo.</summary>
    [HttpPut("{id:int}")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<CitaDto>>> Reprogramar(int id, [FromBody] CitaReprogramarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.ReprogramarAsync(id, request, UsuarioId, Ip), "Cita actualizada."));

    [HttpPost("{id:int}/cancelar")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<CitaDto>>> Cancelar(int id, [FromBody] CitaCancelarRequest request) =>
        Ok(ApiResponse.Ok(await servicio.CancelarAsync(id, request, UsuarioId, Ip), "Cita cancelada."));

    [HttpPost("{id:int}/atender")]
    [Permiso(P, Acciones.Editar)]
    public async Task<ActionResult<ApiResponse<CitaDto>>> Atender(int id) =>
        Ok(ApiResponse.Ok(await servicio.AtenderAsync(id, UsuarioId, Ip), "Cita marcada como atendida."));
}
