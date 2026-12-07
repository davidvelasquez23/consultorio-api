using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Consultorio.Api.Dtos;

// MNT-01 a MNT-08. Las filas de las funciones cat.fn_*_listar se leen directo en estos DTOs;
// TotalFilas (count(*) OVER ()) solo sirve para armar el listado con tope y no se envía.

// ---------- MNT-05 Impuestos ----------

public sealed class ImpuestoDto
{
    public int ImpuestoId { get; init; }
    /// <summary>EXENTO, ISV15 o ISV18: columna de los totales (F3B-4).</summary>
    public string Codigo { get; init; } = "";
    public string Nombre { get; init; } = "";
    public decimal Porcentaje { get; init; }
    public DateTime? FechaModificacion { get; init; }
}

public sealed class ImpuestoEditarRequest
{
    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(50, ErrorMessage = "El nombre no puede tener más de 50 caracteres.")]
    public string Nombre { get; init; } = "";

    [Range(typeof(decimal), "0", "100", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true,
        ErrorMessage = "El porcentaje debe estar entre 0 y 100.")]
    public decimal Porcentaje { get; init; }
}

// ---------- Comunes ----------

/// <summary>Catálogos que solo tienen nombre: categorías de artículos y de gasto, formas de pago.</summary>
public sealed class NombreRequest
{
    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(100, ErrorMessage = "El nombre no puede tener más de 100 caracteres.")]
    public string Nombre { get; init; } = "";
}

// ---------- MNT-04 Categorías de artículos ----------

public sealed class CategoriaArticuloDto
{
    public int CategoriaArticuloId { get; init; }
    public string Nombre { get; init; } = "";
    public bool Activo { get; init; }
    /// <summary>Con artículos activos no se desactiva.</summary>
    public long ArticulosActivos { get; init; }
    [JsonIgnore] public long TotalFilas { get; init; }
}

// ---------- MNT-02 Servicios ----------

public sealed class ServicioDto
{
    public int ServicioId { get; init; }
    public string Nombre { get; init; } = "";
    public decimal Precio { get; init; }
    public int ImpuestoId { get; init; }
    public string ImpuestoNombre { get; init; } = "";
    public decimal ImpuestoPorcentaje { get; init; }
    public bool Activo { get; init; }
    [JsonIgnore] public long TotalFilas { get; init; }
}

public sealed class ServicioGuardarRequest
{
    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(150, ErrorMessage = "El nombre no puede tener más de 150 caracteres.")]
    public string Nombre { get; init; } = "";

    [Range(typeof(decimal), "0.01", "999999999999.99", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true,
        ErrorMessage = "El precio sin ISV debe ser mayor que 0.")]
    public decimal Precio { get; init; }

    [Range(1, int.MaxValue, ErrorMessage = "Seleccione el impuesto.")]
    public int ImpuestoId { get; init; }
}

/// <summary>Impuestos para el formulario de servicios (sin exigir MNT-05).</summary>
public sealed class OpcionesServicioDto
{
    public IReadOnlyList<ImpuestoDto> Impuestos { get; init; } = [];
}

// ---------- MNT-03 Artículos ----------

public sealed class ArticuloDto
{
    public int ArticuloId { get; init; }
    public string? Codigo { get; init; }
    public string Nombre { get; init; } = "";
    public string? Presentacion { get; init; }
    public int CategoriaArticuloId { get; init; }
    public string CategoriaNombre { get; init; } = "";
    public bool CategoriaActiva { get; init; }
    public int ImpuestoId { get; init; }
    public string ImpuestoNombre { get; init; } = "";
    public decimal ImpuestoPorcentaje { get; init; }
    public decimal Precio { get; init; }
    public decimal CostoPromedio { get; init; }
    public bool ControlaInventario { get; init; }
    public int ExistenciaMinima { get; init; }
    public bool Activo { get; init; }
    /// <summary>Con movimientos, el costo y el control de inventario ya no se editan.</summary>
    public bool TieneMovimientos { get; init; }
    [JsonIgnore] public long TotalFilas { get; init; }
}

public sealed class ArticuloGuardarRequest
{
    [StringLength(30, ErrorMessage = "El código no puede tener más de 30 caracteres.")]
    public string? Codigo { get; init; }

    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(150, ErrorMessage = "El nombre no puede tener más de 150 caracteres.")]
    public string Nombre { get; init; } = "";

    [StringLength(50, ErrorMessage = "La presentación no puede tener más de 50 caracteres.")]
    public string? Presentacion { get; init; }

    [Range(1, int.MaxValue, ErrorMessage = "Seleccione la categoría.")]
    public int CategoriaArticuloId { get; init; }

    [Range(1, int.MaxValue, ErrorMessage = "Seleccione el impuesto.")]
    public int ImpuestoId { get; init; }

    [Range(typeof(decimal), "0.01", "999999999999.99", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true,
        ErrorMessage = "El precio sin ISV debe ser mayor que 0.")]
    public decimal Precio { get; init; }

    [Range(typeof(decimal), "0", "999999999999", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true,
        ErrorMessage = "El costo promedio no puede ser negativo.")]
    public decimal CostoPromedio { get; init; }

    public bool ControlaInventario { get; init; }

    [Range(0, int.MaxValue, ErrorMessage = "La existencia mínima debe ser un número entero de 0 o más.")]
    public int ExistenciaMinima { get; init; }
}

