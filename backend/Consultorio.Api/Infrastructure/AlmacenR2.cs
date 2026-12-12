using System.Net;
using System.Text.RegularExpressions;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace Consultorio.Api.Infrastructure;

/// <summary>
/// Credenciales de Cloudflare R2 (Almacen:R2). En Render van como variables de entorno del servicio
/// (<c>Almacen__R2__CuentaId</c>, <c>Almacen__R2__Bucket</c>, <c>Almacen__R2__AccessKeyId</c>,
/// <c>Almacen__R2__SecretAccessKey</c>); nunca en Git ni en los logs.
/// </summary>
public sealed partial class OpcionesR2
{
    public const string Seccion = "Almacen:R2";

    public string? CuentaId { get; set; }
    public string? Bucket { get; set; }
    public string? AccessKeyId { get; set; }
    public string? SecretAccessKey { get; set; }

    /// <summary>Nombre de la variable de entorno de cada dato (para los mensajes; nunca el valor).</summary>
    public static string Variable(string propiedad) => $"Almacen__R2__{propiedad}";

    private IEnumerable<(string Nombre, string? Valor)> Datos() =>
    [
        (nameof(CuentaId), CuentaId), (nameof(Bucket), Bucket),
        (nameof(AccessKeyId), AccessKeyId), (nameof(SecretAccessKey), SecretAccessKey)
    ];

    public bool Vacias => Datos().All(d => string.IsNullOrWhiteSpace(d.Valor));

    /// <summary>Errores de configuración, nombrando solo las variables (nunca sus valores).</summary>
    public IReadOnlyList<string> Errores()
    {
        var errores = Datos().Where(d => string.IsNullOrWhiteSpace(d.Valor)).Select(d => $"Falta {Variable(d.Nombre)}.").ToList();
        if (!string.IsNullOrWhiteSpace(CuentaId) && !FormatoCuenta().IsMatch(Cuenta))
            errores.Add($"{Variable(nameof(CuentaId))} debe ser el Account ID de Cloudflare (32 caracteres hexadecimales): {ProblemaCuenta()}.");
        if (!string.IsNullOrWhiteSpace(Bucket) && !FormatoBucket().IsMatch(Bucket.Trim()))
            errores.Add($"{Variable(nameof(Bucket))} no es un nombre de bucket válido (minúsculas, números y guiones, 3 a 63).");
        return errores;
    }

    /// <summary>La cuenta como va en la URL (el dominio no distingue mayúsculas).</summary>
    public string Cuenta => (CuentaId ?? "").Trim().ToLowerInvariant();

    // Qué le pasa a la cuenta, sin mostrarla.
    private string ProblemaCuenta() =>
        Cuenta.Contains("://") || Cuenta.Contains('.') || Cuenta.Contains('/')
            ? "parece una URL o un dominio; ponga solo el Account ID"
            : Cuenta.Length != 32
                ? $"tiene {Cuenta.Length} caracteres"
                : "tiene caracteres que no son 0-9 ni a-f (¿comillas o espacios en medio?)";

    // Validar la cuenta impide armar con ella otra URL que la de R2.
    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex FormatoCuenta();

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{1,61}[a-z0-9]$")]
    private static partial Regex FormatoBucket();
}

/// <summary>
/// Almacén en un bucket <b>privado</b> de Cloudflare R2 (API compatible con S3). Igual que el local:
/// las claves las genera la API, una clave nunca se sobrescribe y solo la API lee los archivos (no hay
/// enlaces públicos ni firmados).
/// </summary>
public sealed class AlmacenR2 : IAlmacenArchivos, IDisposable
{
    private readonly IAmazonS3 _s3;
    private readonly string _bucket;

    public string Bucket => _bucket;

    public AlmacenR2(IAmazonS3 s3, string bucket)
    {
        _s3 = s3;
        _bucket = bucket;
    }

    /// <summary>
    /// Cliente S3 apuntado a R2. <paramref name="http"/> solo lo pasan las pruebas (R2 simulado).
    /// Las opciones deben venir validadas (<see cref="OpcionesR2.Errores"/>).
    /// </summary>
    public static AlmacenR2 Crear(OpcionesR2 o, HttpClientFactory? http = null) =>
        new(ClienteS3(o, http), o.Bucket!.Trim());

