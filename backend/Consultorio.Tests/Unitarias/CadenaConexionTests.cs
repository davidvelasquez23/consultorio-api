using Consultorio.Api.Infrastructure;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Consultorio.Tests.Unitarias;

/// <summary>La API y las pruebas aceptan la URL de Render o el formato Npgsql. Datos inventados.</summary>
public sealed class CadenaConexionTests
{
    private static NpgsqlConnectionStringBuilder Leer(string cadena) => new(CadenaConexion.Normalizar(cadena));

    [Theory]
    [InlineData("postgresql://usuario_x:clave_y@db-ficticia.ejemplo.test/base_z")]
    [InlineData("postgres://usuario_x:clave_y@db-ficticia.ejemplo.test/base_z")]
    [InlineData("  POSTGRESQL://usuario_x:clave_y@db-ficticia.ejemplo.test/base_z  ")]
    public void URL_sin_puerto_se_convierte_con_5432_y_SSL_Require(string url)
    {
        var b = Leer(url);

        Assert.Equal("db-ficticia.ejemplo.test", b.Host);
        Assert.Equal(5432, b.Port);
        Assert.Equal("base_z", b.Database);
        Assert.Equal("usuario_x", b.Username);
        Assert.Equal("clave_y", b.Password);
        Assert.Equal(SslMode.Require, b.SslMode);
    }

    [Fact]
    public void URL_con_puerto_sslmode_y_caracteres_codificados()
    {
        var b = Leer("postgresql://usuario%40x:cl%3Ave%2Fy@10.0.0.5:6543/base?sslmode=verify-full");

        Assert.Equal("10.0.0.5", b.Host);
        Assert.Equal(6543, b.Port);
        Assert.Equal("usuario@x", b.Username);
        Assert.Equal("cl:ve/y", b.Password);
        Assert.Equal(SslMode.VerifyFull, b.SslMode);
    }

    [Fact]
    public void Formato_Npgsql_se_usa_tal_cual()
    {
        const string cadena = "Host=db-ficticia.ejemplo.test;Port=5432;Database=base_z;Username=u;Password=p;SSL Mode=Require";

        Assert.Equal(cadena, CadenaConexion.Normalizar(cadena));
    }

    [Fact]
    public void URL_va_sin_Kerberos_y_con_el_tope_de_conexiones_configurado()
    {
        static NpgsqlConnectionStringBuilder Resolver(params KeyValuePair<string, string?>[] valores) =>
            new(ConexionDb.Resolver(new ConfigurationBuilder().AddInMemoryCollection(valores).Build()));
        var url = new KeyValuePair<string, string?>("DATABASE_URL", "postgresql://usuario_x:clave_y@db-ficticia.ejemplo.test/base_z");

        Assert.Equal(GssEncryptionMode.Disable, Resolver(url).GssEncryptionMode);
        Assert.Equal(CadenaConexion.MaximoPorOmision, Resolver(url).MaxPoolSize);
        Assert.Equal(7, Resolver(url, new("BaseDatos:MaximoConexiones", "7")).MaxPoolSize);
    }

    [Fact]
    public void URL_invalida_falla_sin_mostrar_la_cadena()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            CadenaConexion.Normalizar("postgresql://usuario_x:clave_secreta@/"));

        Assert.DoesNotContain("clave_secreta", ex.Message);
        Assert.DoesNotContain("usuario_x", ex.Message);
    }
}
