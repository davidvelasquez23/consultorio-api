using System.ComponentModel.DataAnnotations;

namespace Consultorio.Api.Dtos;

// ---------- SEG-02 Usuarios ----------

public sealed class UsuarioDto
{
    public int UsuarioId { get; init; }
    public string NombreUsuario { get; init; } = "";
    public string NombreCompleto { get; init; } = "";
    public string? Correo { get; init; }
    public int RolId { get; init; }
    public string Rol { get; init; } = "";
    public bool Activo { get; init; }
    public bool DebeCambiarContrasena { get; init; }
    public bool Bloqueado { get; init; }
    public DateTime? FechaUltimoAcceso { get; init; }
    /// <summary>Médico ligado (MNT-01), si hay.</summary>
    public int? MedicoId { get; init; }
    public string? Medico { get; init; }
    /// <summary>Sucursales asignadas y activas (Fase 4C). El administrador tiene todas sin asignarlas.</summary>
    public IReadOnlyList<int> SucursalIds { get; init; } = [];
}

public sealed class UsuarioCrearRequest
{
    [Required(ErrorMessage = "El usuario es obligatorio.")]
    [RegularExpression("^[A-Za-z0-9._-]{3,50}$",
        ErrorMessage = "El usuario debe tener de 3 a 50 caracteres: letras sin tildes, números, punto, guion o guion bajo.")]
    public string NombreUsuario { get; init; } = "";

    [Required(ErrorMessage = "El nombre completo es obligatorio.")]
    [StringLength(150, ErrorMessage = "El nombre completo no puede tener más de 150 caracteres.")]
    public string NombreCompleto { get; init; } = "";

    [EmailAddress(ErrorMessage = "El correo no tiene un formato válido.")]
    [StringLength(150, ErrorMessage = "El correo no puede tener más de 150 caracteres.")]
    public string? Correo { get; init; }

    [Range(1, int.MaxValue, ErrorMessage = "Seleccione el rol.")]
    public int RolId { get; init; }

    /// <summary>Médico ligado (opcional). Un médico se liga a un solo usuario y debe estar activo.</summary>
    [Range(1, int.MaxValue, ErrorMessage = "El médico no es válido.")]
    public int? MedicoId { get; init; }

    /// <summary>
    /// Sucursales del usuario (Fase 4C). Sin enviarlas, con una sola sucursal activa se asigna esa; con varias
    /// hay que elegir al menos una (51013).
    /// </summary>
    public int[]? SucursalIds { get; init; }
}

public sealed class UsuarioEditarRequest
{
    [Required(ErrorMessage = "El nombre completo es obligatorio.")]
    [StringLength(150, ErrorMessage = "El nombre completo no puede tener más de 150 caracteres.")]
    public string NombreCompleto { get; init; } = "";

    [EmailAddress(ErrorMessage = "El correo no tiene un formato válido.")]
    [StringLength(150, ErrorMessage = "El correo no puede tener más de 150 caracteres.")]
    public string? Correo { get; init; }

    [Range(1, int.MaxValue, ErrorMessage = "Seleccione el rol.")]
    public int RolId { get; init; }

    /// <summary>Médico ligado (opcional). Un médico se liga a un solo usuario y debe estar activo.</summary>
    [Range(1, int.MaxValue, ErrorMessage = "El médico no es válido.")]
    public int? MedicoId { get; init; }

    /// <summary>
    /// Sucursales del usuario (Fase 4C). Sin enviarlas, con una sola sucursal activa se asigna esa; con varias
    /// hay que elegir al menos una (51013).
    /// </summary>
    public int[]? SucursalIds { get; init; }
}

public sealed class EstadoRequest
{
    public bool Activo { get; init; }
}

/// <summary>Contraseña temporal: se muestra una sola vez al administrador (F2-3).</summary>
public sealed class ContrasenaTemporalDto
{
    public int UsuarioId { get; init; }
    public string NombreUsuario { get; init; } = "";
    public string ContrasenaTemporal { get; init; } = "";
}

