namespace Consultorio.Api.Auth;

public sealed class JwtOptions
{
    public const string Seccion = "Jwt";

    public string Issuer { get; set; } = "Consultorio.Api";
    public string Audience { get; set; } = "Consultorio.Web";
    public int HorasExpiracion { get; set; } = 8;

    /// <summary>Clave de firma HMAC-SHA256 (mínimo 32 bytes). Se guarda en el .env (Jwt__Clave), nunca en el repositorio.</summary>
    public string Clave { get; set; } = "";
}

public sealed class SeguridadOptions
{
    public const string Seccion = "Seguridad";

    public int MaxIntentosFallidos { get; set; } = 5;
    public int MinutosBloqueo { get; set; } = 15;
}
