namespace Consultorio.Api.Auth;

public sealed class JwtOptions
{
    public const string Seccion = "Jwt";

    public string Issuer { get; set; } = "Consultorio.Api";
    public string Audience { get; set; } = "Consultorio.Web";
    public int HorasExpiracion { get; set; } = 8;

    /// <summary>
    /// Clave de firma HMAC-SHA256 (mínimo 32 bytes). En Render: variable Jwt__Clave del servicio.
    /// En desarrollo local, si falta, la API genera una clave temporal al arrancar.
    /// Nunca se guarda en el repositorio.
    /// </summary>
    public string Clave { get; set; } = "";
}

/// <summary>Límite de peticiones por IP en el login.</summary>
public sealed class LimiteLoginOptions
{
    public const string Seccion = "LimiteLogin";

    public int PeticionesPorMinuto { get; set; } = 10;
}
