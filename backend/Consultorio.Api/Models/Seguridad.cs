namespace Consultorio.Api.Models;

/// <summary>Resultado de seg.usp_Usuario_ObtenerParaLogin (incluye el hash).</summary>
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
    public int VersionSesion { get; init; } = 1;
    public int IntentosFallidos { get; init; }
    public DateTime? BloqueadoHasta { get; init; }
    public bool EstaBloqueado { get; init; }
}

/// <summary>Resultado de seg.usp_Usuario_RegistrarIntentoFallido.</summary>
public sealed class ResultadoIntentoFallido
{
    public int IntentosFallidos { get; init; }
    public DateTime? BloqueadoHasta { get; init; }
}

/// <summary>Datos para seg.usp_Bitacora_Registrar.</summary>
public sealed class RegistroBitacora
{
    public int? UsuarioId { get; init; }
    public string? PantallaCodigo { get; init; }
    public required string Accion { get; init; }
    public string? Entidad { get; init; }
    public long? EntidadId { get; init; }
    public string? Detalle { get; init; }
    public string? DireccionIp { get; init; }
}

/// <summary>Códigos usados en la bitácora del login.</summary>
public static class CodigosSeguridad
{
    public const string PantallaLogin = "SEG-01";

    public const string BitacoraLogin = "LOGIN";
    public const string BitacoraLoginFallido = "LOGIN_FALLIDO";
    public const string BitacoraLoginBloqueado = "LOGIN_BLOQUEADO";
}