/// <summary>Categorías activas e impuestos para el formulario de artículos (sin exigir MNT-04 ni MNT-05).</summary>
public sealed class OpcionesArticuloDto
{
    public IReadOnlyList<OpcionDto> Categorias { get; init; } = [];
    public IReadOnlyList<ImpuestoDto> Impuestos { get; init; } = [];
}

// ---------- MNT-01 Médicos ----------

public sealed class MedicoDto
{
    public int MedicoId { get; init; }
    public string? Titulo { get; init; }
    public string Nombre { get; init; } = "";
    /// <summary>Título y nombre, como se imprime: "Dra. Ana López".</summary>
    public string NombreMostrar { get; init; } = "";
    public string? Especialidad { get; init; }
    public string? NumeroColegiacion { get; init; }
    public string? Telefono { get; init; }
    public bool TieneFirma { get; init; }
    public bool TieneSello { get; init; }
    public bool Activo { get; init; }
    /// <summary>Usuario ligado (SEG-02), si hay.</summary>
    public int? UsuarioId { get; init; }
    public string? NombreUsuario { get; init; }
    /// <summary>data:image/...;base64. Solo en el detalle, no en el listado.</summary>
    public string? Firma { get; set; }
    public string? Sello { get; set; }
    [JsonIgnore] public long TotalFilas { get; init; }
}

public sealed class MedicoGuardarRequest
{
    [StringLength(20, ErrorMessage = "El título no puede tener más de 20 caracteres.")]
    public string? Titulo { get; init; }

    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(150, ErrorMessage = "El nombre no puede tener más de 150 caracteres.")]
    public string Nombre { get; init; } = "";

    [StringLength(100, ErrorMessage = "La especialidad no puede tener más de 100 caracteres.")]
    public string? Especialidad { get; init; }

    [StringLength(30, ErrorMessage = "El número de colegiación no puede tener más de 30 caracteres.")]
    public string? NumeroColegiacion { get; init; }

    [StringLength(50, ErrorMessage = "El teléfono no puede tener más de 50 caracteres.")]
    public string? Telefono { get; init; }
}

/// <summary>Médico activo que se puede ligar a un usuario en SEG-02 (sin exigir MNT-01).</summary>
public sealed class MedicoLigableDto
{
    public int MedicoId { get; init; }
    public string Nombre { get; init; } = "";
    /// <summary>Usuario al que ya está ligado, si hay.</summary>
    public int? UsuarioId { get; init; }
    public string? NombreUsuario { get; init; }
}

// ---------- MNT-06 Formas de pago ----------

public sealed class FormaPagoDto
{
    public int FormaPagoId { get; init; }
    public string Nombre { get; init; } = "";
    /// <summary>La que cuenta en la caja; no se desactiva (F3B-5).</summary>
    public bool EsEfectivo { get; init; }
    public bool Activo { get; init; }
    [JsonIgnore] public long TotalFilas { get; init; }
}

// ---------- MNT-07 Categorías de gasto ----------

public sealed class CategoriaGastoDto
{
    public int CategoriaGastoId { get; init; }
    public string? Codigo { get; init; }
    public string Nombre { get; init; } = "";
    /// <summary>Compras y consumo de insumos: no se editan ni se usan en gastos manuales (F3B-6).</summary>
    public bool EsSistema { get; init; }
    public bool Activo { get; init; }
    [JsonIgnore] public long TotalFilas { get; init; }
}

// ---------- MNT-08 Proveedores ----------

public sealed class ProveedorDto
{
    public int ProveedorId { get; init; }
    public string Nombre { get; init; } = "";
    public string? Rtn { get; init; }
    public string? Telefono { get; init; }
    public string? Contacto { get; init; }
    public bool Activo { get; init; }
    [JsonIgnore] public long TotalFilas { get; init; }
}

public sealed class ProveedorGuardarRequest
{
    [Required(ErrorMessage = "El nombre es obligatorio.")]
    [StringLength(150, ErrorMessage = "El nombre no puede tener más de 150 caracteres.")]
    public string Nombre { get; init; } = "";

    [RegularExpression("^[0-9]{14}$", ErrorMessage = "El RTN debe tener 14 dígitos, sin guiones.")]
    public string? Rtn { get; init; }

    [StringLength(50, ErrorMessage = "El teléfono no puede tener más de 50 caracteres.")]
    public string? Telefono { get; init; }

    [StringLength(150, ErrorMessage = "El contacto no puede tener más de 150 caracteres.")]
    public string? Contacto { get; init; }
}
