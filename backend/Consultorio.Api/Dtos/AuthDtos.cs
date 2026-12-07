using System.ComponentModel.DataAnnotations;

namespace Consultorio.Api.Dtos;

public sealed class LoginRequest
{
    [Required(ErrorMessage = "El usuario es obligatorio.")]
    [StringLength(50, ErrorMessage = "El usuario no puede tener más de 50 caracteres.")]
    public string NombreUsuario { get; init; } = "";

    [Required(ErrorMessage = "La contraseña es obligatoria.")]
    [StringLength(200, ErrorMessage = "La contraseña no puede tener más de 200 caracteres.")]
    public string Contrasena { get; init; } = "";
}

public sealed class UsuarioActualDto
{
    public int UsuarioId { get; init; }
    public string NombreUsuario { get; init; } = "";
    public string NombreCompleto { get; init; } = "";
    public string? Correo { get; init; }
    public int RolId { get; init; }
    public string Rol { get; init; } = "";
    public bool EsAdministrador { get; init; }
    public bool DebeCambiarContrasena { get; init; }
}

public sealed class LoginResponse
{
    public string Token { get; init; } = "";
    public DateTime ExpiraEn { get; init; }
    public UsuarioActualDto Usuario { get; init; } = new();
}
