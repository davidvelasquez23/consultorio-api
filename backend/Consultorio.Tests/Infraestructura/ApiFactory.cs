using System.Net.Http.Json;
using System.Text.Json;
using Consultorio.Api.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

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
            // La API de prueba (cuando no usa la conexión de la prueba) usa la base de pruebas con su pool acotado. Se
            // reemplaza el servicio y no la configuración, porque Program carga después conexion.local.json, con la
            // conexión real. Sin base de pruebas queda sin conexión y falla: nunca cae en la real.
            services.Replace(ServiceDescriptor.Singleton(new ConexionDb(new ConfigurationBuilder()
                .AddInMemoryCollection([new("ConnectionStrings:Consultorio", ConexionPrueba.Cadena)]).Build())));
            if (db is not null)
                services.Replace(ServiceDescriptor.Singleton<IDb>(db)); // instancia: la API no la desecha
            // Siempre un almacén de prueba: nunca el R2 real que pueda tener conexion.local.json.
            services.Replace(ServiceDescriptor.Singleton(almacen ?? new AlmacenLocal(RutaAlmacen)));
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        // Como Db: cada consulta lleva la sucursal de la sesión de la petición en curso
        if (db is not null)
        {
            var sesion = host.Services.GetRequiredService<ISucursalSesion>();
            db.SucursalDeSesion = () => sesion.SucursalId;
        }
        return host;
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

    /// <summary>
    /// Token de la sesión. Si el login pide elegir sucursal (el usuario tiene varias: un administrador cuando la
    /// base tiene más de una activa), entra en la Principal (PRI), que es donde trabajan las pruebas.
    /// </summary>
    public static async Task<string> TokenAsync(this HttpClient cliente, string usuario, string contrasena)
    {
        var r = await cliente.LoginAsync(usuario, contrasena);
        r.EnsureSuccessStatusCode();
        var data = (await r.JsonAsync()).GetProperty("data");
        if (data.TryGetProperty("requiereSucursal", out var requiere) && requiere.ValueKind == JsonValueKind.True)
        {
            var principal = data.GetProperty("sucursales").EnumerateArray()
                .First(s => s.GetProperty("codigo").GetString() == "PRI").GetProperty("sucursalId").GetInt32();
            return await cliente.TokenAsync(usuario, contrasena, principal);
        }
        return data.GetProperty("token").GetString()!;
    }

    /// <summary>Token de la sesión en una sucursal elegida (usuario con varias).</summary>
    public static async Task<string> TokenAsync(this HttpClient cliente, string usuario, string contrasena, int sucursalId)
    {
        var r = await cliente.PostAsJsonAsync("/api/auth/login", new { nombreUsuario = usuario, contrasena, sucursalId });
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
