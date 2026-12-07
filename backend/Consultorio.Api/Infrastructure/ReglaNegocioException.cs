namespace Consultorio.Api.Infrastructure;

/// <summary>
/// Error de negocio decidido en la API, con mensaje para el usuario (en español) y el HTTP.
/// Los errores de negocio de la base llegan como PostgresException 510xx–518xx.
/// </summary>
public sealed class ReglaNegocioException(string mensaje, int statusCode = StatusCodes.Status422UnprocessableEntity)
    : Exception(mensaje)
{
    public int StatusCode { get; } = statusCode;
}
