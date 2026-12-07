using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Repositories;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;

namespace Consultorio.Api.Auth;

/// <summary>
/// JWT, autorización y límite de peticiones del login.
/// - Todo endpoint exige token salvo los marcados con [AllowAnonymous].
/// - En cada petición con token se verifica en la base que el usuario y el rol sigan activos y
///   que la versión de sesión del token sea la vigente, y que su sucursal siga asignada y activa
///   (seg.fn_sesion_obtener). El rol y si debe
///   cambiar la contraseña se toman de la base (<see cref="SesionActual"/>), no del token.
/// </summary>
public static class Seguridad
{
    public const string PoliticaLimiteLogin = "login";

    public const string MsgSesionInvalida = "La sesión expiró o ya no es válida. Inicie sesión de nuevo.";
    public const string MsgSinPermiso = "No tiene permiso para realizar esta acción.";
    public const string MsgDebeCambiarContrasena = "Debe cambiar su contraseña antes de continuar.";
    public const string MsgDemasiadosIntentos = "Demasiados intentos de ingreso desde este equipo. Espere un minuto e intente de nuevo.";

    public static IServiceCollection AgregarSeguridad(this IServiceCollection services, IConfiguration configuration,
        IHostEnvironment entorno)
    {
        var jwt = configuration.GetSection(JwtOptions.Seccion).Get<JwtOptions>() ?? new JwtOptions();

        // En desarrollo local, sin clave configurada, se usa una temporal: los tokens se invalidan al reiniciar.
        if (string.IsNullOrWhiteSpace(jwt.Clave) && entorno.IsDevelopment())
            jwt.Clave = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

        var clave = TokenService.CrearClave(jwt.Clave); // falla al arrancar si no hay clave válida
        services.Configure<JwtOptions>(o =>
        {
            o.Issuer = jwt.Issuer;
            o.Audience = jwt.Audience;
            o.HorasExpiracion = jwt.HorasExpiracion;
            o.Clave = jwt.Clave;
        });

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.MapInboundClaims = false;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = clave,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromMinutes(1)
                };
                o.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async ctx =>
                    {
                        var principal = ctx.Principal!;
                        if (!int.TryParse(principal.FindFirst(ClaimsConsultorio.UsuarioId)?.Value, out var usuarioId) ||
                            !int.TryParse(principal.FindFirst(ClaimsConsultorio.VersionSesion)?.Value, out var version) ||
                            !int.TryParse(principal.FindFirst(ClaimsConsultorio.Sucursal)?.Value, out var sucursalId))
                        {
                            ctx.Fail("Token sin usuario, sin versión de sesión o sin sucursal.");
                            return;
                        }

                        var usuarios = ctx.HttpContext.RequestServices.GetRequiredService<IUsuarioRepository>();
                        var sesion = await usuarios.ObtenerSesionAsync(usuarioId, version, sucursalId);
                        if (sesion is not { Valida: true })
                        {
                            ctx.Fail("Sesión no vigente.");
                            return;
                        }

                        new SesionActual(usuarioId, sesion.RolId, sesion.DebeCambiarContrasena, sesion.EsAdministrador, sucursalId)
                            .Guardar(ctx.HttpContext);
                    },
                    OnChallenge = async ctx =>
                    {
                        ctx.HandleResponse();
                        await ErrorHandlingMiddleware.EscribirAsync(ctx.HttpContext,
                            StatusCodes.Status401Unauthorized, ApiResponse.Fail(MsgSesionInvalida));
                    },
                    OnForbidden = ctx => ErrorHandlingMiddleware.EscribirAsync(ctx.HttpContext,
                        StatusCodes.Status403Forbidden, ApiResponse.Fail(MsgSinPermiso))
                };
            });

        services.AddAuthorization(o =>
            o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        var limite = configuration.GetSection(LimiteLoginOptions.Seccion).Get<LimiteLoginOptions>() ?? new LimiteLoginOptions();
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(PoliticaLimiteLogin, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "sin-ip",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limite.PeticionesPorMinuto,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                }));
            o.OnRejected = (ctx, _) => new ValueTask(ErrorHandlingMiddleware.EscribirAsync(ctx.HttpContext,
                StatusCodes.Status429TooManyRequests, ApiResponse.Fail(MsgDemasiadosIntentos)));
        });

        return services;
    }
}
