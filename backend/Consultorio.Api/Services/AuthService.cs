using System.Text.Json;
using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;
using Consultorio.Api.Repositories;

namespace Consultorio.Api.Services;

public interface IAuthService
{
    Task<LoginResponse> LoginAsync(LoginRequest request, string? direccionIp);
    Task<UsuarioActualDto> ObtenerActualAsync(int usuarioId);
    Task<LoginResponse> CambiarContrasenaAsync(int usuarioId, CambiarContrasenaRequest request, string? direccionIp);
}

/// <summary>
/// SEG-01. Reglas del login (especificación §4.1):
/// - Usuario inexistente o contraseña incorrecta: mismo mensaje y mismo HTTP (401).
/// - Cuenta bloqueada: 423, sin verificar la contraseña.
/// - Contraseña incorrecta de un usuario activo: la base suma el intento; al 5.º bloquea 15 minutos (423).
/// - Login exitoso: la base reinicia el contador.
/// - Usuario o rol inactivo: solo se informa si la contraseña es correcta (403).
/// - Todo queda en la bitácora: LOGIN, LOGIN_FALLIDO, LOGIN_BLOQUEADO.
/// </summary>
public sealed class AuthService(IUsuarioRepository usuarios, IContrasenaHasher hasher, ITokenService tokens) : IAuthService
{
    public const string MsgCredencialesInvalidas = "Usuario o contraseña incorrectos.";
    public const string MsgUsuarioInactivo = "El usuario está inactivo. Contacte al administrador.";
    public const string MsgRolInactivo = "El rol asignado al usuario está inactivo. Contacte al administrador.";

    public async Task<LoginResponse> LoginAsync(LoginRequest request, string? direccionIp)
    {
        var nombreUsuario = (request.NombreUsuario ?? "").Trim();
        var contrasena = request.Contrasena ?? "";

        if (nombreUsuario.Length == 0 || contrasena.Length == 0)
            throw new ReglaNegocioException("Ingrese el usuario y la contraseña.", StatusCodes.Status400BadRequest);

        var usuario = await usuarios.ObtenerParaLoginAsync(nombreUsuario);

        // 1. Usuario inexistente: se verifica contra un hash ficticio para que tarde lo mismo
        if (usuario is null)
        {
            hasher.VerificarFicticio(contrasena);
            await BitacoraAsync(null, CodigosSeguridad.BitacoraLoginFallido, direccionIp,
                new { motivo = "USUARIO_NO_EXISTE", nombreUsuario });
            throw CredencialesInvalidas();
        }

        // 2. Cuenta bloqueada: no se verifica la contraseña
        if (usuario.EstaBloqueado)
        {
            await BitacoraAsync(usuario.UsuarioId, CodigosSeguridad.BitacoraLoginBloqueado, direccionIp,
                new { motivo = "INTENTO_DURANTE_BLOQUEO", bloqueadoHasta = usuario.BloqueadoHasta });
            throw Bloqueada(usuario.BloqueadoHasta);
        }

        var inactivo = !usuario.Activo || !usuario.RolActivo;
        var motivoInactivo = usuario.Activo ? "ROL_INACTIVO" : "USUARIO_INACTIVO";

        // 3. Contraseña incorrecta
        if (!hasher.Verificar(contrasena, usuario.ContrasenaHash))
        {
            if (inactivo)
            {
                // Usuario o rol inactivo: no se cuentan intentos, solo se registra
                await BitacoraAsync(usuario.UsuarioId, CodigosSeguridad.BitacoraLoginFallido, direccionIp,
                    new { motivo = motivoInactivo, contrasenaCorrecta = false });
                throw CredencialesInvalidas();
            }

            var fallo = await usuarios.RegistrarFalloAsync(usuario.UsuarioId, direccionIp);
            if (fallo.BloqueadoHasta is not null) throw Bloqueada(fallo.BloqueadoHasta);
            throw CredencialesInvalidas();
        }

        // 4. Contraseña correcta, pero usuario o rol inactivo
        if (inactivo)
        {
            await BitacoraAsync(usuario.UsuarioId, CodigosSeguridad.BitacoraLoginFallido, direccionIp,
                new { motivo = motivoInactivo, contrasenaCorrecta = true });
            throw new ReglaNegocioException(usuario.Activo ? MsgRolInactivo : MsgUsuarioInactivo,
                StatusCodes.Status403Forbidden);
        }

        // 5. Login exitoso (la base reinicia el contador; si otra petición bloqueó la cuenta, lanza 51002)
        await usuarios.RegistrarExitoAsync(usuario.UsuarioId, direccionIp);
        var (token, expira) = tokens.Generar(usuario.UsuarioId, usuario.NombreUsuario, usuario.RolId,
            usuario.RolNombre, usuario.VersionSesion);

        return new LoginResponse
        {
            Token = token,
            ExpiraEn = expira,
            Usuario = await ObtenerActualAsync(usuario.UsuarioId)
        };
    }

