using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Consultorio.Api.Auth;

public static class ClaimsConsultorio
{
    public const string UsuarioId = "uid";
    public const string NombreUsuario = "usr";
    public const string RolId = "rid";
    public const string Rol = "rol";
    public const string VersionSesion = "ver";
    /// <summary>Sucursal activa de la sesión (Fase 4C). La API la verifica en la base en cada petición.</summary>
    public const string Sucursal = "suc";
}

public interface ITokenService
{
    (string Token, DateTime ExpiraEn) Generar(int usuarioId, string nombreUsuario, int rolId, string rol, int versionSesion,
        int sucursalId);
}

public sealed class TokenService(IOptions<JwtOptions> opciones, TimeProvider reloj) : ITokenService
{
    private readonly JwtOptions _opt = opciones.Value;

    public (string Token, DateTime ExpiraEn) Generar(int usuarioId, string nombreUsuario, int rolId, string rol, int versionSesion,
        int sucursalId)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var expira = ahora.AddHours(_opt.HorasExpiracion);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _opt.Issuer,
            Audience = _opt.Audience,
            IssuedAt = ahora,
            NotBefore = ahora,
            Expires = expira,
            SigningCredentials = new SigningCredentials(CrearClave(_opt.Clave), SecurityAlgorithms.HmacSha256),
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, usuarioId.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
                new Claim(ClaimsConsultorio.UsuarioId, usuarioId.ToString()),
                new Claim(ClaimsConsultorio.NombreUsuario, nombreUsuario),
                new Claim(ClaimsConsultorio.RolId, rolId.ToString()),
                new Claim(ClaimsConsultorio.Rol, rol),
                new Claim(ClaimsConsultorio.VersionSesion, versionSesion.ToString()),
                new Claim(ClaimsConsultorio.Sucursal, sucursalId.ToString())
            ])
        };

        return (new JsonWebTokenHandler().CreateToken(descriptor), expira);
    }

    public static SymmetricSecurityKey CrearClave(string clave)
    {
        var bytes = Encoding.UTF8.GetBytes(clave ?? "");
        if (bytes.Length < 32)
            throw new InvalidOperationException(
                "La clave JWT (Jwt:Clave) no está configurada o tiene menos de 32 bytes. " +
                "En Render, defina la variable Jwt__Clave del servicio.");
        return new SymmetricSecurityKey(bytes);
    }
}
