using System.Net;
using Consultorio.Api.Infrastructure;
using Consultorio.Tests.Infraestructura;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Consultorio.Tests.Unitarias;

/// <summary>/health (Fase 10): no está lista hasta que la base y R2 respondan una vez. Sin base ni red.</summary>
public sealed class SaludTests
{
    private sealed class Falsa(string nombre, bool bien = true) : IComprobacionSalud
    {
        public bool Bien { get; set; } = bien;
        public int Veces { get; private set; }
        public string Nombre => nombre;

        public Task ComprobarAsync(CancellationToken ct)
        {
            Veces++;
            return Bien ? Task.CompletedTask : throw new InvalidOperationException("Host=secreto;Password=secreto");
        }
    }

    private sealed class Colgada : IComprobacionSalud
    {
        public string Nombre => "colgada";
        public Task ComprobarAsync(CancellationToken ct) => Task.Delay(Timeout.Infinite, ct);
    }

    private sealed class Registro : ILogger<SaludArranque>
    {
        public List<string> Mensajes { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel n, EventId id, TState estado, Exception? e, Func<TState, Exception?, string> f) =>
            Mensajes.Add(f(estado, e) + e);
    }

    private sealed class Entorno(string nombre) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = nombre;
        public string ApplicationName { get; set; } = "Pruebas";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static async Task<HealthStatus> Estado(SaludArranque s) =>
        (await s.CheckHealthAsync(new HealthCheckContext())).Status;

    [Fact]
    public async Task No_esta_lista_hasta_que_respondan_las_dos_y_despues_ya_no_consulta()
    {
        var baseDatos = new Falsa("base");
        var r2 = new Falsa("R2", bien: false);
        using var salud = new SaludArranque([baseDatos, r2], new Registro());

        Assert.Equal(HealthStatus.Unhealthy, await Estado(salud));
        r2.Bien = true;
        Assert.Equal(HealthStatus.Healthy, await Estado(salud));

        // Una falla posterior no saca a la API de servicio
        baseDatos.Bien = r2.Bien = false;
        Assert.Equal(HealthStatus.Healthy, await Estado(salud));
        Assert.Equal(1, baseDatos.Veces);
        Assert.Equal(2, r2.Veces);
    }

    [Fact]
    public async Task El_log_dice_que_fallo_sin_datos_de_la_conexion()
    {
        var log = new Registro();
        using var salud = new SaludArranque([new Falsa("base de datos", bien: false)], log);
        await Estado(salud);
        var m = Assert.Single(log.Mensajes);
        Assert.Contains("base de datos", m);
        Assert.DoesNotContain("secreto", m);
    }

    [Fact]
    public async Task Si_algo_no_contesta_responde_antes_de_los_5_segundos_de_Render()
    {
        using var salud = new SaludArranque([new Colgada()], new Registro());
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(HealthStatus.Unhealthy, await Estado(salud));
        Assert.True(reloj.Elapsed < TimeSpan.FromSeconds(5), $"Tardó {reloj.Elapsed}.");
    }

    [Fact]
    public async Task R2_con_buena_configuracion_pasa_y_no_escribe()
    {
        var r2 = new R2Simulado();
        using var almacen = r2.Almacen();
        await new SaludAlmacen(almacen, new Entorno("Production")).ComprobarAsync(default);
        Assert.Equal(HttpMethod.Get, Assert.Single(r2.Peticiones).Metodo);
        Assert.Empty(r2.Objetos);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "Unauthorized")]
    [InlineData(HttpStatusCode.Forbidden, "SignatureDoesNotMatch")]
    [InlineData(HttpStatusCode.Forbidden, "AccessDenied")]
    [InlineData(HttpStatusCode.NotFound, "NoSuchBucket")]
    public async Task R2_con_token_o_bucket_malo_no_esta_lista(HttpStatusCode estado, string codigo)
    {
        using var almacen = new R2Simulado { Rechazo = (estado, codigo) }.Almacen();
        var log = new Registro();
        using var salud = new SaludArranque([new SaludAlmacen(almacen, new Entorno("Production"))], log);
        Assert.Equal(HealthStatus.Unhealthy, await Estado(salud));
        Assert.Contains(codigo, Assert.Single(log.Mensajes));
    }

    [Fact]
    public async Task La_carpeta_local_solo_vale_en_desarrollo()
    {
        var local = new AlmacenLocal(Path.GetTempPath());
        await new SaludAlmacen(local, new Entorno("Development")).ComprobarAsync(default);
        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await new SaludAlmacen(local, new Entorno("Production")).ComprobarAsync(default));
    }

    [Fact]
    public async Task Sin_conexion_a_la_base_falla()
    {
        await using var conexion = new ConexionDb(new ConfigurationBuilder().Build());
        await Assert.ThrowsAsync<InvalidOperationException>(() => new SaludBase(conexion).ComprobarAsync(default));
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK, "Healthy")]
    [InlineData(false, HttpStatusCode.ServiceUnavailable, "Unhealthy")]
    public async Task Health_responde_sin_token_y_sin_detalles(bool bien, HttpStatusCode estado, string cuerpo)
    {
        await using var api = new ApiFactory();
        await using var conFalsas = api.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<IComprobacionSalud>();
            s.AddSingleton<IComprobacionSalud>(new Falsa("base de datos", bien));
        }));
        var r = await conFalsas.CreateClient().GetAsync("/health");
        Assert.Equal(estado, r.StatusCode);
        Assert.Equal(cuerpo, await r.Content.ReadAsStringAsync());
    }
}