    public async Task<UsuarioActualDto> ObtenerActualAsync(int usuarioId)
    {
        var u = await usuarios.ObtenerActualAsync(usuarioId)
                ?? throw new ReglaNegocioException("El usuario no existe.", StatusCodes.Status404NotFound);
        return new UsuarioActualDto
        {
            UsuarioId = u.UsuarioId,
            NombreUsuario = u.NombreUsuario,
            NombreCompleto = u.NombreCompleto,
            Correo = u.Correo,
            RolId = u.RolId,
            Rol = u.RolNombre,
            EsAdministrador = u.EsAdministrador,
            DebeCambiarContrasena = u.DebeCambiarContrasena
        };
    }

    /// <summary>
    /// SEG-05: verifica la actual, aplica la política (8+, mayúscula, minúscula, número, distinta
    /// de la actual). La base sube version_sesion: el token anterior y las demás sesiones dejan de
    /// valer. Devuelve un token nuevo.
    /// </summary>
    public async Task<LoginResponse> CambiarContrasenaAsync(int usuarioId, CambiarContrasenaRequest request,
        string? direccionIp)
    {
        var hashActual = await usuarios.ObtenerHashAsync(usuarioId)
                         ?? throw new ReglaNegocioException("El usuario no existe.", StatusCodes.Status404NotFound);

        if (!hasher.Verificar(request.ContrasenaActual ?? "", hashActual))
            throw new ReglaNegocioException(MsgContrasenaActualIncorrecta);

        var errores = PoliticaContrasena.Validar(request.ContrasenaNueva);
        if (errores.Count > 0)
            throw new ReglaNegocioException(MsgPoliticaContrasena, StatusCodes.Status422UnprocessableEntity, errores);

        if (hasher.Verificar(request.ContrasenaNueva, hashActual))
            throw new ReglaNegocioException(MsgContrasenaIgual);

        var version = await usuarios.CambiarContrasenaAsync(usuarioId, hasher.Hash(request.ContrasenaNueva), direccionIp);
        var u = await ObtenerActualAsync(usuarioId);
        var (token, expira) = tokens.Generar(u.UsuarioId, u.NombreUsuario, u.RolId, u.Rol, version);
        return new LoginResponse { Token = token, ExpiraEn = expira, Usuario = u };
    }

    public const string MsgContrasenaActualIncorrecta = "La contraseña actual no es correcta.";
    public const string MsgPoliticaContrasena = "La contraseña nueva no cumple la política de contraseñas.";
    public const string MsgContrasenaIgual = "La contraseña nueva debe ser distinta de la actual.";

    private static ReglaNegocioException CredencialesInvalidas() =>
        new(MsgCredencialesInvalidas, StatusCodes.Status401Unauthorized);

    /// <summary>bloqueado_hasta viene de la base en hora de Honduras.</summary>
    private static ReglaNegocioException Bloqueada(DateTime? hasta) =>
        new(hasta is null
                ? "La cuenta está bloqueada temporalmente por intentos fallidos."
                : $"La cuenta está bloqueada por intentos fallidos. Intente de nuevo después de las {hasta:HH:mm}.",
            StatusCodes.Status423Locked);

    private Task BitacoraAsync(int? usuarioId, string accion, string? ip, object detalle) =>
        usuarios.RegistrarBitacoraAsync(usuarioId, CodigosSeguridad.PantallaLogin, accion,
            JsonSerializer.Serialize(detalle, ErrorHandlingMiddleware.JsonOptions), ip);
}
