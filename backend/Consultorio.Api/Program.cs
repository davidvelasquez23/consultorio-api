using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Repositories;
using Consultorio.Api.Services;
using Microsoft.AspNetCore.Mvc;

// Variables del .env de la raíz del repositorio (DATABASE_URL, Jwt__Clave). No pisa las ya definidas.
EnvLocal.Cargar();

var builder = WebApplication.CreateBuilder(args);

// ---------- Opciones ----------
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.Seccion));
builder.Services.Configure<SeguridadOptions>(builder.Configuration.GetSection(SeguridadOptions.Seccion));
var jwt = builder.Configuration.GetSection(JwtOptions.Seccion).Get<JwtOptions>() ?? new JwtOptions();
TokenService.CrearClave(jwt.Clave); // falla al arrancar si la clave JWT no está configurada

// ---------- Infraestructura ----------
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ISqlExecutor, SqlExecutor>();

// ---------- Repositorios ----------
builder.Services.AddScoped<IUsuarioRepository, UsuarioRepository>();
builder.Services.AddScoped<IBitacoraRepository, BitacoraRepository>();

// ---------- Servicios ----------
builder.Services.AddSingleton<IContrasenaHasher, BCryptContrasenaHasher>();
builder.Services.AddSingleton<ITokenService, TokenService>();
builder.Services.AddScoped<IAuthService, AuthService>();

// ---------- CORS (front React + Vite) ----------
const string PoliticaCors = "Frontend";
var origenes = builder.Configuration.GetSection("Cors:Origenes").Get<string[]>() ?? ["http://localhost:5173"];
builder.Services.AddCors(o => o.AddPolicy(PoliticaCors, p => p
    .WithOrigins(origenes)
    .AllowAnyHeader()
    .AllowAnyMethod()));

// ---------- MVC ----------
builder.Services.AddControllers(o =>
    {
        // Sin [Required] implícito en tipos no anulables (su mensaje es en inglés); se validan con atributos propios
        o.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;

        // Mensajes de enlace de modelo en español
        var m = o.ModelBindingMessageProvider;
        m.SetMissingRequestBodyRequiredValueAccessor(() => "Debe enviar los datos de la solicitud.");
        m.SetMissingBindRequiredValueAccessor(campo => $"Falta el valor de '{campo}'.");
        m.SetMissingKeyOrValueAccessor(() => "Falta un valor obligatorio.");
        m.SetValueMustNotBeNullAccessor(campo => $"El valor de '{campo}' no puede ser nulo.");
        m.SetAttemptedValueIsInvalidAccessor((valor, campo) => $"El valor '{valor}' no es válido para '{campo}'.");
        m.SetNonPropertyAttemptedValueIsInvalidAccessor(valor => $"El valor '{valor}' no es válido.");
        m.SetUnknownValueIsInvalidAccessor(campo => $"El valor de '{campo}' no es válido.");
        m.SetNonPropertyUnknownValueIsInvalidAccessor(() => "El valor no es válido.");
        m.SetValueIsInvalidAccessor(valor => $"El valor '{valor}' no es válido.");
        m.SetValueMustBeANumberAccessor(campo => $"'{campo}' debe ser un número.");
        m.SetNonPropertyValueMustBeANumberAccessor(() => "El valor debe ser un número.");
    })
    .AddJsonOptions(o => o.JsonSerializerOptions.Encoder = ErrorHandlingMiddleware.JsonOptions.Encoder)
    .ConfigureApiBehaviorOptions(o =>
    {
        // Errores de validación con el formato uniforme y sin detalles técnicos
        o.InvalidModelStateResponseFactory = ctx =>
        {
            var errores = ctx.ModelState
                .SelectMany(kv => kv.Value!.Errors.Select(e =>
                    kv.Key.StartsWith('$') || e.Exception is not null
                        ? "El formato de los datos enviados no es válido."
                        : string.IsNullOrWhiteSpace(e.ErrorMessage) ? "Dato inválido." : e.ErrorMessage))
                .Distinct()
                .ToList();
            return new BadRequestObjectResult(ApiResponse.Fail("Revise los datos ingresados.", errores));
        };
    });

var app = builder.Build();

app.UseMiddleware<ErrorHandlingMiddleware>();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseCors(PoliticaCors);
app.MapControllers();

app.Run();

public partial class Program;
