namespace Consultorio.Api.Infrastructure;

/// <summary>
/// Error de negocio con mensaje para el usuario (en español) y el código HTTP a devolver.
/// El middleware de errores lo convierte en ApiResponse con success = false.
/// </summary>
public sealed class ReglaNegocioException(string mensaje, int statusCode = StatusCodes.Status400BadRequest)
    : Exception(mensaje)
{
    public int StatusCode { get; } = statusCode;
}
