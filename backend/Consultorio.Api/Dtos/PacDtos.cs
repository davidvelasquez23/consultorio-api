using System.ComponentModel.DataAnnotations;

namespace Consultorio.Api.Dtos;

// ---------- PAC-01 Pacientes ----------

public sealed class PacienteDto
{
    public int PacienteId { get; init; }
    /// <summary>IDENTIDAD, PASAPORTE o null.</summary>
    public string? TipoIdentificacion { get; init; }
    /// <summary>Como se guarda: identidad sin guiones; pasaporte en mayúsculas.</summary>
    public string? NumeroIdentificacion { get; init; }
    /// <summary>Para mostrar: identidad 0801-1990-12345.</summary>
    public string? Identificacion { get; init; }
    public string Nombres { get; init; } = "";
    public string Apellidos { get; init; } = "";
    public DateOnly FechaNacimiento { get; init; }
    public string Sexo { get; init; } = "";
    public string? TipoSangre { get; init; }
    public string? Telefono { get; init; }
    public string? Correo { get; init; }
    public string? Direccion { get; init; }
    public string? ContactoEmergenciaNombre { get; init; }
    public string? ContactoEmergenciaTelefono { get; init; }
    public string? Rtn { get; init; }
    /// <summary>Fase 9D: un paciente inactivo no recibe citas, atenciones, documentos ni consumos.</summary>
    public bool Activo { get; init; }
    /// <summary>Último cambio de estado (desactivar o reactivar): fecha, usuario y motivo.</summary>
    public DateTime? FechaEstado { get; init; }
    public string? UsuarioEstado { get; init; }
    public string? MotivoEstado { get; init; }
}

/// <summary>Desactivar o reactivar un paciente (PAC-01 · EDITAR), con motivo obligatorio.</summary>
public sealed class PacienteEstadoRequest
{
    public bool Activo { get; init; }

    [Required(ErrorMessage = "El motivo es obligatorio.")]
    [StringLength(500, ErrorMessage = "El motivo admite hasta 500 caracteres.")]
    public string Motivo { get; init; } = "";
}

public sealed class PacienteGuardarRequest
{
    [RegularExpression("^(IDENTIDAD|PASAPORTE)$", ErrorMessage = "El tipo de identificación debe ser IDENTIDAD o PASAPORTE.")]
    public string? TipoIdentificacion { get; init; }

    [StringLength(30, ErrorMessage = "El número de identificación no puede tener más de 30 caracteres.")]
    public string? NumeroIdentificacion { get; init; }

    [Required(ErrorMessage = "Los nombres son obligatorios.")]
    [StringLength(100, ErrorMessage = "Los nombres no pueden tener más de 100 caracteres.")]
    public string Nombres { get; init; } = "";

    [Required(ErrorMessage = "Los apellidos son obligatorios.")]
    [StringLength(100, ErrorMessage = "Los apellidos no pueden tener más de 100 caracteres.")]
    public string Apellidos { get; init; } = "";

    [Required(ErrorMessage = "La fecha de nacimiento es obligatoria.")]
    public DateOnly? FechaNacimiento { get; init; }

    [Required(ErrorMessage = "El sexo es obligatorio.")]
    [RegularExpression("^[FM]$", ErrorMessage = "El sexo debe ser F o M.")]
    public string Sexo { get; init; } = "";

    [RegularExpression("^(A|B|AB|O)[+-]$", ErrorMessage = "El tipo de sangre debe ser A+, A-, B+, B-, AB+, AB-, O+ u O-.")]
    public string? TipoSangre { get; init; }

    [StringLength(50, ErrorMessage = "El teléfono no puede tener más de 50 caracteres.")]
    public string? Telefono { get; init; }

    [StringLength(150, ErrorMessage = "El correo no puede tener más de 150 caracteres.")]
    [EmailAddress(ErrorMessage = "El correo no tiene un formato válido.")]
    public string? Correo { get; init; }

    [StringLength(300, ErrorMessage = "La dirección no puede tener más de 300 caracteres.")]
    public string? Direccion { get; init; }

    [StringLength(150, ErrorMessage = "El nombre del contacto de emergencia no puede tener más de 150 caracteres.")]
    public string? ContactoEmergenciaNombre { get; init; }

