using System.Text.Json;
using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;
using Consultorio.Api.Repositories;
using Microsoft.Extensions.Options;

namespace Consultorio.Api.Services;

public interface IAuthService
{
    Task<LoginResponse> LoginAsync(LoginRequest request, string? direccionIp);
}

/// <summary>
/// SEG-01. Reglas del login:
/// - Usuario inexistente o contraseña incorrecta: mismo mensaje genérico (no revela qué usuarios existen).
/// - Cuenta bloqueada: se rechaza sin verificar la contraseña.
/// - Contraseña incorrecta de un usuario activo: suma intento; al llegar al máximo se bloquea (lo decide la base).
/// - Usuario o rol inactivo: solo se informa si la contraseña es correcta.
/// - Todo queda en la bitácora: LOGIN, LOGIN_FALLIDO, LOGIN_BLOQUEADO.
/// </summary>
public sealed class AuthService(
    IUsuarioRepository usuarios,
    IBitacoraRepository bitacora,
    IContrasenaHasher hasher,
    ITokenService tokens,
    IOptions<SeguridadOptions> opciones) : IAuthService
{
    public const string MsgCredencialesInvalidas = "Usuario o contraseña incorrectos.";
    public const string MsgUsuarioInactivo = "El usuario está inactivo. Contacte al administrador.";
    public const string MsgRolInactivo = "El rol asignado al usuario está inactivo. Contacte al administrador.";

    private readonly SeguridadOptions _opt = opciones.Value;

    public async Task<LoginResponse> LoginAsync(LoginRequest request, string? direccionIp)
    {
        var nombreUsuario = (request.NombreUsuario ?? "").Trim();
        var contrasena = request.Contrasena ?? "";

        if (nombreUsuario.Length == 0 || contrasena.Length == 0)
            throw new ReglaNegocioException("Ingrese el usuario y la contraseña.");

        var usuario = await usuarios.ObtenerParaLoginAsync(nombreUsuario);

        // 1. Usuario inexistente
        if (usuario is null)
        {
            hasher.VerificarFicticio(contrasena);
            await RegistrarBitacoraAsync(null, CodigosSeguridad.BitacoraLoginFallido, direccionIp,
                new { motivo = "USUARIO_NO_EXISTE", nombreUsuario });
            throw new ReglaNegocioException(MsgCredencialesInvalidas, StatusCodes.Status401Unauthorized);
        }

        // 2. Cuenta bloqueada: no se verifica la contraseña
        if (usuario.EstaBloqueado)
        {
            await RegistrarBitacoraAsync(usuario.UsuarioId, CodigosSeguridad.BitacoraLoginBloqueado, direccionIp,
                new { motivo = "INTENTO_DURANTE_BLOQUEO", bloqueadoHasta = usuario.BloqueadoHasta });
            throw Bloqueada(usuario.BloqueadoHasta);
        }

        // 3. Contraseña incorrecta
        if (!hasher.Verificar(contrasena, usuario.ContrasenaHash))
        {
            if (!usuario.Activo || !usuario.RolActivo)
            {
                // Usuario o rol inactivo: no se cuentan intentos, solo se registra
                await RegistrarBitacoraAsync(usuario.UsuarioId, CodigosSeguridad.BitacoraLoginFallido, direccionIp,
                    new { motivo = usuario.Activo ? "ROL_INACTIVO" : "USUARIO_INACTIVO", contrasenaCorrecta = false });
                throw new ReglaNegocioException(MsgCredencialesInvalidas, StatusCodes.Status401Unauthorized);
            }

            var resultado = await usuarios.RegistrarIntentoFallidoAsync(
                usuario.UsuarioId, _opt.MaxIntentosFallidos, _opt.MinutosBloqueo, direccionIp);

            if (resultado.BloqueadoHasta is not null)
                throw Bloqueada(resultado.BloqueadoHasta);

            throw new ReglaNegocioException(MsgCredencialesInvalidas, StatusCodes.Status401Unauthorized);
        }

        // 4. Contraseña correcta pero usuario o rol inactivo
        if (!usuario.Activo || !usuario.RolActivo)
        {
            await RegistrarBitacoraAsync(usuario.UsuarioId, CodigosSeguridad.BitacoraLoginFallido, direccionIp,
                new { motivo = usuario.Activo ? "ROL_INACTIVO" : "USUARIO_INACTIVO", contrasenaCorrecta = true });
            throw new ReglaNegocioException(usuario.Activo ? MsgRolInactivo : MsgUsuarioInactivo,
                StatusCodes.Status403Forbidden);
        }

        // 5. Login exitoso
        await usuarios.RegistrarAccesoAsync(usuario.UsuarioId, direccionIp);
        var (token, expira) = tokens.Generar(usuario.UsuarioId, usuario.NombreUsuario, usuario.RolId,
            usuario.RolNombre, usuario.VersionSesion);

        return new LoginResponse
        {
            Token = token,
            ExpiraEn = expira,
            Usuario = new UsuarioActualDto
            {
                UsuarioId = usuario.UsuarioId,
                NombreUsuario = usuario.NombreUsuario,
                NombreCompleto = usuario.NombreCompleto,
                Correo = usuario.Correo,
                RolId = usuario.RolId,
                Rol = usuario.RolNombre,
                DebeCambiarContrasena = usuario.DebeCambiarContrasena
            }
        };
    }

    private static ReglaNegocioException Bloqueada(DateTime? hasta) =>
        new(hasta is null
                ? "La cuenta está bloqueada temporalmente por intentos fallidos."
                : $"La cuenta está bloqueada por intentos fallidos. Intente de nuevo después de las {hasta:HH:mm}.",
            StatusCodes.Status423Locked);

    private Task RegistrarBitacoraAsync(int? usuarioId, string accion, string? ip, object detalle) =>
        bitacora.RegistrarAsync(new RegistroBitacora
        {
            UsuarioId = usuarioId,
            PantallaCodigo = CodigosSeguridad.PantallaLogin,
            Accion = accion,
            Entidad = "seg.Usuario",
            EntidadId = usuarioId,
            Detalle = JsonSerializer.Serialize(detalle, ErrorHandlingMiddleware.JsonOptions),
            DireccionIp = ip
        });
}
