namespace Consultorio.Api.Dtos;

/// <summary>GET /api/sistema/fecha: hora de Honduras de la base.</summary>
public sealed class FechaSistemaDto
{
    /// <summary>yyyy-MM-dd</summary>
    public string Hoy { get; init; } = "";

    /// <summary>yyyy-MM-ddTHH:mm:ss, hora local de Honduras, sin zona.</summary>
    public string Ahora { get; init; } = "";

    /// <summary>yyyy-MM del último mes cerrado; null hasta la Fase 9.</summary>
    public string? UltimoMesCerrado { get; init; }
}

/// <summary>GET /api/sistema/consultorio-publico: lo que muestra el login, sin token.</summary>
public sealed class ConsultorioPublicoDto
{
    public string Nombre { get; init; } = "";

    /// <summary>Logo de login como data URL (data:image/png;base64,...) o null.</summary>
    public string? Logo { get; init; }

    /// <summary>#RRGGBB: menú y botones principales.</summary>
    public string ColorPrimario { get; init; } = "";

    /// <summary>#RRGGBB: encabezados y acentos.</summary>
    public string ColorSecundario { get; init; } = "";
}
