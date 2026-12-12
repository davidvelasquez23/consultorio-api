using Consultorio.Api.Auth;
using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Repositories;
using Consultorio.Api.Services;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);

// ---------- Conexión ----------
// En local, solo en desarrollo: conexion.local.json (raíz del repo backend, ignorado por Git).
// En Render: DATABASE_URL de las variables de entorno del servicio.
if (builder.Environment.IsDevelopment() && ConexionLocal.Buscar() is { } archivoConexion)
    builder.Configuration.AddJsonFile(archivoConexion, optional: true, reloadOnChange: false);

// ---------- Infraestructura ----------
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<RelojHonduras>();
builder.Services.AddSingleton<ConexionDb>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<ISucursalSesion, SucursalSesionHttp>();
builder.Services.AddSingleton<IDb, Db>();
// Adjuntos clínicos (F4B-11): Cloudflare R2 si están las variables Almacen__R2__*; si no, la carpeta
// local Almacen:Ruta. Ver Almacenes.Crear.
builder.Services.AddSingleton<IAlmacenArchivos>(sp => Almacenes.Crear(
    sp.GetRequiredService<IConfiguration>(), sp.GetRequiredService<IHostEnvironment>(),
    sp.GetRequiredService<ILoggerFactory>().CreateLogger("Consultorio.Almacen")));
// /health: lista solo cuando la base y R2 respondieron una vez (ver SaludArranque).
builder.Services.AddSingleton<IComprobacionSalud, SaludBase>();
builder.Services.AddSingleton<IComprobacionSalud, SaludAlmacen>();
builder.Services.AddSingleton<SaludArranque>();
builder.Services.AddHealthChecks().AddCheck<SaludArranque>("arranque");

// ---------- Repositorios ----------
builder.Services.AddScoped<IUsuarioRepository, UsuarioRepository>();
builder.Services.AddScoped<ISistemaRepository, SistemaRepository>();
builder.Services.AddScoped<IRolRepository, RolRepository>();
builder.Services.AddScoped<IPermisoRepository, PermisoRepository>();
builder.Services.AddScoped<IBitacoraRepository, BitacoraRepository>();
builder.Services.AddScoped<IConfiguracionRepository, ConfiguracionRepository>();
builder.Services.AddScoped<ICatalogosRepository, CatalogosRepository>();
builder.Services.AddScoped<IPacientesRepository, PacientesRepository>();
builder.Services.AddScoped<IClinicaRepository, ClinicaRepository>();
builder.Services.AddScoped<IInventarioRepository, InventarioRepository>();
builder.Services.AddScoped<IFacturacionRepository, FacturacionRepository>();
builder.Services.AddScoped<ICajaRepository, CajaRepository>();
builder.Services.AddScoped<IEgresosRepository, EgresosRepository>();
builder.Services.AddScoped<IReportesRepository, ReportesRepository>();
builder.Services.AddScoped<ICierreMesRepository, CierreMesRepository>();

// ---------- Servicios ----------
builder.Services.AddSingleton<IContrasenaHasher, BCryptContrasenaHasher>();
builder.Services.AddSingleton<ITokenService, TokenService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<ISistemaService, SistemaService>();
builder.Services.AddScoped<IUsuariosService, UsuariosService>();
builder.Services.AddScoped<IRolesService, RolesService>();
builder.Services.AddScoped<IPermisosService, PermisosService>();
builder.Services.AddScoped<IBitacoraService, BitacoraService>();
builder.Services.AddScoped<IConsultorioService, ConsultorioService>();
builder.Services.AddScoped<ICaiService, CaiService>();
builder.Services.AddScoped<ITiposDocumentoService, TiposDocumentoService>();
builder.Services.AddScoped<IParametrosService, ParametrosService>();
builder.Services.AddScoped<IMedicosService, MedicosService>();
builder.Services.AddScoped<IServiciosService, ServiciosService>();
builder.Services.AddScoped<IArticulosService, ArticulosService>();
builder.Services.AddScoped<ICategoriasArticuloService, CategoriasArticuloService>();
builder.Services.AddScoped<IImpuestosService, ImpuestosService>();
builder.Services.AddScoped<IFormasPagoService, FormasPagoService>();
builder.Services.AddScoped<ICategoriasGastoService, CategoriasGastoService>();
builder.Services.AddScoped<IProveedoresService, ProveedoresService>();
builder.Services.AddScoped<IPacientesService, PacientesService>();
builder.Services.AddScoped<IAgendaService, AgendaService>();
builder.Services.AddScoped<IAntecedentesService, AntecedentesService>();
builder.Services.AddScoped<IAtencionesService, AtencionesService>();
builder.Services.AddScoped<INotasConstanciasService, NotasConstanciasService>();
builder.Services.AddScoped<IRecetasService, RecetasService>();
builder.Services.AddScoped<IAdjuntosService, AdjuntosService>();
builder.Services.AddScoped<IHistorialService, HistorialService>();
builder.Services.AddScoped<ISucursalesService, SucursalesService>();
builder.Services.AddScoped<IExistenciasService, ExistenciasService>();
builder.Services.AddScoped<IAjustesService, AjustesService>();
builder.Services.AddScoped<IKardexService, KardexService>();
builder.Services.AddScoped<IComprasService, ComprasService>();
builder.Services.AddScoped<IFacturacionService, FacturacionService>();
builder.Services.AddScoped<IDocumentosService, DocumentosService>();
builder.Services.AddScoped<ICajaService, CajaService>();
builder.Services.AddScoped<IGastosService, GastosService>();
builder.Services.AddScoped<IConsumosService, ConsumosService>();
builder.Services.AddScoped<IReportesService, ReportesService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<ICierreMesService, CierreMesService>();

// ---------- Permisos: caché de 5 minutos por rol (una por proceso) ----------
builder.Services.AddSingleton<CachePermisos>();
builder.Services.AddScoped<IPermisoService, PermisoService>();

// ---------- Seguridad: JWT, autorización por defecto, límite del login ----------
builder.Services.AgregarSeguridad(builder.Configuration, builder.Environment);

// ---------- CORS (orígenes desde configuración) ----------
const string PoliticaCors = "Frontend";
var origenes = builder.Configuration.GetSection("Cors:Origenes").Get<string[]>() ?? [];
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

// El almacén se crea al arrancar: con la configuración de R2 incompleta, la API no inicia.
app.Services.GetRequiredService<IAlmacenArchivos>();

// Detrás del proxy de Render: el esquema https lo toma ASPNETCORE_FORWARDEDHEADERS_ENABLED=true (Dockerfile), antes
// de este pipeline; la IP real del cliente, UseIpCliente. Va primero: la usan el límite del login y la bitácora.
app.UseIpCliente(app.Configuration);
app.UseMiddleware<ErrorHandlingMiddleware>();
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseRouting();
app.UseCors(PoliticaCors);
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapHealthChecks("/health").AllowAnonymous();
app.MapControllers();

app.Run();

public partial class Program;
