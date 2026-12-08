using System.ComponentModel.DataAnnotations;

namespace Consultorio.Api.Dtos;

// INV-01, INV-03, INV-04 e INV-05 (Fase 5A). Todo es de la sucursal de la sesión.

/// <summary>Existencia de un artículo en la sucursal de la sesión (INV-01 e INV-05).</summary>
public sealed class ExistenciaDto
{
    public int ArticuloId { get; init; }
    public string? Codigo { get; init; }
    public string Nombre { get; init; } = "";
    public string? Presentacion { get; init; }
    public string Categoria { get; init; } = "";
    public bool Activo { get; init; }
    public int Existencia { get; init; }
    public int ExistenciaMinima { get; init; }
    /// <summary>Costo promedio global del artículo.</summary>
    public decimal CostoPromedio { get; init; }
    /// <summary>NORMAL, BAJO_MINIMO o AGOTADO.</summary>
    public string Estado { get; init; } = "";
}

public sealed class OpcionCodigoDto
{
    public string Codigo { get; init; } = "";
    public string Nombre { get; init; } = "";
}

/// <summary>Filtros de las pantallas de inventario: categorías de artículos y motivos de ajuste.</summary>
public sealed class OpcionesInventarioDto
{
    public IReadOnlyList<CategoriaArticuloDto> Categorias { get; init; } = [];
    public IReadOnlyList<OpcionCodigoDto> Motivos { get; init; } = [];
}

// ---------- INV-03 Ajustes ----------

public sealed class AjusteLineaDto
{
    public int Orden { get; init; }
    public int ArticuloId { get; init; }
    public string? Codigo { get; init; }
    public string Nombre { get; init; } = "";
    public string? Presentacion { get; init; }
    /// <summary>Positiva suma; negativa resta.</summary>
    public int Cantidad { get; init; }
    public decimal CostoUnitario { get; init; }
    public decimal Valor { get; init; }
    public int? ExistenciaResultante { get; init; }
}

public sealed class AjusteDto
{
    public int AjusteId { get; init; }
    public int Numero { get; init; }
    public DateTime Fecha { get; init; }
    public string Motivo { get; init; } = "";
    public string MotivoNombre { get; init; } = "";
    public string? Observacion { get; init; }
    public long Lineas { get; init; }
    public long UnidadesSuman { get; init; }
    public long UnidadesRestan { get; init; }
    public decimal Valor { get; init; }
    public string Usuario { get; init; } = "";
    /// <summary>Solo en el detalle (GET por id y al crear).</summary>
    public IReadOnlyList<AjusteLineaDto>? Detalle { get; init; }
}

public sealed class AjusteLineaRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Elija el artículo.")]
    public int ArticuloId { get; init; }

    /// <summary>Entero distinto de 0: positivo suma, negativo resta (lo valida la base, 51505).</summary>
    public int Cantidad { get; init; }
}

public sealed class AjusteCrearRequest
{
    [Required(ErrorMessage = "Elija el motivo del ajuste.")]
    public string Motivo { get; init; } = "";

    [StringLength(500, ErrorMessage = "La observación admite hasta 500 caracteres.")]
    public string? Observacion { get; init; }

    [Required(ErrorMessage = "El ajuste debe tener al menos un artículo.")]
    public IReadOnlyList<AjusteLineaRequest> Lineas { get; init; } = [];
}

// ---------- INV-04 Kárdex ----------

public sealed class KardexMovimientoDto
{
    public long MovimientoId { get; init; }
    public DateTime Fecha { get; init; }
    /// <summary>COMPRA, ANULA_COMPRA, VENTA, CONSUMO, AJUSTE o DEV_ANULACION.</summary>
    public string Tipo { get; init; } = "";
    public string OrigenTabla { get; init; } = "";
    public int OrigenId { get; init; }
    public string? Documento { get; init; }
    public int? Entrada { get; init; }
    public int? Salida { get; init; }
    public decimal CostoUnitario { get; init; }
    public int Existencia { get; init; }
    public string Usuario { get; init; } = "";
}

