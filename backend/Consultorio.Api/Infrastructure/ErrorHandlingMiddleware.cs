using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using Consultorio.Api.Dtos;
using Npgsql;

namespace Consultorio.Api.Infrastructure;

/// <summary>
/// Convierte excepciones en la respuesta uniforme. Nunca expone excepciones, SQL, nombres de
/// objetos ni datos de la conexión (docs/database.md §6):
/// - SQLSTATE 510xx–518xx (errores de negocio de la base): mensaje de la función; el HTTP sale del HINT.
/// - 23505 (unicidad): mensaje de negocio si la restricción es conocida; si no, 409 genérico.
/// - <see cref="ReglaNegocioException"/>: error de negocio decidido en la API.
/// - Cualquier otra: se registra en el log sin parámetros y se responde 500 genérico.
/// </summary>
public sealed partial class ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
{
    public const string MsgGenerico = "Ocurrió un error inesperado. Intente de nuevo o contacte al administrador.";
    public const string MsgDuplicado = "Ya existe un registro con esos datos.";

    // Web (camelCase) y sin escapar acentos ni ñ; los caracteres sensibles en HTML (<, >, &, ') siguen escapados.
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    /// <summary>Mensajes de negocio por nombre de restricción única. Se llena en cada fase.</summary>
    private static readonly Dictionary<string, string> MensajesUnicidad = new(StringComparer.Ordinal)
    {
        ["uq_usuario_nombre_usuario"] = "Ya existe un usuario con ese nombre de usuario.",
        ["uq_rol_nombre"] = "Ya existe un rol con ese nombre.",
        ["uq_cai_cai"] = "Ese CAI ya está registrado.",
        ["uq_cai_activo"] = "Otro usuario registró un CAI al mismo tiempo. Recargue la pantalla e intente de nuevo.",
        // Fase 3B: catálogos (las funciones ya validan; esto cubre dos altas simultáneas)
        ["uq_impuesto_nombre"] = "Ya existe un impuesto con ese nombre.",
        ["uq_categoria_articulo_nombre"] = "Ya existe una categoría de artículos con ese nombre.",
        ["uq_servicio_nombre"] = "Ya existe un servicio con ese nombre.",
        ["uq_articulo_nombre"] = "Ya existe un artículo con ese nombre.",
        ["uq_articulo_codigo"] = "Ya existe un artículo con ese código.",
        ["uq_medico_nombre"] = "Ya existe un médico con ese nombre.",
        ["uq_medico_numero_colegiacion"] = "Ya existe un médico con ese número de colegiación.",
        ["uq_forma_pago_nombre"] = "Ya existe una forma de pago con ese nombre.",
        ["uq_categoria_gasto_nombre"] = "Ya existe una categoría de gasto con ese nombre.",
        ["uq_proveedor_nombre"] = "Ya existe un proveedor con ese nombre.",
        ["uq_proveedor_rtn"] = "Ya existe un proveedor con ese RTN.",
        ["uq_usuario_medico_id"] = "Ese médico ya está ligado a otro usuario.",
        // Fase 4A: pacientes (pac.fn_paciente_validar ya valida; esto cubre dos altas simultáneas)
        ["uq_paciente_identificacion"] = "Ya existe un paciente con esa identificación.",
        // Fase 4B: una cita, una atención (cli.fn_atencion_crear bloquea la cita antes)
        ["uq_atencion_cita"] = "Esa cita ya tiene una atención.",
        // Fase 5B: compras (inv.fn_compra_registrar valida antes con un candado del par proveedor + factura)
        ["uq_compra_factura"] = "Ya hay una compra vigente de ese proveedor con ese número de factura.",
        ["uq_egreso_origen"] = "Esa compra ya tiene su egreso.",
        // Fase 7: gastos manuales (egr.fn_gasto_* validan antes con el mismo candado del par que las compras)
        ["uq_egreso_documento"] = "Ya hay un gasto vigente de ese proveedor con ese número de documento.",
        ["uq_egreso_comprobante_vigente"] = "El comprobante cambió mientras se guardaba. Intente de nuevo.",
        // Fase 6A: el correlativo se asigna sobre la fila bloqueada; los índices son la última barrera
        ["uq_documento_cai_numero"] = "Ese número de factura ya se emitió. Intente de nuevo.",
        ["uq_documento_recibo_numero"] = "Ese número de recibo ya se emitió. Intente de nuevo."
    };

    [GeneratedRegex("^51[0-8][0-9]{2}$")]
    private static partial Regex CodigoNegocio();

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex) when (!context.Response.HasStarted)
        {
            var (status, respuesta) = Traducir(ex);
            if (status >= 500)
                logger.LogError("Error no controlado ({Tipo}) en {Metodo} {Ruta}",
                    ex.GetType().Name, context.Request.Method, context.Request.Path);
            await EscribirAsync(context, status, respuesta);
        }
    }

    /// <summary>Traduce una excepción a (HTTP, respuesta uniforme). Pública para las pruebas unitarias.</summary>
    public static (int Status, ApiResponse<object> Respuesta) Traducir(Exception ex)
    {
        switch (ex)
        {
            case ReglaNegocioException rn:
                return (rn.StatusCode, ApiResponse.Fail(rn.Message, rn.Errores));

            case PostgresException pg when CodigoNegocio().IsMatch(pg.SqlState):
            {
                var hint = string.IsNullOrWhiteSpace(pg.Hint) ? null : pg.Hint.Trim();
                string? confirmacion = null;
                int status;
                if (hint is null) status = StatusCodes.Status422UnprocessableEntity;
                else if (hint == "NO_ENCONTRADO") status = StatusCodes.Status404NotFound;
                else if (hint == "BLOQUEADO") status = StatusCodes.Status423Locked;
                else if (hint == "NO_AUTORIZADO") status = StatusCodes.Status403Forbidden;
                else if (hint.StartsWith("CONFIRMAR:", StringComparison.Ordinal))
                {
                    status = StatusCodes.Status409Conflict;
                    confirmacion = hint["CONFIRMAR:".Length..];
                }
                else status = StatusCodes.Status422UnprocessableEntity;

                return (status, new ApiResponse<object>
                {
                    Success = false,
                    Message = pg.MessageText,
                    Data = new ErrorNegocioDto(pg.SqlState, confirmacion)
                });
            }

            case PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg:
                return (StatusCodes.Status409Conflict, ApiResponse.Fail(
                    pg.ConstraintName is not null && MensajesUnicidad.TryGetValue(pg.ConstraintName, out var m)
                        ? m
                        : MsgDuplicado));

            default:
                return (StatusCodes.Status500InternalServerError, ApiResponse.Fail(MsgGenerico));
        }
    }

    internal static Task EscribirAsync(HttpContext context, int statusCode, ApiResponse<object> respuesta)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        return context.Response.WriteAsync(JsonSerializer.Serialize(respuesta, JsonOptions));
    }
}

/// <summary>data de un error de negocio de la base: { codigo, confirmacion }.</summary>
public sealed record ErrorNegocioDto(string Codigo, string? Confirmacion);
