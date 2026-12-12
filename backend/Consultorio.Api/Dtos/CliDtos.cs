using System.ComponentModel.DataAnnotations;

namespace Consultorio.Api.Dtos;

// ---------- CLI-01 Antecedentes ----------

public sealed class AntecedenteDto
{
    public int AntecedenteId { get; init; }
    public int PacienteId { get; init; }
    /// <summary>ALERGIA, CRONICA, CIRUGIA o MEDICAMENTO.</summary>
    public string Tipo { get; init; } = "";
    public string Descripcion { get; init; } = "";
    public string? Notas { get; init; }
    public bool Vigente { get; init; }
    public DateTime FechaCreacion { get; init; }
    public DateTime? FechaModificacion { get; init; }
}

public sealed class AntecedenteCrearRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Indique el paciente.")]
    public int PacienteId { get; init; }

    [Required(ErrorMessage = "El tipo de antecedente es obligatorio.")]
    public string Tipo { get; init; } = "";

    [Required(ErrorMessage = "La descripción es obligatoria.")]
    [StringLength(300, ErrorMessage = "La descripción no puede tener más de 300 caracteres.")]
    public string Descripcion { get; init; } = "";

    [StringLength(500, ErrorMessage = "Las notas no pueden tener más de 500 caracteres.")]
    public string? Notas { get; init; }
}

public sealed class AntecedenteEditarRequest
{
    [Required(ErrorMessage = "El tipo de antecedente es obligatorio.")]
    public string Tipo { get; init; } = "";

    [Required(ErrorMessage = "La descripción es obligatoria.")]
    [StringLength(300, ErrorMessage = "La descripción no puede tener más de 300 caracteres.")]
    public string Descripcion { get; init; } = "";

    [StringLength(500, ErrorMessage = "Las notas no pueden tener más de 500 caracteres.")]
    public string? Notas { get; init; }

    public bool Vigente { get; init; } = true;
}

// ---------- CLI-02 Atención ----------

/// <summary>
/// Signos vitales, todos opcionales. Van como decimales para que la base valide rangos y decimales
/// con un solo criterio (cli.signo_vital, F4B-2).
/// </summary>
public sealed class SignosVitalesDto
{
    public decimal? PresionSistolica { get; init; }
    public decimal? PresionDiastolica { get; init; }
    public decimal? FrecuenciaCardiaca { get; init; }
    public decimal? FrecuenciaRespiratoria { get; init; }
    public decimal? Temperatura { get; init; }
    public decimal? Peso { get; init; }
    public decimal? Talla { get; init; }
    public decimal? SaturacionO2 { get; init; }
    public decimal? GlucosaCapilar { get; init; }
    /// <summary>Solo de salida: lo calcula la base con peso y talla.</summary>
    public decimal? Imc { get; init; }
}

/// <summary>Rango de captura de un signo vital (cli.signo_vital). Codigo en camelCase, como en <see cref="SignosVitalesDto"/>.</summary>
public sealed class SignoVitalRangoDto
{
    public string Codigo { get; init; } = "";
    public string Nombre { get; init; } = "";
    public string Unidad { get; init; } = "";
    public decimal Minimo { get; init; }
    public decimal Maximo { get; init; }
    public int Decimales { get; init; }
}

public sealed class AtencionOpcionesDto
{
    /// <summary>Médicos activos.</summary>
    public IReadOnlyList<MedicoAgendaDto> Medicos { get; init; } = [];
    /// <summary>Médico ligado al usuario: la atención queda a su nombre.</summary>
    public int? MedicoIdUsuario { get; init; }
    public bool EsAdministrador { get; init; }
    public IReadOnlyList<SignoVitalRangoDto> Signos { get; init; } = [];
}

