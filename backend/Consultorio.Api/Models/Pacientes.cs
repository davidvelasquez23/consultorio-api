namespace Consultorio.Api.Models;

/// <summary>Fila de pac.fn_paciente_buscar (V050; antes pac.fn_paciente_listar).</summary>
public sealed class PacienteFila
{
    public int PacienteId { get; init; }
    public string? TipoIdentificacion { get; init; }
    public string? NumeroIdentificacion { get; init; }
    public string? Identificacion { get; init; }
    public string Nombres { get; init; } = "";
    public string Apellidos { get; init; } = "";
    public DateTime FechaNacimiento { get; init; }
    public string Sexo { get; init; } = "";
    public string? TipoSangre { get; init; }
    public string? Telefono { get; init; }
    public string? Correo { get; init; }
    public string? Direccion { get; init; }
    public string? ContactoEmergenciaNombre { get; init; }
    public string? ContactoEmergenciaTelefono { get; init; }
    public string? Rtn { get; init; }
    public bool Activo { get; init; }
    public DateTime? FechaEstado { get; init; }
    public string? UsuarioEstado { get; init; }
    public string? MotivoEstado { get; init; }
    public long TotalFilas { get; init; }
}

/// <summary>Fila de pac.fn_cita_listar.</summary>
public sealed class CitaFila
{
    public int CitaId { get; init; }
    public int PacienteId { get; init; }
    public string PacienteNombre { get; init; } = "";
    public string? PacienteIdentificacion { get; init; }
    public string? PacienteTelefono { get; init; }
    public int MedicoId { get; init; }
    public string MedicoNombre { get; init; } = "";
    public DateTime Inicio { get; init; }
    public DateTime Fin { get; init; }
    public string? Motivo { get; init; }
    public string Estado { get; init; } = "";
    public string? MotivoCancelacion { get; init; }
    public int SucursalId { get; init; }
    public string SucursalNombre { get; init; } = "";
    public long TotalFilas { get; init; }
}
