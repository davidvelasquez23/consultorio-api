namespace Consultorio.Api.Models;

/// <summary>Fila de cfg.fn_consultorio_obtener (CFG-01).</summary>
public sealed class ConsultorioFila
{
    public string Nombre { get; init; } = "";
    public string? Direccion { get; init; }
    public string? Telefonos { get; init; }
    public string? Correo { get; init; }
    public string? Rtn { get; init; }
    public string? LeyendaFactura { get; init; }
    public string? LeyendaRecibo { get; init; }
    public string ColorPrimario { get; init; } = "";
    public string ColorSecundario { get; init; } = "";
    public byte[]? LogoLogin { get; init; }
    public string? LogoLoginTipoMime { get; init; }
    public byte[]? LogoFactura { get; init; }
    public string? LogoFacturaTipoMime { get; init; }
    public DateTime? FechaModificacion { get; init; }
}

/// <summary>Fila de cfg.fn_cai_listar (CFG-02).</summary>
public sealed class CaiFila
{
    public int CaiId { get; init; }
    public string Cai { get; init; } = "";
    public string Establecimiento { get; init; } = "";
    public string PuntoEmision { get; init; } = "";
    public string Tipo { get; init; } = "";
    public int RangoInicial { get; init; }
    public int RangoFinal { get; init; }
    public int NumeroSiguiente { get; init; }
    public DateTime FechaLimite { get; init; }
    public bool Activo { get; init; }
    public int FacturasEmitidas { get; init; }
    public DateTime FechaCreacion { get; init; }
    public string NumeroDesde { get; init; } = "";
    public string NumeroHasta { get; init; } = "";
    public long TotalFilas { get; init; }
}

/// <summary>Fila de cfg.fn_tipo_documento_listar (CFG-03).</summary>
public sealed class TipoDocumentoFila
{
    public int TipoDocumentoId { get; init; }
    public string Codigo { get; init; } = "";
    public string Nombre { get; init; } = "";
    public bool EsFiscal { get; init; }
    public string? Prefijo { get; init; }
    public short? Digitos { get; init; }
    public int? NumeroSiguiente { get; init; }
    public string? ProximoNumero { get; init; }
}

/// <summary>Fila de cfg.parametro (CFG-04).</summary>
public sealed class ParametroFila
{
    public string Codigo { get; init; } = "";
    public string Grupo { get; init; } = "";
    public string Nombre { get; init; } = "";
    public string Descripcion { get; init; } = "";
    public string Tipo { get; init; } = "";
    public string[]? Opciones { get; init; }
    public bool Multiple { get; init; }
    public int? Minimo { get; init; }
    public int? Maximo { get; init; }
    public string Valor { get; init; } = "";
    public short Orden { get; init; }
}

/// <summary>Fila de cfg.fn_sucursal_listar (CFG-06).</summary>
public sealed class SucursalFila
{
    public int SucursalId { get; init; }
    public string Codigo { get; init; } = "";
    public string Nombre { get; init; } = "";
    public string? Direccion { get; init; }
    public string? Telefono { get; init; }
    public string Establecimiento { get; init; } = "";
    public bool Activo { get; init; }
    public bool TieneCai { get; init; }
    public int Usuarios { get; init; }
    public long TotalFilas { get; init; }
}

/// <summary>Fila de cfg.fn_cierre_historial_listar (CFG-05, Fase 9C).</summary>
public sealed class CierreMesHistorialFila
{
    public int CierreMesHistorialId { get; init; }
    public short Anio { get; init; }
    public short Mes { get; init; }
    public string Accion { get; init; } = "";
    public int Version { get; init; }
    public DateTime Fecha { get; init; }
    public string Usuario { get; init; } = "";
    public string? Motivo { get; init; }
    public long TotalFilas { get; init; }
}
