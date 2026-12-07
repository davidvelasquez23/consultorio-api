namespace Consultorio.Api.Infrastructure;

/// <summary>
/// Error de negocio decidido en la API, con mensaje para el usuario (en español), el HTTP y,
/// si aplica, el detalle de cada problema (por ejemplo, las reglas de contraseña que no se cumplen).
/// Los errores de negocio de la base llegan como PostgresException 510xx–518xx.
/// </summary>
public sealed class ReglaNegocioException(
    string mensaje,
    int statusCode = StatusCodes.Status422UnprocessableEntity,
    IReadOnlyList<string>? errores = null) : Exception(mensaje)
{
    public int StatusCode { get; } = statusCode;
    public IReadOnlyList<string> Errores { get; } = errores ?? [];
}
