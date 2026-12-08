using System.ComponentModel.DataAnnotations;

namespace Consultorio.Api.Dtos;

// FAC-01 Facturación y FAC-02 hoja matricial (Fase 6A). Las reglas las hace cumplir la base
// (fac.fn_documento_emitir); aquí solo la forma de la petición.

/// <summary>Estado del CAI activo de la sucursal (FAC-01 avisa antes de que venza o se agote).</summary>
public sealed class CaiFacturacionDto
{
    /// <summary>ACTIVO, POR_VENCER, POR_AGOTARSE, VENCIDO o AGOTADO (ver EstadoCai).</summary>
    public string Estado { get; init; } = "";
    /// <summary>¿Se puede emitir una factura con este CAI?</summary>
    public bool PermiteFacturar { get; init; }
    public string ProximoNumero { get; init; } = "";
    public DateOnly FechaLimite { get; init; }
    public int NumerosRestantes { get; init; }
    public int DiasRestantes { get; init; }
    public IReadOnlyList<string> Alertas { get; init; } = [];
}

public sealed record OpcionFacDto(int Id, string Nombre);

public sealed record FormaPagoFacDto(int FormaPagoId, string Nombre, bool EsEfectivo);

public sealed record ImpuestoFacDto(string Codigo, string Nombre, decimal Porcentaje);

public sealed class OpcionesFacturacionDto
{
    public DateOnly Hoy { get; init; }
    /// <summary>null: la sucursal no tiene CAI activo (solo recibos).</summary>
    public CaiFacturacionDto? Cai { get; init; }
    public string? ProximoRecibo { get; init; }
    /// <summary>ADVERTIR o BLOQUEAR.</summary>
    public string FacturarSinStock { get; init; } = "";
    public bool ReciboCalculaIsv { get; init; }
    public bool CajaObligatoria { get; init; }
    public bool PuedeRecibo { get; init; }
    public bool PuedeSinStock { get; init; }
    public IReadOnlyList<FormaPagoFacDto> FormasPago { get; init; } = [];
    public IReadOnlyList<OpcionFacDto> Medicos { get; init; } = [];
    public IReadOnlyList<ImpuestoFacDto> Impuestos { get; init; } = [];
}

public sealed class ItemFacturableDto
{
    /// <summary>SERVICIO o ARTICULO.</summary>
    public string Tipo { get; init; } = "";
    public int ItemId { get; init; }
    public string? Codigo { get; init; }
    public string Nombre { get; init; } = "";
    public string? Presentacion { get; init; }
    /// <summary>Precio sin ISV (no se edita al facturar).</summary>
    public decimal Precio { get; init; }
    public string ImpuestoCodigo { get; init; } = "";
    public decimal ImpuestoPorcentaje { get; init; }
    public bool ControlaInventario { get; init; }
    /// <summary>Existencia en la sucursal (solo artículos con control de inventario).</summary>
    public int? Existencia { get; init; }
}

public sealed class PacienteFacDto
{
    public int PacienteId { get; init; }
    public string Nombre { get; init; } = "";
    public string? Identificacion { get; init; }
    public string? Rtn { get; init; }
}

public sealed class AtencionFacDto
{
    public int AtencionId { get; init; }
    public DateTime Fecha { get; init; }
    public int PacienteId { get; init; }
    public string Paciente { get; init; } = "";
    public string? PacienteRtn { get; init; }
    public int MedicoId { get; init; }
    public string Medico { get; init; } = "";
}

public sealed class DocumentoLineaRequest
{
    public int? ServicioId { get; init; }
    public int? ArticuloId { get; init; }
    /// <summary>Entero de 1 a 9999 (lo valida la base, 51608).</summary>
    public int Cantidad { get; init; }
    /// <summary>Monto, antes del ISV; no mayor que el subtotal de la línea (51609).</summary>
    public decimal Descuento { get; init; }
    /// <summary>Solo artículos y sin descuento (51610).</summary>
    public bool NoCobrado { get; init; }
}

public sealed class DocumentoPagoRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Elija la forma de pago.")]
    public int FormaPagoId { get; init; }
    public decimal Monto { get; init; }
}

public sealed class DocumentoEmitirRequest
{
    /// <summary>FACTURA o RECIBO.</summary>
    [Required(ErrorMessage = "Elija si emite una factura o un recibo interno.")]
    public string Tipo { get; init; } = "";

    public int? PacienteId { get; init; }

    [Required(ErrorMessage = "Escriba el nombre del cliente.")]
    [StringLength(150, ErrorMessage = "El nombre del cliente admite hasta 150 caracteres.")]
    public string ClienteNombre { get; init; } = "";

    [RegularExpression("^[0-9]{14}$", ErrorMessage = "El RTN del cliente debe tener 14 dígitos, sin guiones.")]
    public string? ClienteRtn { get; init; }

    public int? MedicoId { get; init; }
    public int? AtencionId { get; init; }

    [Required(ErrorMessage = "Agregue al menos un servicio o artículo.")]
    public IReadOnlyList<DocumentoLineaRequest> Lineas { get; init; } = [];

    [Required(ErrorMessage = "Indique los pagos.")]
    public IReadOnlyList<DocumentoPagoRequest> Pagos { get; init; } = [];

    /// <summary>true al reenviar después de la confirmación 409 por falta de existencia (permiso SIN_STOCK).</summary>
    public bool ConfirmarSinStock { get; init; }
}

public sealed class DocumentoEmitidoDto
{
    public int DocumentoId { get; init; }
    /// <summary>FACTURA o RECIBO.</summary>
    public string Tipo { get; init; } = "";
    public string NumeroDocumento { get; init; } = "";
    public DateTime Fecha { get; init; }
    public string ClienteNombre { get; init; } = "";
    public decimal Total { get; init; }
    public bool SinStock { get; init; }
    /// <summary>Egreso al costo de las líneas no cobradas (null si no hubo o el costo fue 0).</summary>
    public int? EgresoId { get; init; }
}

// ---------- FAC-03 Consulta y reimpresión, FAC-04 Anulación (Fase 6B) ----------

public sealed class DocumentoListadoDto
{
    public int DocumentoId { get; init; }
    /// <summary>FACTURA o RECIBO.</summary>
    public string Tipo { get; init; } = "";
    public string NumeroDocumento { get; init; } = "";
    public DateTime Fecha { get; init; }
    public int? PacienteId { get; init; }
    public string? PacienteNombre { get; init; }
    public string ClienteNombre { get; init; } = "";
    public string? ClienteRtn { get; init; }
    public string? MedicoNombre { get; init; }
    public decimal Total { get; init; }
    /// <summary>VIGENTE o ANULADO.</summary>
    public string Estado { get; init; } = "";
    public bool SinStock { get; init; }
    public string? MotivoAnulacion { get; init; }
    public DateTime? FechaAnulacion { get; init; }
    public string? UsuarioAnulacion { get; init; }
    public string UsuarioNombre { get; init; } = "";
}

/// <summary>Reimpresión desde FAC-03: siempre COPIA, en el formato que elige el usuario.</summary>
public sealed class DocumentoReimprimirRequest
{
    /// <summary>MATRICIAL o CARTA.</summary>
    [Required(ErrorMessage = "Elija el formato de la impresión: matricial o carta.")]
    public string Formato { get; init; } = "";
}

public sealed class DocumentoAnularRequest
{
    [Required(ErrorMessage = "El motivo de la anulación es obligatorio.")]
    [StringLength(500, ErrorMessage = "El motivo admite hasta 500 caracteres.")]
    public string Motivo { get; init; } = "";
}
