using System.ComponentModel.DataAnnotations;

namespace Consultorio.Api.Dtos;

// ---------- EGR-01 Gastos ----------

/// <summary>Un egreso de cualquiera de los cuatro orígenes. Solo los MANUAL se crean, editan y anulan en EGR-01.</summary>
public sealed class EgresoDto
{
    public int EgresoId { get; init; }
    /// <summary>MANUAL, COMPRA, DOCUMENTO (líneas no cobradas de una factura o recibo) o CONSUMO (EGR-02).</summary>
    public string Origen { get; init; } = "";
    public int? OrigenId { get; init; }
    /// <summary>"Compra · Fact. N", "Factura N", "Consumo N.º 15"; null en el manual.</summary>
    public string? OrigenReferencia { get; init; }
    public int CategoriaGastoId { get; init; }
    public string Categoria { get; init; } = "";
    public DateOnly Fecha { get; init; }
    public int? ProveedorId { get; init; }
    public string? Proveedor { get; init; }
    public string? NumeroDocumento { get; init; }
    public string Descripcion { get; init; } = "";
    public decimal Monto { get; init; }
    /// <summary>VIGENTE o ANULADO.</summary>
    public string Estado { get; init; } = "";
    public string? MotivoAnulacion { get; init; }
    public DateTime? FechaAnulacion { get; init; }
    public string? UsuarioAnulacion { get; init; }
    public string Usuario { get; init; } = "";
    public DateTime FechaCreacion { get; init; }
    public DateTime? FechaModificacion { get; init; }
    public string? UsuarioModificacion { get; init; }
    /// <summary>Comprobante vigente (null si no tiene).</summary>
    public ComprobanteDto? Comprobante { get; init; }
    /// <summary>Cuántos comprobantes tiene, contando los reemplazados.</summary>
    public long Comprobantes { get; init; }
    /// <summary>El mes del egreso está cerrado: solo se cambian la descripción y el comprobante.</summary>
    public bool MesCerrado { get; init; }
    /// <summary>Manual vigente del mes en curso, con el mes abierto: la fecha y el monto se pueden editar.</summary>
    public bool EditableFechaMonto { get; init; }
    /// <summary>Solo en el detalle: el comprobante vigente y los reemplazados.</summary>
    public IReadOnlyList<ComprobanteDto>? Historial { get; init; }
}

public sealed class ComprobanteDto
{
    public int ComprobanteId { get; init; }
    public string NombreArchivo { get; init; } = "";
    public string TipoMime { get; init; } = "";
    public int? TamanoBytes { get; init; }
    public bool Vigente { get; init; }
    public DateTime? FechaCreacion { get; init; }
    public string? Usuario { get; init; }
    public DateTime? FechaReemplazo { get; init; }
    public string? UsuarioReemplazo { get; init; }
}

/// <summary>Datos del gasto manual (crear y editar). El comprobante va aparte (multipart al crear o su endpoint).</summary>
public sealed class GastoGuardarRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Elija la categoría del gasto.")]
    public int CategoriaGastoId { get; init; }

    [Required(ErrorMessage = "Indique la fecha del gasto.")]
    public DateOnly? Fecha { get; init; }

    /// <summary>Mayor que 0, con 2 decimales (lo valida la base, 51704).</summary>
    public decimal Monto { get; init; }

    public int? ProveedorId { get; init; }

    [StringLength(30, ErrorMessage = "El número de documento admite hasta 30 caracteres.")]
    public string? NumeroDocumento { get; init; }

    [Required(ErrorMessage = "Escriba la descripción del gasto.")]
    [StringLength(500, ErrorMessage = "La descripción admite hasta 500 caracteres.")]
    public string Descripcion { get; init; } = "";
}

/// <summary>Categorías de gasto (las de sistema solo para el filtro) y proveedores activos.</summary>
public sealed class OpcionesGastosDto
{
    public IReadOnlyList<CategoriaGastoDto> Categorias { get; init; } = [];
    public IReadOnlyList<ProveedorDto> Proveedores { get; init; } = [];
}

// ---------- EGR-02 Consumo interno ----------

public sealed class ConsumoDto
{
    /// <summary>Se muestra como "Consumo N.º {ConsumoId}" (puede tener huecos: no es un documento fiscal).</summary>
    public int ConsumoId { get; init; }
    public DateOnly Fecha { get; init; }
    public int? PacienteId { get; init; }
    public string? Paciente { get; init; }
    /// <summary>Null si no se ligó o si se eliminó el historial clínico del paciente.</summary>
    public int? AtencionId { get; init; }
    public DateTime? AtencionFecha { get; init; }
    public string? Observacion { get; init; }
    /// <summary>Valor al costo promedio del momento.</summary>
    public decimal Total { get; init; }
    public string Estado { get; init; } = "";
    public long Lineas { get; init; }
    public long Unidades { get; init; }
    public string? MotivoAnulacion { get; init; }
    public DateTime? FechaAnulacion { get; init; }
    public string? UsuarioAnulacion { get; init; }
    public string Usuario { get; init; } = "";
    public DateTime FechaCreacion { get; init; }
    /// <summary>Egreso "Consumo de insumos" (null si el valor es 0) y su estado.</summary>
    public int? EgresoId { get; init; }
    public string? EgresoEstado { get; init; }
    /// <summary>Solo en el detalle.</summary>
    public IReadOnlyList<ConsumoLineaDto>? Detalle { get; init; }
}

public sealed class ConsumoLineaDto
{
    public int ArticuloId { get; init; }
    public string? Codigo { get; init; }
    public string Nombre { get; init; } = "";
    public string? Presentacion { get; init; }
    public int Cantidad { get; init; }
    public decimal CostoUnitario { get; init; }
    public decimal Importe { get; init; }
    public int? ExistenciaResultante { get; init; }
}

public sealed class ConsumoLineaRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Elija el artículo.")]
    public int ArticuloId { get; init; }

    /// <summary>Entero de 1 a 9999 (lo valida la base, 51721).</summary>
    public int Cantidad { get; init; }
}

public sealed class ConsumoCrearRequest
{
    public int? PacienteId { get; init; }
    public int? AtencionId { get; init; }

    [StringLength(500, ErrorMessage = "La observación admite hasta 500 caracteres.")]
    public string? Observacion { get; init; }

    [Required(ErrorMessage = "El consumo debe tener al menos un artículo.")]
    public IReadOnlyList<ConsumoLineaRequest> Lineas { get; init; } = [];
}
