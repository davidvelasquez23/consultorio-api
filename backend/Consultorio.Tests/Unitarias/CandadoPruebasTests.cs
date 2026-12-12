using Consultorio.Api.Infrastructure;
using Consultorio.Tests.Infraestructura;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Consultorio.Tests.Unitarias;

/// <summary>Las pruebas nunca corren contra producción (Fase 10). Datos inventados.</summary>
public sealed class CandadoPruebasTests
{
    [Theory]
    [InlineData("postgresql://u_ficticio:clave_y@db.ejemplo.test/consultorio_pruebas")]
    [InlineData("Host=db.ejemplo.test;Database=consultorio_pruebas;Username=u_ficticio;Password=clave_y")]
    public void Acepta_una_base_terminada_en_pruebas(string cadena) => Assert.Null(CandadoPruebas.Motivo(cadena));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("postgresql://u_ficticio:clave_y@db.ejemplo.test/clinica_kw1m")]
    [InlineData("postgresql://u_ficticio:clave_y@db.ejemplo.test/CLINICA_KW1M")]
    [InlineData("Host=db.ejemplo.test;Database=clinica_kw1m;Username=u_ficticio;Password=clave_y")]
    [InlineData("postgresql://u_ficticio:clave_y@db.ejemplo.test/otra")]
    [InlineData("postgresql://u_ficticio:clave_y@db.ejemplo.test/_pruebas")]
    [InlineData("postgresql://u_ficticio:clave_y@db.ejemplo.test/consultorio_pruebas_2")]
    [InlineData("postgresql://u_ficticio:clave_y@db.ejemplo.test/otra?x=consultorio_pruebas")]
    [InlineData("Host=db.ejemplo.test;Username=u_ficticio;Password=clave_y")]
    [InlineData("esto no es una cadena clave_y")]
    public void Rechaza_lo_demas_sin_mostrar_la_cadena(string? cadena)
    {
        var motivo = CandadoPruebas.Motivo(cadena);

        Assert.NotNull(motivo);
        Assert.DoesNotContain("clave_y", motivo);
        Assert.DoesNotContain("u_ficticio", motivo);
        Assert.DoesNotContain("ejemplo.test", motivo);
    }

    [Fact]
    public async Task La_API_de_las_pruebas_nunca_usa_la_conexion_real()
    {
        await using var api = new ApiFactory();
        var conexion = api.Services.GetRequiredService<ConexionDb>();

        if (ConexionPrueba.Cadena is null)
            Assert.Throws<InvalidOperationException>(() => conexion.DataSource);
        else
            Assert.EndsWith(CandadoPruebas.Sufijo, new NpgsqlConnectionStringBuilder(conexion.DataSource.ConnectionString).Database);
    }
}
