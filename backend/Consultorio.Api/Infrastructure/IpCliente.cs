using System.Net;

namespace Consultorio.Api.Infrastructure;

/// <summary>
/// IP real del cliente detrás del proxy de Render (bitácora y límite de peticiones del login).
/// En Render, X-Forwarded-For termina en una IP interna (10.x) y su primer valor lo puede mandar el propio
/// cliente, así que no sirve para ninguna de las dos cosas. Cloudflare, que está delante de todos los servicios de
/// Render, pone la IP que se conectó en CF-Connecting-IP y reemplaza la que mande el cliente.
/// El encabezado solo se lee si está configurado (Proxy:EncabezadoIp, que pone el Dockerfile): fuera de Render
/// cualquiera podría mandarlo. Si falta o no es una sola IP válida, queda la IP de la conexión.
/// </summary>
public static class IpCliente
{
    public const string Configuracion = "Proxy:EncabezadoIp";

    public static IPAddress? Leer(IHeaderDictionary encabezados, string nombre)
    {
        var valores = encabezados[nombre];
        if (valores.Count != 1 || !IPAddress.TryParse(valores[0]?.Trim(), out var ip)) return null;
        return ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
    }

    public static IApplicationBuilder UseIpCliente(this IApplicationBuilder app, IConfiguration configuracion)
    {
        var nombre = configuracion[Configuracion];
        if (string.IsNullOrWhiteSpace(nombre)) return app;
        return app.Use((contexto, siguiente) =>
        {
            if (Leer(contexto.Request.Headers, nombre) is { } ip) contexto.Connection.RemoteIpAddress = ip;
            return siguiente(contexto);
        });
    }
}