public sealed class AtencionDto
{
    public int AtencionId { get; init; }
    public int PacienteId { get; init; }
    public string PacienteNombre { get; init; } = "";
    public int MedicoId { get; init; }
    public string MedicoNombre { get; init; } = "";
    public int? CitaId { get; init; }
    public DateTime Fecha { get; init; }
    public string Motivo { get; init; } = "";
    public SignosVitalesDto Signos { get; init; } = new();
    public string? Examen { get; init; }
    public string? Diagnostico { get; init; }
    public string? Tratamiento { get; init; }
    /// <summary>Es de hoy y el usuario es su médico o el administrador.</summary>
    public bool PuedeEditar { get; init; }
}

public sealed class AtencionCrearRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Indique el paciente.")]
    public int PacienteId { get; init; }

    /// <summary>Obligatorio salvo que el usuario esté ligado a un médico.</summary>
    public int? MedicoId { get; init; }

    /// <summary>Si la atención viene de una cita programada.</summary>
    public int? CitaId { get; init; }

    [Required(ErrorMessage = "El motivo de la consulta es obligatorio.")]
    [StringLength(1000, ErrorMessage = "El motivo no puede tener más de 1000 caracteres.")]
    public string Motivo { get; init; } = "";

    public SignosVitalesDto? Signos { get; init; }

    [StringLength(4000, ErrorMessage = "El examen no puede tener más de 4000 caracteres.")]
    public string? Examen { get; init; }

    [StringLength(1000, ErrorMessage = "El diagnóstico no puede tener más de 1000 caracteres.")]
    public string? Diagnostico { get; init; }

    [StringLength(4000, ErrorMessage = "El tratamiento no puede tener más de 4000 caracteres.")]
    public string? Tratamiento { get; init; }
}

public sealed class AtencionEditarRequest
{
    [Required(ErrorMessage = "El motivo de la consulta es obligatorio.")]
    [StringLength(1000, ErrorMessage = "El motivo no puede tener más de 1000 caracteres.")]
    public string Motivo { get; init; } = "";

    public SignosVitalesDto? Signos { get; init; }

    [StringLength(4000, ErrorMessage = "El examen no puede tener más de 4000 caracteres.")]
    public string? Examen { get; init; }

    [StringLength(1000, ErrorMessage = "El diagnóstico no puede tener más de 1000 caracteres.")]
    public string? Diagnostico { get; init; }

    [StringLength(4000, ErrorMessage = "El tratamiento no puede tener más de 4000 caracteres.")]
    public string? Tratamiento { get; init; }
}

// ---------- CLI-03 Recetas ----------

public sealed class RecetaLineaDto
{
    public int Orden { get; init; }
    public int? ArticuloId { get; init; }
    public string Medicamento { get; init; } = "";
    public string? Presentacion { get; init; }
    public string Indicaciones { get; init; } = "";
    public string? Duracion { get; init; }
    public int? Cantidad { get; init; }
}

public sealed class RecetaDto
{
    public int RecetaId { get; init; }
    public long Numero { get; init; }
    public int AtencionId { get; init; }
    public int PacienteId { get; init; }
    public int MedicoId { get; init; }
    public string MedicoNombre { get; init; } = "";
    public DateTime Fecha { get; init; }
    /// <summary>VIGENTE o ANULADA.</summary>
    public string Estado { get; init; } = "";
    public string? MotivoAnulacion { get; init; }
    public DateTime? FechaAnulacion { get; init; }
    public IReadOnlyList<RecetaLineaDto> Lineas { get; init; } = [];
}

public sealed class RecetaLineaRequest
{
    /// <summary>Con artículo, la base copia su nombre y presentación (F4B-3).</summary>
    public int? ArticuloId { get; init; }

    [StringLength(200, ErrorMessage = "El medicamento no puede tener más de 200 caracteres.")]
    public string? Medicamento { get; init; }

    [StringLength(100, ErrorMessage = "La presentación no puede tener más de 100 caracteres.")]
    public string? Presentacion { get; init; }

