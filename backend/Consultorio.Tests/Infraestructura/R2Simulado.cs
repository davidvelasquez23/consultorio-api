using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Amazon.Runtime;
using Consultorio.Api.Infrastructure;

namespace Consultorio.Tests.Infraestructura;

/// <summary>
/// Cloudflare R2 simulado en memoria: responde como la API S3 (PUT con If-None-Match, GET, DELETE)
/// a las peticiones reales que arma el SDK. Guarda cada petición para revisar URL y firma.
/// </summary>
public sealed class R2Simulado : HttpMessageHandler
{
    public const string Cuenta = "0123456789abcdef0123456789abcdef";
    public const string BucketPrueba = "consultorio-adjuntos";
    public const string AccessKey = "AKIDPRUEBAR2";
    public const string SecretKey = "secreto-de-prueba-que-nunca-debe-salir";

    private readonly ConcurrentDictionary<string, byte[]> _objetos = new();
    private readonly ConcurrentQueue<Peticion> _peticiones = new();

    /// <summary>Lo que llegó a "R2", copiado al recibirlo: método, URL, encabezados y su firma.</summary>
    public sealed record Peticion(HttpMethod Metodo, Uri Url, IReadOnlyDictionary<string, string> Encabezados)
    {
        public string? Autorizacion => Encabezados.GetValueOrDefault("Authorization");
        public string Texto => string.Join(Environment.NewLine,
            Encabezados.Select(e => $"{e.Key}: {e.Value}").Prepend($"{Metodo} {Url}"));
    }

    /// <summary>Si está, R2 rechaza todo con este error (token malo, bucket que no existe).</summary>
    public (HttpStatusCode Estado, string Codigo)? Rechazo { get; set; }

    /// <summary>Objetos guardados, por "bucket/clave".</summary>
    public IReadOnlyDictionary<string, byte[]> Objetos => _objetos;
    public IReadOnlyCollection<Peticion> Peticiones => _peticiones;

    public static OpcionesR2 Opciones() => new()
    {
        CuentaId = Cuenta, Bucket = BucketPrueba, AccessKeyId = AccessKey, SecretAccessKey = SecretKey
    };

    public AlmacenR2 Almacen() => AlmacenR2.Crear(Opciones(), Fabrica());

    public HttpClientFactory Fabrica() => new FabricaSimulada(this);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
    {
        var encabezados = pedido.Headers.Concat(pedido.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        _peticiones.Enqueue(new Peticion(pedido.Method, pedido.RequestUri!, encabezados));
        if (Rechazo is { } rechazo) return Error(rechazo.Estado, rechazo.Codigo);
        var ruta = Uri.UnescapeDataString(pedido.RequestUri!.AbsolutePath.TrimStart('/'));

        if (pedido.Method == HttpMethod.Put)
        {
            var cuerpo = pedido.Content is null ? [] : await pedido.Content.ReadAsByteArrayAsync(ct);
            var soloSiNoExiste = pedido.Headers.TryGetValues("If-None-Match", out var v) && v.Contains("*");
            if (soloSiNoExiste ? !_objetos.TryAdd(ruta, cuerpo) : !Guardar(ruta, cuerpo))
                return Error(HttpStatusCode.PreconditionFailed, "PreconditionFailed");
            var ok = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
            ok.Headers.ETag = ETag(cuerpo);
            return ok;
        }
        if (pedido.Method == HttpMethod.Get)
        {
            if (!_objetos.TryGetValue(ruta, out var datos)) return Error(HttpStatusCode.NotFound, "NoSuchKey");
            var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(datos) };
            r.Content.Headers.ContentType = new("application/octet-stream");
            r.Content.Headers.ContentLength = datos.Length;
            r.Headers.ETag = ETag(datos);
            return r;
        }
        if (pedido.Method == HttpMethod.Delete)
        {
            _objetos.TryRemove(ruta, out _);
            return new HttpResponseMessage(HttpStatusCode.NoContent) { Content = new ByteArrayContent([]) };
        }
        return Error(HttpStatusCode.MethodNotAllowed, "MethodNotAllowed");
    }

    // Como S3 y R2: el ETag de un objeto subido de una vez es el MD5 del contenido, en hexadecimal.
    private static System.Net.Http.Headers.EntityTagHeaderValue ETag(byte[] datos) =>
        new($"\"{Convert.ToHexStringLower(System.Security.Cryptography.MD5.HashData(datos))}\"");

    private bool Guardar(string ruta, byte[] cuerpo)
    {
        _objetos[ruta] = cuerpo;
        return true;
    }

    private static HttpResponseMessage Error(HttpStatusCode estado, string codigo) => new(estado)
    {
        Content = new StringContent(
            $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><Error><Code>{codigo}</Code><Message>{codigo}</Message></Error>",
            Encoding.UTF8, "application/xml")
    };

    private sealed class FabricaSimulada(R2Simulado r2) : HttpClientFactory
    {
        public override HttpClient CreateHttpClient(IClientConfig clientConfig) => new(r2, disposeHandler: false);
        public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;
        public override bool DisposeHttpClientsAfterUse(IClientConfig clientConfig) => true;
    }
}
