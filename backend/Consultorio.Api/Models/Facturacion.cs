namespace Consultorio.Api.Models;

// Filas de las funciones fac.fn_* y de las consultas de FAC-01 (Fase 6A).

/// <summary>Fila de fac.fn_item_buscar: servicio o artículo activo con su precio sin ISV.</summary>
public sealed class ItemFacturableFila
{
    public string Tipo { get; init; } = "";
    public int ItemId { get; init; }
    public string? Codigo { get; init; }
    public string Nombre { get; init; } = "";
    public string? Presentacion { get; init; }
    public decimal Precio { get; init; }
    public string ImpuestoCodigo { get; init; } = "";
    public decimal ImpuestoPorcentaje { get; init; }
    public bool ControlaInventario { get; init; }
    public int? Existencia { get; init; }
    public long TotalFilas { get; init; }
}

/// <summary>CAI activo de factura en la sucursal, con "hoy" de la base.</summary>
public sealed class CaiActivoFila
{
    public int CaiId { get; init; }
    public int NumeroSiguiente { get; init; }
    public int RangoFinal { get; init; }
    public DateTime FechaLimite { get; init; }
    public string ProximoNumero { get; init; } = "";
}

/// <summary>Parámetros de CFG-04 que usa FAC-01.</summary>
public sealed class ParametrosFacturacionFila
{
    public DateTime Hoy { get; init; }
    public string FacturarSinStock { get; init; } = "";
    public string ReciboCalculaIsv { get; init; } = "";
    public string CajaObligatoria { get; init; } = "";
    public int CaiAlertaDias { get; init; }
    public int CaiAlertaNumeros { get; init; }
    public string? ProximoRecibo { get; init; }
}

/// <summary>Atención para facturar desde CLI-02: solo paciente y médico, sin contenido clínico.</summary>
public sealed class AtencionFacturableFila
{
    public int AtencionId { get; init; }
    public DateTime Fecha { get; init; }
    public int PacienteId { get; init; }
    public string PacienteNombre { get; init; } = "";
    public string? PacienteRtn { get; init; }
    public int MedicoId { get; init; }
    public string MedicoNombre { get; init; } = "";
}

/// <summary>Fila de fac.fn_documento_resumen.</summary>
public sealed class DocumentoResumenFila
{
    public int DocumentoId { get; init; }
    public string Tipo { get; init; } = "";
    public string NumeroDocumento { get; init; } = "";
    public DateTime Fecha { get; init; }
    public string ClienteNombre { get; init; } = "";
    public decimal Total { get; init; }
    public bool SinStock { get; init; }
    public int? EgresoId { get; init; }
}

/// <summary>Fila de fac.fn_documento_listar (FAC-03 y FAC-04, Fase 6B).</summary>
public sealed class DocumentoListadoFila
{
    public int DocumentoId { get; init; }
    public string Tipo { get; init; } = "";
    public string NumeroDocumento { get; init; } = "";
    public DateTime Fecha { get; init; }
    public int? PacienteId { get; init; }
    public string? PacienteNombre { get; init; }
    public string ClienteNombre { get; init; } = "";
    public string? ClienteRtn { get; init; }
    public string? MedicoNombre { get; init; }
    public decimal Total { get; init; }
    public string Estado { get; init; } = "";
    public bool SinStock { get; init; }
    public string? MotivoAnulacion { get; init; }
    public DateTime? FechaAnulacion { get; init; }
    public string? UsuarioAnulacion { get; init; }
    public string UsuarioNombre { get; init; } = "";
    public long TotalFilas { get; init; }
}

/// <summary>Fila de fac.fn_caja_listar (FAC-05, Fase 9B).</summary>
public sealed class CajaListadoFila
{
    public int CajaSesionId { get; init; }
    public int UsuarioId { get; init; }
    public string UsuarioNombre { get; init; } = "";
    public DateTime FechaApertura { get; init; }
    public decimal MontoApertura { get; init; }
    public string Estado { get; init; } = "";
    public DateTime? FechaCierre { get; init; }
    public string? UsuarioCierre { get; init; }
    public decimal EfectivoEsperado { get; init; }
    public decimal? Diferencia { get; init; }
    public long TotalFilas { get; init; }
}