    [StringLength(50, ErrorMessage = "El teléfono del contacto de emergencia no puede tener más de 50 caracteres.")]
    public string? ContactoEmergenciaTelefono { get; init; }

    [RegularExpression("^[0-9]{14}$", ErrorMessage = "El RTN debe tener 14 dígitos, sin guiones.")]
    public string? Rtn { get; init; }

    /// <summary>true: guardar aunque exista un paciente con los mismos nombres, apellidos y fecha (F4A-2).</summary>
    public bool ConfirmarDuplicado { get; init; }
}

// ---------- PAC-02 Agenda ----------

public sealed class CitaDto
{
    public int CitaId { get; init; }
    public int PacienteId { get; init; }
    public string PacienteNombre { get; init; } = "";
    public string? PacienteIdentificacion { get; init; }
    public string? PacienteTelefono { get; init; }
    public int MedicoId { get; init; }
    public string MedicoNombre { get; init; } = "";
    /// <summary>Hora de Honduras, sin zona: 2026-12-07T09:00:00.</summary>
    public DateTime Inicio { get; init; }
    public DateTime Fin { get; init; }
    public int DuracionMinutos { get; init; }
    public string? Motivo { get; init; }
    /// <summary>PROGRAMADA, ATENDIDA o CANCELADA.</summary>
    public string Estado { get; init; } = "";
    public string? MotivoCancelacion { get; init; }
    /// <summary>Sucursal de la cita (Fase 4C). La agenda muestra la de la sesión.</summary>
    public int SucursalId { get; init; }
    public string Sucursal { get; init; } = "";
}

public sealed class CitaCrearRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Elija el paciente.")]
    public int PacienteId { get; init; }

    [Range(1, int.MaxValue, ErrorMessage = "Elija el médico.")]
    public int MedicoId { get; init; }

    /// <summary>Hora de Honduras, sin zona.</summary>
    [Required(ErrorMessage = "La fecha y la hora de la cita son obligatorias.")]
    public DateTime? Inicio { get; init; }

    [Range(5, 240, ErrorMessage = "La duración de la cita debe estar entre 5 y 240 minutos.")]
    public int DuracionMinutos { get; init; }

    [StringLength(300, ErrorMessage = "El motivo no puede tener más de 300 caracteres.")]
    public string? Motivo { get; init; }
}

public sealed class CitaReprogramarRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Elija el médico.")]
    public int MedicoId { get; init; }

    [Required(ErrorMessage = "La fecha y la hora de la cita son obligatorias.")]
    public DateTime? Inicio { get; init; }

    [Range(5, 240, ErrorMessage = "La duración de la cita debe estar entre 5 y 240 minutos.")]
    public int DuracionMinutos { get; init; }

    [StringLength(300, ErrorMessage = "El motivo no puede tener más de 300 caracteres.")]
    public string? Motivo { get; init; }
}

public sealed class CitaCancelarRequest
{
    [Required(ErrorMessage = "El motivo de la cancelación es obligatorio.")]
    [StringLength(300, ErrorMessage = "El motivo no puede tener más de 300 caracteres.")]
    public string Motivo { get; init; } = "";
}

public sealed class MedicoAgendaDto
{
    public int MedicoId { get; init; }
    public string Nombre { get; init; } = "";
    public string? Especialidad { get; init; }
}

/// <summary>Lo que necesita la agenda: médicos activos, horario, duración, días y el médico del usuario.</summary>
public sealed class AgendaOpcionesDto
{
    public IReadOnlyList<MedicoAgendaDto> Medicos { get; init; } = [];
    /// <summary>HH:MM</summary>
    public string HoraInicio { get; init; } = "";
    public string HoraFin { get; init; } = "";
    public int DuracionMinutos { get; init; }
    /// <summary>Días en que se atiende: LU, MA, MI, JU, VI, SA, DO.</summary>
    public IReadOnlyList<string> Dias { get; init; } = [];
    /// <summary>Médico ligado al usuario de la sesión, si hay (la agenda abre en ese médico).</summary>
    public int? MedicoIdUsuario { get; init; }
}
