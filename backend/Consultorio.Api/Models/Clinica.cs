namespace Consultorio.Api.Models;

/// <summary>Fila de cli.fn_atencion_listar.</summary>
public sealed class AtencionFila
{
    public int AtencionId { get; init; }
    public int PacienteId { get; init; }
    public string PacienteNombre { get; init; } = "";
    public int MedicoId { get; init; }
    public string MedicoNombre { get; init; } = "";
    public int? CitaId { get; init; }
    public DateTime Fecha { get; init; }
    public string Motivo { get; init; } = "";
    public int? PresionSistolica { get; init; }
    public int? PresionDiastolica { get; init; }
    public int? FrecuenciaCardiaca { get; init; }
    public int? FrecuenciaRespiratoria { get; init; }
    public decimal? Temperatura { get; init; }
    public decimal? Peso { get; init; }
    public decimal? Talla { get; init; }
    public decimal? Imc { get; init; }
    public int? SaturacionO2 { get; init; }
    public int? GlucosaCapilar { get; init; }
    public string? Examen { get; init; }
    public string? Diagnostico { get; init; }
    public string? Tratamiento { get; init; }
    public bool PuedeEditar { get; init; }
    public long TotalFilas { get; init; }
}

/// <summary>Fila de cli.signo_vital.</summary>
public sealed class SignoVitalFila
{
    public string Codigo { get; init; } = "";
    public string Nombre { get; init; } = "";
    public string Unidad { get; init; } = "";
    public decimal Minimo { get; init; }
    public decimal Maximo { get; init; }
    public short Decimales { get; init; }
}

/// <summary>Fila de cli.fn_receta_listar (las líneas vienen en JSON).</summary>
public sealed class RecetaFila
{
    public int RecetaId { get; init; }
    public long Numero { get; init; }
    public int AtencionId { get; init; }
    public int PacienteId { get; init; }
    public int MedicoId { get; init; }
    public string MedicoNombre { get; init; } = "";
    public DateTime Fecha { get; init; }
    public string Estado { get; init; } = "";
    public string? MotivoAnulacion { get; init; }
    public DateTime? FechaAnulacion { get; init; }
    public string Lineas { get; init; } = "[]";
    public long TotalFilas { get; init; }
}

/// <summary>Fila de cli.fn_adjunto_listar.</summary>
public sealed class AdjuntoFila
{
    public int AdjuntoId { get; init; }
    public int PacienteId { get; init; }
    public int? AtencionId { get; init; }
    public DateTime? AtencionFecha { get; init; }
    public string NombreArchivo { get; init; } = "";
    public string TipoMime { get; init; } = "";
    public int TamanoBytes { get; init; }
    public string? Descripcion { get; init; }
    public string Estado { get; init; } = "";
    public string? MotivoAnulacion { get; init; }
    public DateTime? FechaAnulacion { get; init; }
    public DateTime FechaCreacion { get; init; }
    public long TotalFilas { get; init; }
}

/// <summary>Resultado de cli.fn_adjunto_descargar.</summary>
public sealed class AdjuntoDescarga
{
    public string Clave { get; init; } = "";
    public string NombreArchivo { get; init; } = "";
    public string TipoMime { get; init; } = "";
    public int TamanoBytes { get; init; }
}

/// <summary>Fila de cli.fn_historial_listar.</summary>
public sealed class HistorialFila
{
    public DateTime Fecha { get; init; }
    public string Tipo { get; init; } = "";
    public int ReferenciaId { get; init; }
    public string Titulo { get; init; } = "";
    public string? Detalle { get; init; }
    public string? MedicoNombre { get; init; }
    public string? Estado { get; init; }
    public decimal? Monto { get; init; }
    public string? Sucursal { get; init; }
    public long TotalFilas { get; init; }
}

/// <summary>Fila de cli.fn_atencion_acciones.</summary>
public sealed class AtencionAccionesFila
{
    public int AtencionId { get; init; }
    public bool PuedeNota { get; init; }
    public bool PuedeConstancia { get; init; }
    public bool PuedeIncapacidad { get; init; }
    public DateTime InicioMinimo { get; init; }
    public DateTime InicioMaximo { get; init; }
}

/// <summary>Fila de cli.fn_constancia_listar.</summary>
public sealed class ConstanciaFila
{
    public int ConstanciaId { get; init; }
    public long Numero { get; init; }
    public string Tipo { get; init; } = "";
    public int AtencionId { get; init; }
    public DateTime AtencionFecha { get; init; }
    public int PacienteId { get; init; }
    public int MedicoId { get; init; }
    public string MedicoNombre { get; init; } = "";
    public DateTime Fecha { get; init; }
    public string? Texto { get; init; }
    public short? DiasReposo { get; init; }
    public DateTime? FechaInicio { get; init; }
    public DateTime? FechaFin { get; init; }
    public string Estado { get; init; } = "";
    public string? MotivoAnulacion { get; init; }
    public DateTime? FechaAnulacion { get; init; }
    public bool PuedeAnular { get; init; }
    public long TotalFilas { get; init; }
}