    [StringLength(500, ErrorMessage = "Las indicaciones no pueden tener más de 500 caracteres.")]
    public string? Indicaciones { get; init; }

    [StringLength(100, ErrorMessage = "La duración no puede tener más de 100 caracteres.")]
    public string? Duracion { get; init; }

    public int? Cantidad { get; init; }
}

public sealed class RecetaCrearRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Indique la atención.")]
    public int AtencionId { get; init; }

    [Required(ErrorMessage = "La receta debe tener al menos un medicamento.")]
    public IReadOnlyList<RecetaLineaRequest> Lineas { get; init; } = [];
}

/// <summary>Artículo para tomar en una línea de receta (sin precios ni costos).</summary>
public sealed class ArticuloRecetaDto
{
    public int ArticuloId { get; init; }
    public string Nombre { get; init; } = "";
    public string? Presentacion { get; init; }
}

/// <summary>Anulación con motivo (recetas y adjuntos).</summary>
public sealed class AnularRequest
{
    [Required(ErrorMessage = "El motivo de la anulación es obligatorio.")]
    [StringLength(500, ErrorMessage = "El motivo no puede tener más de 500 caracteres.")]
    public string Motivo { get; init; } = "";
}

// ---------- CLI-04 Adjuntos ----------

public sealed class AdjuntoDto
{
    public int AdjuntoId { get; init; }
    public int PacienteId { get; init; }
    public int? AtencionId { get; init; }
    public DateTime? AtencionFecha { get; init; }
    public string NombreArchivo { get; init; } = "";
    public string TipoMime { get; init; } = "";
    public int TamanoBytes { get; init; }
    public string? Descripcion { get; init; }
    /// <summary>VIGENTE o ANULADO.</summary>
    public string Estado { get; init; } = "";
    public string? MotivoAnulacion { get; init; }
    public DateTime? FechaAnulacion { get; init; }
    public DateTime FechaCreacion { get; init; }
}

// ---------- CLI-05 Historial ----------

public sealed class HistorialItemDto
{
    public DateTime Fecha { get; init; }
    /// <summary>
    /// ATENCION, RECETA, NOTA (referencia = la atención), CONSTANCIA, FACTURA, RECIBO o CONSUMO (insumos de EGR-02,
    /// con EGR-02 · VER).
    /// </summary>
    public string Tipo { get; init; } = "";
    public int ReferenciaId { get; init; }
    public string Titulo { get; init; } = "";
    public string? Detalle { get; init; }
    public string? MedicoNombre { get; init; }
    public string? Estado { get; init; }
    /// <summary>Total del documento (FACTURA y RECIBO) o valor al costo del consumo (CONSUMO).</summary>
    public decimal? Monto { get; init; }
    /// <summary>Sucursal del documento o del consumo (FACTURA, RECIBO y CONSUMO).</summary>
    public string? Sucursal { get; init; }
}

/// <summary>CLI-05 · ELIMINAR. El nombre completo escrito confirma la operación.</summary>
public sealed class HistorialEliminarRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Indique el paciente.")]
    public int PacienteId { get; init; }

    [Required(ErrorMessage = "El motivo de la eliminación es obligatorio.")]
    [StringLength(500, ErrorMessage = "El motivo no puede tener más de 500 caracteres.")]
    public string Motivo { get; init; } = "";

    [Required(ErrorMessage = "Escriba el nombre completo del paciente para confirmar.")]
    [StringLength(250)]
    public string NombreConfirmacion { get; init; } = "";
}

/// <summary>Cuántos registros se borraron de cada tipo, y cuántos archivos no se pudieron quitar del almacén.</summary>
public sealed class HistorialEliminadoDto
{
    public int Antecedentes { get; init; }
    public int Atenciones { get; init; }
    public int Recetas { get; init; }
    public int LineasReceta { get; init; }
    public int Notas { get; init; }
    public int Constancias { get; init; }
    public int Adjuntos { get; init; }
    public int ArchivosNoBorrados { get; init; }
}

