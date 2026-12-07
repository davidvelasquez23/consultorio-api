using System.ComponentModel.DataAnnotations;

namespace Consultorio.Api.Dtos;

// ---------- CFG-01 Datos del consultorio ----------

public sealed class ConsultorioDto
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
    /// <summary>data:image/...;base64 o null.</summary>
    public string? LogoLogin { get; init; }
    public string? LogoFactura { get; init; }
    public string ColorPrimarioPredeterminado { get; init; } = "";
    public string ColorSecundarioPredeterminado { get; init; } = "";
}

public sealed class ConsultorioEditarRequest
{
    [Required(ErrorMessage = "El nombre del consultorio es obligatorio.")]
    [StringLength(150, ErrorMessage = "El nombre no puede tener más de 150 caracteres.")]
    public string Nombre { get; init; } = "";

    [StringLength(300, ErrorMessage = "La dirección no puede tener más de 300 caracteres.")]
    public string? Direccion { get; init; }

    [StringLength(100, ErrorMessage = "Los teléfonos no pueden tener más de 100 caracteres.")]
    public string? Telefonos { get; init; }

    [EmailAddress(ErrorMessage = "El correo no tiene un formato válido.")]
    [StringLength(150, ErrorMessage = "El correo no puede tener más de 150 caracteres.")]
    public string? Correo { get; init; }

    [RegularExpression("^[0-9]{14}$", ErrorMessage = "El RTN debe tener 14 dígitos, sin guiones.")]
    public string? Rtn { get; init; }

    [StringLength(500, ErrorMessage = "La leyenda de la factura no puede tener más de 500 caracteres.")]
    public string? LeyendaFactura { get; init; }

    [StringLength(500, ErrorMessage = "La leyenda del recibo no puede tener más de 500 caracteres.")]
    public string? LeyendaRecibo { get; init; }
}

public sealed class ColoresRequest
{
    [Required(ErrorMessage = "El color primario es obligatorio.")]
    [RegularExpression("^#[0-9A-Fa-f]{6}$", ErrorMessage = "El color primario debe tener el formato #RRGGBB.")]
    public string ColorPrimario { get; init; } = "";

    [Required(ErrorMessage = "El color secundario es obligatorio.")]
    [RegularExpression("^#[0-9A-Fa-f]{6}$", ErrorMessage = "El color secundario debe tener el formato #RRGGBB.")]
    public string ColorSecundario { get; init; } = "";
}

// ---------- CFG-02 CAI ----------

public sealed class CaiDto
{
    public int CaiId { get; init; }
    public string Cai { get; init; } = "";
    public string Establecimiento { get; init; } = "";
    public string PuntoEmision { get; init; } = "";
    public string Tipo { get; init; } = "";
    public int RangoInicial { get; init; }
    public int RangoFinal { get; init; }
    public int NumeroSiguiente { get; init; }
    public string NumeroDesde { get; init; } = "";
    public string NumeroHasta { get; init; } = "";
    /// <summary>yyyy-MM-dd</summary>
    public string FechaLimite { get; init; } = "";
    public bool Activo { get; init; }
    public int FacturasEmitidas { get; init; }
    /// <summary>ACTIVO, POR_AGOTARSE, POR_VENCER, VENCIDO, AGOTADO o INACTIVO.</summary>
    public string Estado { get; init; } = "";
    public int NumerosRestantes { get; init; }
    public int DiasRestantes { get; init; }
    public IReadOnlyList<string> Alertas { get; init; } = [];
    public bool SePuedeCorregir { get; init; }
}

public sealed class CaiGuardarRequest
{
    [Required(ErrorMessage = "El CAI es obligatorio.")]
    public string Cai { get; init; } = "";

    [Required(ErrorMessage = "El establecimiento es obligatorio.")]
    public string Establecimiento { get; init; } = "";

    [Required(ErrorMessage = "El punto de emisión es obligatorio.")]
    public string PuntoEmision { get; init; } = "";

    [Required(ErrorMessage = "El tipo es obligatorio.")]
    public string Tipo { get; init; } = "";

    [Range(1, 99_999_999, ErrorMessage = "El rango inicial debe estar entre 1 y 99999999.")]
    public int RangoInicial { get; init; }

    [Range(1, 99_999_999, ErrorMessage = "El rango final debe estar entre 1 y 99999999.")]
    public int RangoFinal { get; init; }

