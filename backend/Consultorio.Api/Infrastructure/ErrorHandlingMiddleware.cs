using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Consultorio.Api.Dtos;

namespace Consultorio.Api.Infrastructure;

/// <summary>
/// Convierte excepciones en ApiResponse. Nunca expone detalles de SQL ni trazas:
/// los errores no controlados se registran en el log y el cliente recibe un mensaje genérico.
/// </summary>
public sealed class ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
{
    // Web (camelCase) y sin escapar acentos ni ñ; los caracteres sensibles en HTML (<, >, &, ') siguen escapados.
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (ReglaNegocioException ex)
        {
            await EscribirAsync(context, ex.StatusCode, ApiResponse.Fail(ex.Message));
        }
        catch (Exception ex) when (!context.Response.HasStarted)
        {
            logger.LogError(ex, "Error no controlado en {Metodo} {Ruta}", context.Request.Method, context.Request.Path);
            await EscribirAsync(context, StatusCodes.Status500InternalServerError,
                ApiResponse.Fail("Ocurrió un error inesperado. Intente de nuevo o contacte al administrador."));
        }
    }

    internal static Task EscribirAsync(HttpContext context, int statusCode, ApiResponse<object> respuesta)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        return context.Response.WriteAsync(JsonSerializer.Serialize(respuesta, JsonOptions));
    }
}
