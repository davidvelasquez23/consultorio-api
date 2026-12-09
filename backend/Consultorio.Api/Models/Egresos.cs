namespace Consultorio.Api.Models;

/// <summary>Fila de egr.fn_egreso_listar (EGR-01: los cuatro orígenes).</summary>
public sealed class EgresoFila
{
    public int EgresoId { get; init; }
    public string Origen { get; init; } = "";
    public int? OrigenId { get; init; }
    public string? OrigenReferencia { get; init; }
    public int CategoriaGastoId { get; init; }
    public string CategoriaNombre { get; init; } = "";
    public DateTime Fecha { get; init; }
    public int? ProveedorId { get; init; }
    public string? ProveedorNombre { get; init; }
    public string? NumeroDocumento { get; init; }
    public string Descripcion { get; init; } = "";
    public decimal Monto { get; init; }
    public string Estado { get; init; } = "";
    public string? MotivoAnulacion { get; init; }
    public DateTime? FechaAnulacion { get; init; }
    public string? UsuarioAnulacion { get; init; }
    public string UsuarioNombre { get; init; } = "";
    public DateTime FechaCreacion { get; init; }
    public DateTime? FechaModificacion { get; init; }
    public string? UsuarioModificacion { get; init; }
    public int? ComprobanteId { get; init; }
    public string? ComprobanteNombre { get; init; }
    public string? ComprobanteTipo { get; init; }
    public long Comprobantes { get; init; }
    public bool MesCerrado { get; init; }
    public bool EditableFechaMonto { get; init; }
    public long TotalFilas { get; init; }
}

/// <summary>Fila de egr.fn_gasto_comprobantes.</summary>
public sealed class ComprobanteFila
{
    public int EgresoComprobanteId { get; init; }
    public string NombreArchivo { get; init; } = "";
    public string TipoMime { get; init; } = "";
    public int TamanoBytes { get; init; }
    public bool Vigente { get; init; }
    public DateTime FechaCreacion { get; init; }
    public string UsuarioNombre { get; init; } = "";
    public DateTime? FechaReemplazo { get; init; }
    public string? UsuarioReemplazo { get; init; }
}

/// <summary>Fila de egr.fn_gasto_comprobante_abrir.</summary>
public sealed class ComprobanteAbiertoFila
{
    public string Clave { get; init; } = "";
    public string NombreArchivo { get; init; } = "";
    public string TipoMime { get; init; } = "";
}

/// <summary>Fila de egr.fn_consumo_listar (EGR-02).</summary>
public sealed class ConsumoFila
{
    public int ConsumoId { get; init; }
    public DateTime Fecha { get; init; }
    public int? PacienteId { get; init; }
    public string? PacienteNombre { get; init; }
    public int? AtencionId { get; init; }
    public DateTime? AtencionFecha { get; init; }
    public string? Observacion { get; init; }
    public decimal Total { get; init; }
    public string Estado { get; init; } = "";
    public long Lineas { get; init; }
    public long Unidades { get; init; }
    public string? MotivoAnulacion { get; init; }
    public DateTime? FechaAnulacion { get; init; }
    public string? UsuarioAnulacion { get; init; }
    public string UsuarioNombre { get; init; } = "";
    public DateTime FechaCreacion { get; init; }
    public int? EgresoId { get; init; }
    public string? EgresoEstado { get; init; }
    public long TotalFilas { get; init; }
}

/// <summary>Fila de egr.fn_consumo_lineas.</summary>
public sealed class ConsumoLineaFila
{
    public short Orden { get; init; }
    public int ArticuloId { get; init; }
    public string? Codigo { get; init; }
    public string Nombre { get; init; } = "";
    public string? Presentacion { get; init; }
    public int Cantidad { get; init; }
    public decimal CostoUnitario { get; init; }
    public decimal Importe { get; init; }
    public int? ExistenciaResultante { get; init; }
}