public sealed class KardexDto
{
    public ExistenciaDto Articulo { get; init; } = new();
    public DateOnly Desde { get; init; }
    public DateOnly Hasta { get; init; }
    public int SaldoInicial { get; init; }
    public ListadoConTope<KardexMovimientoDto> Movimientos { get; init; } = new();
}

public sealed class KardexImprimirRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Elija el artículo.")]
    public int ArticuloId { get; init; }

    public DateOnly? Desde { get; init; }
    public DateOnly? Hasta { get; init; }
}

// ---------- INV-02 Compras (Fase 5B) ----------

public sealed class CompraLineaDto
{
    public int Orden { get; init; }
    public int ArticuloId { get; init; }
    public string? Codigo { get; init; }
    public string Nombre { get; init; } = "";
    public string? Presentacion { get; init; }
    public int Cantidad { get; init; }
    /// <summary>Lo pagado por la línea, ISV incluido.</summary>
    public decimal Total { get; init; }
    /// <summary>Total / cantidad.</summary>
    public decimal CostoUnitario { get; init; }
    /// <summary>Costo promedio global del artículo antes y después de esta línea.</summary>
    public decimal CostoPromedioAnterior { get; init; }
    public decimal CostoPromedioNuevo { get; init; }
    public int? ExistenciaResultante { get; init; }
}

public sealed class CompraDto
{
    public int CompraId { get; init; }
    /// <summary>Fecha de la factura del proveedor.</summary>
    public DateOnly Fecha { get; init; }
    public int ProveedorId { get; init; }
    public string Proveedor { get; init; } = "";
    public string? ProveedorRtn { get; init; }
    public string NumeroFactura { get; init; } = "";
    public decimal Total { get; init; }
    /// <summary>VIGENTE o ANULADA.</summary>
    public string Estado { get; init; } = "";
    public long Lineas { get; init; }
    public long Unidades { get; init; }
    public string? MotivoAnulacion { get; init; }
    public DateTime? FechaAnulacion { get; init; }
    public string? UsuarioAnulacion { get; init; }
    public string Usuario { get; init; } = "";
    public DateTime FechaCreacion { get; init; }
    /// <summary>Egreso "Compras de insumos" (null si el total es 0) y su estado.</summary>
    public int? EgresoId { get; init; }
    public string? EgresoEstado { get; init; }
    /// <summary>Solo en el detalle (GET por id, al crear y al anular).</summary>
    public IReadOnlyList<CompraLineaDto>? Detalle { get; init; }
}

public sealed class CompraLineaRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Elija el artículo.")]
    public int ArticuloId { get; init; }

    /// <summary>Entero de 1 a 999999 (lo valida la base, 51520).</summary>
    public int Cantidad { get; init; }

    /// <summary>Total pagado por la línea, ISV incluido; 0 o más, 2 decimales (lo valida la base, 51521).</summary>
    public decimal Total { get; init; }
}

public sealed class CompraCrearRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Elija el proveedor.")]
    public int ProveedorId { get; init; }

    [Required(ErrorMessage = "Escriba el número de factura del proveedor.")]
    [StringLength(30, ErrorMessage = "El número de factura admite hasta 30 caracteres.")]
    public string NumeroFactura { get; init; } = "";

    [Required(ErrorMessage = "Indique la fecha de la factura.")]
    public DateOnly? Fecha { get; init; }

    [Required(ErrorMessage = "La compra debe tener al menos un artículo.")]
    public IReadOnlyList<CompraLineaRequest> Lineas { get; init; } = [];
}

public sealed class CompraAnularRequest
{
    [Required(ErrorMessage = "El motivo de la anulación es obligatorio.")]
    [StringLength(500, ErrorMessage = "El motivo admite hasta 500 caracteres.")]
    public string Motivo { get; init; } = "";
}
