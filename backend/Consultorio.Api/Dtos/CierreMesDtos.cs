using System.ComponentModel.DataAnnotations;

namespace Consultorio.Api.Dtos;

// ---------- CFG-05 Cierre de mes (Fase 9C) ----------
// Las reglas las hace cumplir la base (cfg.fn_mes_cerrar, cfg.fn_mes_reabrir); el estado y la foto se devuelven tal
// como los arma la base (JSON).

/// <summary>El mes que se cierra: debe ser el siguiente por cerrar y ya terminado (lo valida la base).</summary>
public sealed class CierreMesRequest
{
    [Range(2000, 2100, ErrorMessage = "El año debe estar entre 2000 y 2100.")]
    public int Anio { get; init; }

    [Range(1, 12, ErrorMessage = "El mes debe estar entre 1 y 12.")]
    public int Mes { get; init; }
}

/// <summary>Reabrir el último mes cerrado, con motivo.</summary>
public sealed class ReaperturaMesRequest
{
    [Range(2000, 2100, ErrorMessage = "El año debe estar entre 2000 y 2100.")]
    public int Anio { get; init; }

    [Range(1, 12, ErrorMessage = "El mes debe estar entre 1 y 12.")]
    public int Mes { get; init; }

    [Required(ErrorMessage = "El motivo de la reapertura es obligatorio.")]
    [StringLength(500, ErrorMessage = "El motivo admite hasta 500 caracteres.")]
    public string Motivo { get; init; } = "";
}

/// <summary>Una acción del historial: CIERRE (con foto) o REAPERTURA (con motivo).</summary>
public sealed class CierreMesHistorialDto
{
    public int CierreMesHistorialId { get; init; }
    public int Anio { get; init; }
    public int Mes { get; init; }
    public string Accion { get; init; } = "";
    public int Version { get; init; }
    public DateTime Fecha { get; init; }
    public string Usuario { get; init; } = "";
    public string? Motivo { get; init; }
}
