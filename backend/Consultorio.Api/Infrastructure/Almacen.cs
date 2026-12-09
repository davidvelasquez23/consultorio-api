using System.Text.RegularExpressions;

namespace Consultorio.Api.Infrastructure;

/// <summary>
/// Almacén de archivos clínicos (adjuntos de CLI-04), intercambiable (F4B-11). La base guarda solo
/// los metadatos y la clave; el archivo vive aquí: una carpeta local (<see cref="AlmacenLocal"/>) o
/// un bucket privado de Cloudflare R2 (<see cref="AlmacenR2"/>), según la configuración (<see cref="Almacenes"/>).
/// Los archivos nunca se sirven públicamente: solo la API los lee, con permiso.
/// </summary>
public interface IAlmacenArchivos
{
    Task GuardarAsync(string clave, byte[] contenido, CancellationToken ct = default);

    /// <summary>El archivo para leerlo, o null si no está en el almacén.</summary>
    Task<Stream?> AbrirAsync(string clave, CancellationToken ct = default);

    /// <summary>
    /// Solo para deshacer una subida cuyo registro en la base falló. Los adjuntos registrados
    /// nunca se borran (se anulan y el archivo se conserva).
    /// </summary>
    Task DescartarAsync(string clave, CancellationToken ct = default);
}

public sealed class OpcionesAlmacen
{
    public const string Seccion = "Almacen";

    /// <summary>Carpeta del almacén local; relativa a la raíz de la API si no es absoluta.</summary>
    public string Ruta { get; set; } = "almacen";
}

/// <summary>
/// Claves del almacén: las genera la API (<c>adjuntos/aaaa/mm/guid.ext</c> para los adjuntos clínicos,
/// <c>comprobantes/aaaa/mm/guid.ext</c> para los comprobantes de gastos de EGR-01), nunca vienen del
/// usuario. Validarlas impide salir de la carpeta del almacén.
/// </summary>
public static partial class ClaveAlmacen
{
    public const string Adjuntos = "adjuntos";
    public const string Comprobantes = "comprobantes";

    [GeneratedRegex("^(adjuntos|comprobantes)/[0-9]{4}/[0-9]{2}/[0-9a-f]{32}\\.(pdf|jpg|png)$")]
    private static partial Regex Formato();

    public static string Nueva(DateOnly fecha, string extension, string carpeta = Adjuntos) =>
        carpeta is Adjuntos or Comprobantes
            ? $"{carpeta}/{fecha:yyyy}/{fecha:MM}/{Guid.NewGuid():N}.{extension}"
            : throw new ArgumentException("Carpeta de almacén inválida.", nameof(carpeta));

    public static string Validar(string clave) =>
        Formato().IsMatch(clave) ? clave : throw new ArgumentException("Clave de almacén inválida.", nameof(clave));
}

/// <summary>Almacén en una carpeta local del backend (ignorada por Git), configurable con Almacen:Ruta.</summary>
public sealed class AlmacenLocal : IAlmacenArchivos
{
    private readonly string _raiz;

    public AlmacenLocal(string raiz)
    {
        _raiz = Path.GetFullPath(raiz);
    }

    public static AlmacenLocal Desde(IConfiguration configuracion, IHostEnvironment entorno)
    {
        var opciones = configuracion.GetSection(OpcionesAlmacen.Seccion).Get<OpcionesAlmacen>() ?? new OpcionesAlmacen();
        var ruta = Path.IsPathRooted(opciones.Ruta) ? opciones.Ruta : Path.Combine(entorno.ContentRootPath, opciones.Ruta);
        return new AlmacenLocal(ruta);
    }

    private string Ruta(string clave) =>
        Path.Combine(_raiz, ClaveAlmacen.Validar(clave).Replace('/', Path.DirectorySeparatorChar));

    public async Task GuardarAsync(string clave, byte[] contenido, CancellationToken ct = default)
    {
        var ruta = Ruta(clave);
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        // CreateNew: una clave nunca se sobrescribe.
        await using var archivo = new FileStream(ruta, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await archivo.WriteAsync(contenido, ct);
    }

    public Task<Stream?> AbrirAsync(string clave, CancellationToken ct = default)
    {
        var ruta = Ruta(clave);
        Stream? s = File.Exists(ruta) ? new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
        return Task.FromResult(s);
    }

    public Task DescartarAsync(string clave, CancellationToken ct = default)
    {
        var ruta = Ruta(clave);
        if (File.Exists(ruta)) File.Delete(ruta);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Adjuntos clínicos: PDF, JPG o PNG de hasta 10 MB (especificación §4.5). El tipo se reconoce por
/// los primeros bytes, nunca por la extensión ni el Content-Type.
/// </summary>
public static class ArchivosClinicos
{
    public const int TamanoMaximo = 10 * 1024 * 1024;
    public const string Pdf = "application/pdf";

    public const string MsgVacio = "Seleccione un archivo.";
    public const string MsgDemasiadoGrande = "El archivo no puede pesar más de 10 MB.";
    public const string MsgTipoInvalido = "El archivo debe ser PDF, JPG o PNG.";

    private static readonly byte[] FirmaPdf = "%PDF-"u8.ToArray();

    public static string? DetectarTipo(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith(FirmaPdf) ? Pdf : Imagenes.DetectarTipo(bytes);

    public static string Extension(string tipo) => tipo switch
    {
        Pdf => "pdf",
        Imagenes.Png => "png",
        _ => "jpg"
    };

    /// <summary>Valida y devuelve el tipo real; si no es válido lanza 422 con el motivo.</summary>
    public static string Validar(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0) throw new ReglaNegocioException(MsgVacio);
        if (bytes.Length > TamanoMaximo) throw new ReglaNegocioException(MsgDemasiadoGrande);
        return DetectarTipo(bytes) ?? throw new ReglaNegocioException(MsgTipoInvalido);
    }

    /// <summary>Nombre del archivo para guardar y mostrar: sin carpetas ni caracteres de control, hasta 255.</summary>
    public static string NombreLimpio(string? nombre)
    {
        var n = Path.GetFileName(nombre ?? "").Trim();
        n = new string(n.Where(c => !char.IsControl(c)).ToArray());
        if (n.Length == 0) n = "archivo";
        return n.Length > 255 ? n[..255] : n;
    }
}
