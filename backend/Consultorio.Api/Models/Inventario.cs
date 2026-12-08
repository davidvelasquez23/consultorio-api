namespace Consultorio.Api.Models;

/// <summary>Fila de inv.fn_existencia_listar.</summary>
public sealed class ExistenciaFila
{
    public int ArticuloId { get; init; }
    public string? Codigo { get; init; }
    public string Nombre { get; init; } = "";
    public string? Presentacion { get; init; }
    public string CategoriaNombre { get; init; } = "";
    public bool Activo { get; init; }
    public int Existencia { get; init; }
    public int ExistenciaMinima { get; init; }
    public decimal CostoPromedio { get; init; }
    public string Estado { get; init; } = "";
    public long TotalFilas { get; init; }
}

/// <summary>Fila de inv.fn_ajuste_motivos.</summary>
public sealed class MotivoAjusteFila
{
    public string Codigo { get; init; } = "";
    public string Nombre { get; init; } = "";
}

/// <summary>Fila de inv.fn_ajuste_listar.</summary>
public sealed class AjusteFila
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
    public string UsuarioNombre { get; init; } = "";
    public long TotalFilas { get; init; }
}

/// <summary>Fila de inv.fn_ajuste_lineas.</summary>
public sealed class AjusteLineaFila
{
    public short Orden { get; init; }
    public int ArticuloId { get; init; }
    public string? Codigo { get; init; }
    public string Nombre { get; init; } = "";
    public string? Presentacion { get; init; }
    public int Cantidad { get; init; }
    public decimal CostoUnitario { get; init; }
    public decimal Valor { get; init; }
    public int? ExistenciaResultante { get; init; }
}

/// <summary>Fila de inv.fn_kardex.</summary>
public sealed class KardexFila
{
    public long MovimientoId { get; init; }
    public DateTime Fecha { get; init; }
    public string Tipo { get; init; } = "";
    public string OrigenTabla { get; init; } = "";
    public int OrigenId { get; init; }
    public string? Documento { get; init; }
    public int? Entrada { get; init; }
    public int? Salida { get; init; }
    public decimal CostoUnitario { get; init; }
    public int ExistenciaResultante { get; init; }
    public string UsuarioNombre { get; init; } = "";
    public long TotalFilas { get; init; }
}

/// <summary>Fila de inv.fn_compra_listar.</summary>
public sealed class CompraFila
{
    public int CompraId { get; init; }
    public DateTime Fecha { get; init; }
    public int ProveedorId { get; init; }
    public string ProveedorNombre { get; init; } = "";
    public string? ProveedorRtn { get; init; }
    public string NumeroFactura { get; init; } = "";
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

/// <summary>Fila de inv.fn_compra_lineas.</summary>
public sealed class CompraLineaFila
{
    public short Orden { get; init; }
    public int ArticuloId { get; init; }
    public string? Codigo { get; init; }
    public string Nombre { get; init; } = "";
    public string? Presentacion { get; init; }
    public int Cantidad { get; init; }
    public decimal Total { get; init; }
    public decimal CostoUnitario { get; init; }
    public decimal CostoPromedioAnterior { get; init; }
    public decimal CostoPromedioNuevo { get; init; }
    public int? ExistenciaResultante { get; init; }
}