public sealed class OpcionDto
{
    public int Id { get; init; }
    public string Nombre { get; init; } = "";
    public bool Activo { get; init; } = true;
}

// ---------- SEG-03 Roles ----------

public sealed class RolDto
{
    public int RolId { get; init; }
    public string Nombre { get; init; } = "";
    public string? Descripcion { get; init; }
    public bool EsSistema { get; init; }
    public bool Activo { get; init; }
    public long UsuariosActivos { get; init; }
    public long UsuariosTotal { get; init; }
}

public sealed class RolGuardarRequest
{
    [Required(ErrorMessage = "El nombre del rol es obligatorio.")]
    [StringLength(50, ErrorMessage = "El nombre del rol no puede tener más de 50 caracteres.")]
    public string Nombre { get; init; } = "";

    [StringLength(200, ErrorMessage = "La descripción no puede tener más de 200 caracteres.")]
    public string? Descripcion { get; init; }
}

// ---------- SEG-04 Permisos ----------

public sealed class PantallaDto
{
    public string ModuloCodigo { get; init; } = "";
    public string ModuloNombre { get; init; } = "";
    public string Codigo { get; init; } = "";
    public string Nombre { get; init; } = "";
    public bool Habilitada { get; init; }
    public IReadOnlyList<string> Acciones { get; init; } = [];
}

public sealed class MatrizPermisosDto
{
    public IReadOnlyList<RolDto> Roles { get; init; } = [];
    public IReadOnlyList<PantallaDto> Pantallas { get; init; } = [];
}

public sealed class PermisoDto
{
    [Required] public string Pantalla { get; init; } = "";
    [Required] public string Accion { get; init; } = "";
}

public sealed class PermisosRolDto
{
    public int RolId { get; init; }
    public bool EsSistema { get; init; }
    public IReadOnlyList<PermisoDto> Permisos { get; init; } = [];
}

public sealed class GuardarPermisosRequest
{
    [Required(ErrorMessage = "Debe enviar la lista de permisos.")]
    public List<PermisoDto> Permisos { get; init; } = [];
}

// ---------- Menú ----------

public sealed class MenuModuloDto
{
    public string Codigo { get; init; } = "";
    public string Nombre { get; init; } = "";
    public IReadOnlyList<MenuPantallaDto> Pantallas { get; init; } = [];
}

public sealed class MenuPantallaDto
{
    public string Codigo { get; init; } = "";
    public string Nombre { get; init; } = "";
    public string Ruta { get; init; } = "";
    public IReadOnlyList<string> Acciones { get; init; } = [];
}

// ---------- SEG-06 Bitácora ----------

public sealed class BitacoraDto
{
    public long BitacoraId { get; init; }
    public string Fecha { get; init; } = "";
    public int? UsuarioId { get; init; }
    public string? NombreUsuario { get; init; }
    public string? Pantalla { get; init; }
    public string Accion { get; init; } = "";
    public string? Entidad { get; init; }
    public long? EntidadId { get; init; }
    public System.Text.Json.JsonElement? Detalle { get; init; }
    public string? DireccionIp { get; init; }
}

public sealed class BitacoraFiltrosDto
{
    public IReadOnlyList<OpcionDto> Usuarios { get; init; } = [];
    public IReadOnlyList<PantallaDto> Pantallas { get; init; } = [];
    public IReadOnlyList<string> Acciones { get; init; } = [];
}

// ---------- SEG-05 Cambio de contraseña ----------

public sealed class CambiarContrasenaRequest
{
    [Required(ErrorMessage = "La contraseña actual es obligatoria.")]
    public string ContrasenaActual { get; init; } = "";

    [Required(ErrorMessage = "La contraseña nueva es obligatoria.")]
    public string ContrasenaNueva { get; init; } = "";
}