    /// <summary>Cliente S3 de R2 (también lo usa la prueba contra el R2 real para revisar el bucket).</summary>
    public static AmazonS3Client ClienteS3(OpcionesR2 o, HttpClientFactory? http = null)
    {
        var config = new AmazonS3Config
        {
            ServiceURL = $"https://{o.Cuenta}.r2.cloudflarestorage.com",
            AuthenticationRegion = "auto",
            ForcePathStyle = true,
            // R2 no admite todas las sumas de verificación que el SDK agrega por omisión.
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
            DisableLogging = true,
        };
        if (http is not null) config.HttpClientFactory = http;
        var credenciales = new BasicAWSCredentials(o.AccessKeyId!.Trim(), o.SecretAccessKey!.Trim());
        return new AmazonS3Client(credenciales, config);
    }

    public async Task GuardarAsync(string clave, byte[] contenido, CancellationToken ct = default)
    {
        using var datos = new MemoryStream(contenido, writable: false);
        var pedido = new PutObjectRequest
        {
            BucketName = _bucket,
            Key = ClaveAlmacen.Validar(clave),
            InputStream = datos,
            ContentType = "application/octet-stream",
            IfNoneMatch = "*", // como FileMode.CreateNew: una clave nunca se sobrescribe
            DisablePayloadSigning = true,
            UseChunkEncoding = false,
        };
        try
        {
            await _s3.PutObjectAsync(pedido, ct);
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            throw new IOException("La clave ya existe en el almacén.", e);
        }
    }

    public async Task<Stream?> AbrirAsync(string clave, CancellationToken ct = default)
    {
        var pedido = new GetObjectRequest { BucketName = _bucket, Key = ClaveAlmacen.Validar(clave) };
        try
        {
            using var respuesta = await _s3.GetObjectAsync(pedido, ct);
            // Hasta 10 MB: se lee completo para liberar la conexión antes de responder.
            var copia = new MemoryStream();
            await respuesta.ResponseStream.CopyToAsync(copia, ct);
            copia.Position = 0;
            return copia;
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task DescartarAsync(string clave, CancellationToken ct = default) =>
        await _s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = _bucket, Key = ClaveAlmacen.Validar(clave) }, ct);

    /// <summary>
    /// Comprueba cuenta, bucket y token leyendo una clave que nunca existe (las de la API llevan otro formato): que R2
    /// diga "no está" significa que aceptó el token. No escribe nada, así que no prueba el permiso de escritura.
    /// </summary>
    public async Task ComprobarAsync(CancellationToken ct = default)
    {
        try
        {
            using var _ = await _s3.GetObjectAsync(new GetObjectRequest { BucketName = _bucket, Key = "salud/comprobacion" }, ct);
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound && e.ErrorCode == "NoSuchKey")
        {
            // El bucket existe y el token puede leerlo. (Con otro bucket sería NoSuchBucket.)
        }
    }

    public void Dispose() => _s3.Dispose();
}

/// <summary>
/// Elige el almacén de adjuntos: R2 si están sus variables; si no hay ninguna, la carpeta local
/// (Almacen:Ruta). Si faltan algunas, la API no arranca y dice cuáles (nunca sus valores).
/// </summary>
public static class Almacenes
{
    public static IAlmacenArchivos Crear(IConfiguration configuracion, IHostEnvironment entorno, ILogger logger,
        HttpClientFactory? httpR2 = null)
    {
        var r2 = configuracion.GetSection(OpcionesR2.Seccion).Get<OpcionesR2>() ?? new OpcionesR2();
        if (r2.Vacias)
        {
            if (!entorno.IsDevelopment())
                logger.LogWarning("Adjuntos en la carpeta local: en Render el disco es efímero y no es escribible. Configure Cloudflare R2.");
            return AlmacenLocal.Desde(configuracion, entorno);
        }

        var errores = r2.Errores();
        if (errores.Count > 0)
            throw new InvalidOperationException("Configuración de Cloudflare R2 incompleta: " + string.Join(" ", errores));

        var almacen = AlmacenR2.Crear(r2, httpR2);
        logger.LogInformation("Adjuntos en Cloudflare R2 (bucket {Bucket}).", almacen.Bucket);
        return almacen;
    }
}
