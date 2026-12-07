namespace Consultorio.Api.Infrastructure;

/// <summary>
/// Imágenes que guarda el sistema (logos; en la Fase 3B firma y sello): solo PNG o JPEG de hasta
/// 512 KB. El tipo se reconoce por la firma de los bytes, nunca por la extensión ni el Content-Type.
/// </summary>
public static class Imagenes
{
    public const int TamanoMaximo = 512 * 1024;
    public const string Png = "image/png";
    public const string Jpeg = "image/jpeg";

    public const string MsgTipoInvalido = "El archivo debe ser una imagen PNG o JPEG.";
    public const string MsgDemasiadoGrande = "La imagen no puede pesar más de 512 KB.";
    public const string MsgVacia = "Seleccione una imagen.";

    private static readonly byte[] FirmaPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] FirmaJpeg = [0xFF, 0xD8, 0xFF];

    /// <summary>"image/png", "image/jpeg" o null si los bytes no son de ninguno de los dos.</summary>
    public static string? DetectarTipo(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(FirmaPng)) return Png;
        if (bytes.StartsWith(FirmaJpeg)) return Jpeg;
        return null;
    }

    /// <summary>Valida y devuelve el tipo real; si no es válida lanza 422 con el motivo.</summary>
    public static string Validar(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0) throw new ReglaNegocioException(MsgVacia);
        if (bytes.Length > TamanoMaximo) throw new ReglaNegocioException(MsgDemasiadoGrande);
        return DetectarTipo(bytes) ?? throw new ReglaNegocioException(MsgTipoInvalido);
    }

    public static string? DataUrl(byte[]? bytes, string? tipoMime) =>
        bytes is { Length: > 0 } && tipoMime is not null ? $"data:{tipoMime};base64,{Convert.ToBase64String(bytes)}" : null;
}
