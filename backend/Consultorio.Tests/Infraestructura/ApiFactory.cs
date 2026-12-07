using System.Net.Http.Json;
using System.Text.Json;
using Consultorio.Api.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Consultorio.Tests.Infraestructura;

/// <summary>
/// La API en memoria. Con <paramref name="db"/>, todas sus consultas van a la transacción de la
/// prueba (se revierte al final). Sin ella, la prueba no debe tocar la base.
/// El almacén de adjuntos es una carpeta temporal propia (<see cref="RutaAlmacen"/>), que se borra al final,
/// u otro almacén (<paramref name="almacen"/>, por ejemplo R2 simulado).
/// </summary>
public sealed class ApiFactory(DbPrueba? db = null, int limiteLogin = 1000, IAlmacenArchivos? almacen = null)
    : WebApplicationFactory<Program>
{
    public const string ClaveJwtPrueba = "clave-de-pruebas-de-al-menos-32-bytes-0123456789";

    public string RutaAlmacen { get; } = Path.Combine(Path.GetTempPath(), "consultorio-pruebas-almacen", Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Jwt:Clave", ClaveJwtPrueba);
        builder.UseSetting("LimiteLogin:PeticionesPorMinuto", limiteLogin.ToString());
        builder.UseSetting("Almacen:Ruta", RutaAlmacen);
        builder.ConfigureTestServices(services =>
        {
            if (db is not null)
                services.Replace(ServiceDescriptor.Singleton<IDb>(db));
            // Siempre un almacén de prueba: nunca el R2 real que pueda tener conexion.local.json.
            services.Replace(ServiceDescriptor.Singleton(almacen ?? new AlmacenLocal(RutaAlmacen)));
        });
    }

    /// <summary>Archivos que quedaron en el almacén de esta API.</summary>
    public IReadOnlyList<string> ArchivosEnAlmacen() =>
        Directory.Exists(RutaAlmacen) ? Directory.GetFiles(RutaAlmacen, "*", SearchOption.AllDirectories) : [];

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (Directory.Exists(RutaAlmacen)) Directory.Delete(RutaAlmacen, recursive: true);
    }
}

public static class Http
{
    public static Task<HttpResponseMessage> LoginAsync(this HttpClient cliente, string usuario, string contrasena) =>
        cliente.PostAsJsonAsync("/api/auth/login", new { nombreUsuario = usuario, contrasena });

    public static async Task<string> TokenAsync(this HttpClient cliente, string usuario, string contrasena)
    {
        var r = await cliente.LoginAsync(usuario, contrasena);
        r.EnsureSuccessStatusCode();
        return (await r.JsonAsync()).GetProperty("data").GetProperty("token").GetString()!;
    }

    public static Task<HttpResponseMessage> EnviarAsync(this HttpClient cliente, HttpMethod metodo, string url,
        string token, object? cuerpo = null)
    {
        var m = new HttpRequestMessage(metodo, url);
        m.Headers.Authorization = new("Bearer", token);
        if (cuerpo is not null) m.Content = JsonContent.Create(cuerpo);
        return cliente.SendAsync(m);
    }

    public static async Task<JsonElement> JsonAsync(this HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    public static Task<HttpResponseMessage> GetConTokenAsync(this HttpClient cliente, string url, string token)
    {
        var m = new HttpRequestMessage(HttpMethod.Get, url);
        m.Headers.Authorization = new("Bearer", token);
        return cliente.SendAsync(m);
    }
}