    /// <summary>Solo al corregir; al registrar arranca en el inicial.</summary>
    public int? NumeroSiguiente { get; init; }

    [Required(ErrorMessage = "La fecha límite es obligatoria.")]
    public DateOnly? FechaLimite { get; init; }
}

// ---------- CFG-03 Tipos de documento ----------

public sealed class TipoDocumentoDto
{
    public int TipoDocumentoId { get; init; }
    public string Codigo { get; init; } = "";
    public string Nombre { get; init; } = "";
    public bool EsFiscal { get; init; }
    public string? Prefijo { get; init; }
    public int? Digitos { get; init; }
    public int? NumeroSiguiente { get; init; }
    /// <summary>Próximo número tal como se imprimirá (null: factura sin CAI activo con rango).</summary>
    public string? ProximoNumero { get; init; }
}

public sealed class TipoDocumentoEditarRequest
{
    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(100, ErrorMessage = "El nombre no puede tener más de 100 caracteres.")]
    public string Nombre { get; init; } = "";

    /// <summary>Solo el recibo. Null = sin cambio.</summary>
    public string? Prefijo { get; init; }

    /// <summary>Solo el recibo; solo sube. Null = sin cambio.</summary>
    public int? NumeroSiguiente { get; init; }
}

// ---------- CFG-04 Parámetros ----------

public sealed class ParametroDto
{
    public string Codigo { get; init; } = "";
    public string Grupo { get; init; } = "";
    public string Nombre { get; init; } = "";
    public string Descripcion { get; init; } = "";
    /// <summary>OPCION, ENTERO u HORA.</summary>
    public string Tipo { get; init; } = "";
    public IReadOnlyList<string> Opciones { get; init; } = [];
    /// <summary>Solo OPCION: el valor es una lista de opciones separadas por coma (AGENDA_DIAS).</summary>
    public bool Multiple { get; init; }
    public int? Minimo { get; init; }
    public int? Maximo { get; init; }
    public string Valor { get; init; } = "";
}

public sealed class ParametroValorDto
{
    [Required] public string Codigo { get; init; } = "";
    [Required] public string Valor { get; init; } = "";
}

public sealed class ParametrosGuardarRequest
{
    [Required(ErrorMessage = "Debe enviar la lista de parámetros.")]
    public List<ParametroValorDto> Parametros { get; init; } = [];
}

// ---------- CFG-06 Sucursales ----------

public sealed class SucursalDto
{
    public int SucursalId { get; init; }
    public string Codigo { get; init; } = "";
    public string Nombre { get; init; } = "";
    public string? Direccion { get; init; }
    public string? Telefono { get; init; }
    /// <summary>Establecimiento SAR: el de los CAI de la sucursal.</summary>
    public string Establecimiento { get; init; } = "";
    public bool Activo { get; init; }
    /// <summary>Con CAI registrados el establecimiento ya no cambia.</summary>
    public bool TieneCai { get; init; }
    /// <summary>Usuarios activos asignados (sin contar a los administradores, que las tienen todas).</summary>
    public int Usuarios { get; init; }
}

public sealed class SucursalGuardarRequest
{
    [Required(ErrorMessage = "El código es obligatorio.")]
    [RegularExpression("^\\s*[A-Za-z0-9]{2,10}\\s*$", ErrorMessage = "El código lleva de 2 a 10 letras o números, sin espacios.")]
    public string Codigo { get; init; } = "";

    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(100, ErrorMessage = "El nombre no puede tener más de 100 caracteres.")]
    public string Nombre { get; init; } = "";

    [StringLength(300, ErrorMessage = "La dirección no puede tener más de 300 caracteres.")]
    public string? Direccion { get; init; }

    [StringLength(100, ErrorMessage = "El teléfono no puede tener más de 100 caracteres.")]
    public string? Telefono { get; init; }

    [Required(ErrorMessage = "El establecimiento es obligatorio.")]
    [RegularExpression("^[0-9]{3}$", ErrorMessage = "El establecimiento SAR lleva 3 dígitos.")]
    public string Establecimiento { get; init; } = "";
}

/// <summary>La sucursal de la sesión, para CFG-02: el CAI lleva su establecimiento.</summary>
public sealed class SucursalSesionDto
{
    public int SucursalId { get; init; }
    public string Codigo { get; init; } = "";
    public string Nombre { get; init; } = "";
    public string Establecimiento { get; init; } = "";
}
