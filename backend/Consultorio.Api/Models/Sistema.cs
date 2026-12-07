namespace Consultorio.Api.Models;

/// <summary>Fila de cfg.fn_consultorio_obtener_publico.</summary>
public sealed class ConsultorioPublico
{
    public string Nombre { get; init; } = "";
    public byte[]? LogoLogin { get; init; }
    public string? LogoLoginTipoMime { get; init; }
    public string ColorPrimario { get; init; } = "";
    public string ColorSecundario { get; init; } = "";
}
