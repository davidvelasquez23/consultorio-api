using System.Net;
using System.Net.Http.Json;
using Consultorio.Api.Infrastructure;
using Consultorio.Tests.Infraestructura;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Consultorio.Tests.Unitarias;

/// <summary>IP real del cliente detrás del proxy (bitácora y límite del login).</summary>
public sealed class IpClienteTests
{
    private const string Encabezado = "CF-Connecting-IP";

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData(" 203.0.113.7 ", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    [InlineData("203.0.113.7, 10.0.0.1", null)]
    [InlineData("no-es-una-ip", null)]
    [InlineData("", null)]
    public void Lee_una_sola_IP_valida(string valor, string? esperada)
    {
        var encabezados = new HeaderDictionary { [Encabezado] = valor };
        Assert.Equal(esperada is null ? null : IPAddress.Parse(esperada), IpCliente.Leer(encabezados, Encabezado));
    }

    [Fact]
    public void Sin_encabezado_o_repetido_no_hay_IP()
    {
        Assert.Null(IpCliente.Leer(new HeaderDictionary(), Encabezado));
        Assert.Null(IpCliente.Leer(new HeaderDictionary { [Encabezado] = new(["203.0.113.7", "203.0.113.8"]) }, Encabezado));
    }

    private static async Task<HttpStatusCode> LoginVacioAsync(HttpClient cliente, string ip)
    {
        // Cuerpo vacío: lo rechaza la validación (400) sin llegar a la base
        var m = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login") { Content = JsonContent.Create(new { }) };
        m.Headers.Add(Encabezado, ip);
        return (await cliente.SendAsync(m)).StatusCode;
    }

    [Fact]
    public async Task Con_el_encabezado_configurado_cada_cliente_tiene_su_propio_limite_de_ingresos()
    {
        await using var api = new ApiFactory(limiteLogin: 1);
        var cliente = api.WithWebHostBuilder(b => b.UseSetting(IpCliente.Configuracion, Encabezado)).CreateClient();

        Assert.Equal(HttpStatusCode.BadRequest, await LoginVacioAsync(cliente, "203.0.113.7"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await LoginVacioAsync(cliente, "203.0.113.7"));
        Assert.Equal(HttpStatusCode.BadRequest, await LoginVacioAsync(cliente, "203.0.113.8"));
    }

    [Fact]
    public async Task Sin_configurarlo_el_encabezado_se_ignora()
    {
        await using var api = new ApiFactory(limiteLogin: 1);
        var cliente = api.CreateClient();

        Assert.Equal(HttpStatusCode.BadRequest, await LoginVacioAsync(cliente, "203.0.113.7"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await LoginVacioAsync(cliente, "203.0.113.8"));
    }
}
