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

    /// <summary>
    /// Sucursal elegida (Fase 4C). Solo hace falta si el usuario tiene varias: sin ella, el login
    /// responde <see cref="LoginResponse.RequiereSucursal"/> con la lista y el cliente lo repite.
    /// </summary>
    [Range(1, int.MaxValue, ErrorMessage = "La sucursal no es válida.")]
    public int? SucursalId { get; init; }
}

public sealed class CambiarSucursalRequest
{
    [Range(1, int.MaxValue, ErrorMessage = "Elija la sucursal.")]
    public int SucursalId { get; init; }
}

/// <summary>Sucursal en que puede trabajar el usuario.</summary>
public sealed class SucursalOpcionDto
{
    public int SucursalId { get; init; }
    public string Codigo { get; init; } = "";
    public string Nombre { get; init; } = "";
    /// <summary>La última en que entró: preseleccionada en el login.</summary>
    public bool Ultima { get; init; }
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

    /// <summary>Sucursal de la sesión.</summary>
    public SucursalOpcionDto? Sucursal { get; init; }
    /// <summary>Sucursales en que puede trabajar.</summary>
    public IReadOnlyList<SucursalOpcionDto> Sucursales { get; init; } = [];
    /// <summary>Tiene más de una: la interfaz muestra el selector de sucursal.</summary>
    public bool VariasSucursales => Sucursales.Count > 1;
}

public sealed class LoginResponse
{
    /// <summary>Vacío cuando <see cref="RequiereSucursal"/>.</summary>
    public string Token { get; init; } = "";
    public DateTime? ExpiraEn { get; init; }
    public UsuarioActualDto? Usuario { get; init; }

    /// <summary>
    /// La contraseña es correcta pero el usuario tiene varias sucursales: debe elegir una de
    /// <see cref="Sucursales"/> y repetir el login con ella. No hay token todavía.
    /// </summary>
    public bool RequiereSucursal { get; init; }
    public IReadOnlyList<SucursalOpcionDto>? Sucursales { get; init; }
}
