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
    /// <summary>Caja abierta del usuario (fac.fn_caja_actual): null si no tiene. Si es de otra sucursal, lo que se
    /// emite aquí va sin caja (con CAJA_OBLIGATORIA = SI, no se emite).</summary>
    public System.Text.Json.JsonElement? CajaActual { get; init; }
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
    public bool Activo { get; init; }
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

// ---------- FAC-05 Caja (Fase 9B) ----------
// Las reglas las hace cumplir la base (fac.fn_caja_*); el detalle, la impresión y la caja actual se devuelven tal
// como los arma la base (JSON).

public sealed class CajaAbrirRequest
{
    /// <summary>Fondo de apertura: 0 o más, con 2 decimales (lo valida la base, 51640).</summary>
    public decimal MontoApertura { get; init; }
}

/// <summary>Salida de efectivo de la caja propia. Con categoría crea el gasto manual ligado (EGR-01).</summary>
public sealed class CajaSalidaRequest
{
    /// <summary>Mayor que 0, con 2 decimales (51643).</summary>
    public decimal Monto { get; init; }

    [Required(ErrorMessage = "Escriba el concepto de la salida.")]
    [StringLength(500, ErrorMessage = "El concepto admite hasta 500 caracteres.")]
    public string Concepto { get; init; } = "";

    /// <summary>Con categoría, la salida crea su gasto. Sin ella no lleva proveedor ni número.</summary>
    public int? CategoriaGastoId { get; init; }
    public int? ProveedorId { get; init; }

    [StringLength(30, ErrorMessage = "El número de documento admite hasta 30 caracteres.")]
    public string? NumeroDocumento { get; init; }
}

public sealed class CajaAnularSalidaRequest
{
    [Required(ErrorMessage = "El motivo de la anulación es obligatorio.")]
    [StringLength(500, ErrorMessage = "El motivo admite hasta 500 caracteres.")]
    public string Motivo { get; init; } = "";
}

public sealed class CajaContadoRequest
{
    public int FormaPagoId { get; init; }
    public decimal Monto { get; init; }
}

/// <summary>Cierre: lo contado del efectivo y de cada forma de pago con cobros; observación si hay diferencia.</summary>
public sealed class CajaCerrarRequest
{
    [Required(ErrorMessage = "Indique lo contado.")]
    public IReadOnlyList<CajaContadoRequest> Contado { get; init; } = [];

    [StringLength(500, ErrorMessage = "La observación admite hasta 500 caracteres.")]
    public string? Observacion { get; init; }
}

public sealed class CajaListadoDto
{
    public int CajaSesionId { get; init; }
    public int UsuarioId { get; init; }
    public string Usuario { get; init; } = "";
    public DateTime FechaApertura { get; init; }
    public decimal MontoApertura { get; init; }
    /// <summary>ABIERTA o CERRADA.</summary>
    public string Estado { get; init; } = "";
    public DateTime? FechaCierre { get; init; }
    public string? UsuarioCierre { get; init; }
    /// <summary>En vivo si está abierta; el guardado al cerrar si está cerrada.</summary>
    public decimal EfectivoEsperado { get; init; }
    /// <summary>Suma de las diferencias del cuadre (null si está abierta).</summary>
    public decimal? Diferencia { get; init; }
}

/// <summary>Categorías para el gasto de una salida (activas, sin las de sistema) y proveedores activos.</summary>
public sealed class OpcionesCajaDto
{
    public IReadOnlyList<CategoriaGastoDto> Categorias { get; init; } = [];
    public IReadOnlyList<ProveedorDto> Proveedores { get; init; } = [];
    public bool CajaObligatoria { get; init; }
}