public sealed class HistorialDto
{
    public DateOnly Desde { get; init; }
    public DateOnly Hasta { get; init; }
    public ListadoConTope<HistorialItemDto> Eventos { get; init; } = new();
}

// ---------- CLI-02 Notas aclaratorias, constancias e incapacidades (Fase 9A) ----------

/// <summary>
/// Qué puede hacer el usuario sobre una atención (cli.fn_atencion_acciones). La pantalla también exige el
/// permiso: nota con CLI-02 · EDITAR, constancia e incapacidad con CLI-02 · CREAR.
/// </summary>
public sealed class AtencionAccionesDto
{
    public int AtencionId { get; init; }
    /// <summary>Atención de un día anterior y el usuario es su médico o el administrador.</summary>
    public bool PuedeNota { get; init; }
    /// <summary>El usuario está ligado a un médico activo.</summary>
    public bool PuedeConstancia { get; init; }
    /// <summary>Médico ligado y activo, el mismo de la atención, y atención de hoy o de los 7 días anteriores.</summary>
    public bool PuedeIncapacidad { get; init; }
    /// <summary>Rango de la fecha de inicio de la incapacidad: de la fecha de la atención a 7 días después.</summary>
    public DateOnly InicioMinimo { get; init; }
    public DateOnly InicioMaximo { get; init; }
}

public sealed class NotaAclaratoriaDto
{
    public int NotaAclaratoriaId { get; init; }
    public int AtencionId { get; init; }
    public string Texto { get; init; } = "";
    public DateTime Fecha { get; init; }
    /// <summary>El médico del autor, o el nombre del usuario si no está ligado (administrador).</summary>
    public string Autor { get; init; } = "";
}

public sealed class NotaAclaratoriaCrearRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Indique la atención.")]
    public int AtencionId { get; init; }

    [Required(ErrorMessage = "Escriba la nota aclaratoria.")]
    [StringLength(2000, ErrorMessage = "La nota no puede tener más de 2000 caracteres.")]
    public string Texto { get; init; } = "";
}

public sealed class ConstanciaDto
{
    public int ConstanciaId { get; init; }
    public long Numero { get; init; }
    /// <summary>CONSTANCIA o INCAPACIDAD.</summary>
    public string Tipo { get; init; } = "";
    public int AtencionId { get; init; }
    public DateTime AtencionFecha { get; init; }
    public int PacienteId { get; init; }
    public int MedicoId { get; init; }
    public string MedicoNombre { get; init; } = "";
    public DateTime Fecha { get; init; }
    public string? Texto { get; init; }
    public int? DiasReposo { get; init; }
    public DateOnly? FechaInicio { get; init; }
    public DateOnly? FechaFin { get; init; }
    /// <summary>VIGENTE o ANULADA.</summary>
    public string Estado { get; init; } = "";
    public string? MotivoAnulacion { get; init; }
    public DateTime? FechaAnulacion { get; init; }
    /// <summary>Vigente y el usuario la emitió o es administrador.</summary>
    public bool PuedeAnular { get; init; }
}

/// <summary>
/// El médico es siempre el del usuario (no se envía). CONSTANCIA: texto obligatorio. INCAPACIDAD: días de 1 a 90,
/// inicio opcional (por omisión la fecha de la atención) y texto opcional.
/// </summary>
public sealed class ConstanciaCrearRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Indique la atención.")]
    public int AtencionId { get; init; }

    [Required(ErrorMessage = "Indique si es constancia o incapacidad.")]
    [StringLength(12)]
    public string Tipo { get; init; } = "";

    [StringLength(2000, ErrorMessage = "El texto no puede tener más de 2000 caracteres.")]
    public string? Texto { get; init; }

    public int? DiasReposo { get; init; }

    public DateOnly? FechaInicio { get; init; }
}
