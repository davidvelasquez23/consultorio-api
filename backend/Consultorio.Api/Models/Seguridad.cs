namespace Consultorio.Api.Models;

/// <summary>Fila de seg.fn_login_obtener_usuario (incluye el hash).</summary>
public sealed class UsuarioLogin
{
    public int UsuarioId { get; init; }
    public string NombreUsuario { get; init; } = "";
    public string NombreCompleto { get; init; } = "";
    public string? Correo { get; init; }
    public string ContrasenaHash { get; init; } = "";
    public int RolId { get; init; }
    public string RolNombre { get; init; } = "";
    public bool Activo { get; init; }
    public bool RolActivo { get; init; }
    public bool DebeCambiarContrasena { get; init; }
    public int VersionSesion { get; init; }
    public DateTime? BloqueadoHasta { get; init; }
    public bool EstaBloqueado { get; init; }
}

/// <summary>Fila de seg.fn_login_registrar_fallo.</summary>
public sealed class ResultadoIntentoFallido
{
    public int IntentosFallidos { get; init; }
    public DateTime? BloqueadoHasta { get; init; }
}

/// <summary>Fila de seg.fn_usuario_obtener_actual.</summary>
public sealed class UsuarioActual
{
    public int UsuarioId { get; init; }
    public string NombreUsuario { get; init; } = "";
    public string NombreCompleto { get; init; } = "";
    public string? Correo { get; init; }
    public int RolId { get; init; }
    public string RolNombre { get; init; } = "";
    public bool EsAdministrador { get; init; }
    public bool DebeCambiarContrasena { get; init; }
}

/// <summary>Códigos de pantalla y acciones de bitácora del login.</summary>
public static class CodigosSeguridad
{
    public const string PantallaLogin = "SEG-01";

    public const string BitacoraLoginFallido = "LOGIN_FALLIDO";
    public const string BitacoraLoginBloqueado = "LOGIN_BLOQUEADO";
}

/// <summary>Fila de seg.fn_usuario_sucursales: sucursal en que puede trabajar el usuario.</summary>
public sealed class SucursalUsuarioFila
{
    public int SucursalId { get; init; }
    public string Codigo { get; init; } = "";
    public string Nombre { get; init; } = "";
    public bool Ultima { get; init; }
}

/// <summary>Fila de seg.fn_sesion_obtener.</summary>
public sealed class SesionDb
{
    public bool Valida { get; init; }
    public int RolId { get; init; }
    public bool DebeCambiarContrasena { get; init; }
    public bool EsAdministrador { get; init; }
}

/// <summary>Fila de seg.fn_usuario_listar / seg.fn_usuario_obtener.</summary>
public sealed class UsuarioFila
{
    public int UsuarioId { get; init; }
    public string NombreUsuario { get; init; } = "";
    public string NombreCompleto { get; init; } = "";
    public string? Correo { get; init; }
    public int RolId { get; init; }
    public string RolNombre { get; init; } = "";
    public bool Activo { get; init; }
    public bool DebeCambiarContrasena { get; init; }
    public bool Bloqueado { get; init; }
    public DateTime? FechaUltimoAcceso { get; init; }
    public long TotalFilas { get; init; }
}

/// <summary>Fila de seg.fn_rol_listar.</summary>
public sealed class RolFila
{
    public int RolId { get; init; }
    public string Nombre { get; init; } = "";
    public string? Descripcion { get; init; }
    public bool EsSistema { get; init; }
    public bool Activo { get; init; }
    public long UsuariosActivos { get; init; }
    public long UsuariosTotal { get; init; }
}

/// <summary>Fila de seg.fn_pantalla_listar y de seg.fn_menu.</summary>
public sealed class PantallaFila
{
    public string ModuloCodigo { get; init; } = "";
    public string ModuloNombre { get; init; } = "";
    public string PantallaCodigo { get; init; } = "";
    public string PantallaNombre { get; init; } = "";
    public string? Ruta { get; init; }
    public bool Habilitada { get; init; }
    public string[] Acciones { get; init; } = [];
}

/// <summary>Fila de seg.fn_permisos_rol.</summary>
public sealed class PermisoFila
{
    public string PantallaCodigo { get; init; } = "";
    public string Accion { get; init; } = "";
}

/// <summary>Fila de seg.fn_bitacora_listar.</summary>
public sealed class BitacoraFila
{
    public long BitacoraId { get; init; }
    public DateTime Fecha { get; init; }
    public int? UsuarioId { get; init; }
    public string? NombreUsuario { get; init; }
    public string? PantallaCodigo { get; init; }
    public string Accion { get; init; } = "";
    public string? Entidad { get; init; }
    public long? EntidadId { get; init; }
    public string? Detalle { get; init; }
    public string? DireccionIp { get; init; }
    public long TotalFilas { get; init; }
}
