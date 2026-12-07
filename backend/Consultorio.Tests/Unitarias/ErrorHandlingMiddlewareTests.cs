using System.Text.Json;
using Consultorio.Api.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Consultorio.Tests.Unitarias;

/// <summary>Regla: los errores de negocio se traducen sin exponer la base.</summary>
public sealed class ErrorHandlingMiddlewareTests
{
    private static PostgresException Pg(string sqlState, string mensaje, string? hint = null, string? restriccion = null) =>
        new(mensaje, "ERROR", "ERROR", sqlState, hint: hint, constraintName: restriccion);

    private static async Task<(int Status, JsonElement Json, string Texto)> EjecutarAsync(Exception ex)
    {
        var ctx = new DefaultHttpContext();
        ctx.Response.Body = new MemoryStream();
        var mw = new ErrorHandlingMiddleware(_ => throw ex, NullLogger<ErrorHandlingMiddleware>.Instance);

        await mw.InvokeAsync(ctx);

        ctx.Response.Body.Position = 0;
        var texto = await new StreamReader(ctx.Response.Body).ReadToEndAsync();
        return (ctx.Response.StatusCode, JsonDocument.Parse(texto).RootElement.Clone(), texto);
    }

    [Theory]
    [InlineData(null, 422)]
    [InlineData("NO_ENCONTRADO", 404)]
    [InlineData("BLOQUEADO", 423)]
    [InlineData("NO_AUTORIZADO", 403)]
    public async Task Codigo_51xxx_devuelve_su_mensaje_y_el_HTTP_de_su_tipo(string? hint, int esperado)
    {
        var (status, json, _) = await EjecutarAsync(Pg("51001", "La bitácora no se modifica ni se borra.", hint));

        Assert.Equal(esperado, status);
        Assert.False(json.GetProperty("success").GetBoolean());
        Assert.Equal("La bitácora no se modifica ni se borra.", json.GetProperty("message").GetString());
        Assert.Equal("51001", json.GetProperty("data").GetProperty("codigo").GetString());
    }

    [Fact]
    public async Task Confirmacion_devuelve_409_con_la_accion_a_confirmar()
    {
        var (status, json, _) = await EjecutarAsync(
            Pg("51601", "No hay existencia suficiente de Acetaminofén 500 mg.", "CONFIRMAR:SIN_STOCK"));

        Assert.Equal(409, status);
        Assert.Equal("SIN_STOCK", json.GetProperty("data").GetProperty("confirmacion").GetString());
        Assert.Equal("No hay existencia suficiente de Acetaminofén 500 mg.", json.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Unicidad_conocida_da_mensaje_de_negocio_y_desconocida_uno_generico()
    {
        var (s1, j1, _) = await EjecutarAsync(Pg("23505", "duplicate key value violates unique constraint", restriccion: "uq_usuario_nombre_usuario"));
        var (s2, j2, t2) = await EjecutarAsync(Pg("23505", "duplicate key value violates unique constraint", restriccion: "uq_tabla_secreta"));

        Assert.Equal(409, s1);
        Assert.Equal("Ya existe un usuario con ese nombre de usuario.", j1.GetProperty("message").GetString());
        Assert.Equal(409, s2);
        Assert.Equal(ErrorHandlingMiddleware.MsgDuplicado, j2.GetProperty("message").GetString());
        Assert.DoesNotContain("uq_tabla_secreta", t2);
    }

    [Fact]
    public async Task Error_del_motor_devuelve_500_generico_sin_detalles_de_la_base()
    {
        var (status, json, texto) = await EjecutarAsync(
            Pg("42P01", "relation \"seg.tabla_interna\" does not exist"));

        Assert.Equal(500, status);
        Assert.Equal(ErrorHandlingMiddleware.MsgGenerico, json.GetProperty("message").GetString());
        Assert.DoesNotContain("seg.tabla_interna", texto);
        Assert.DoesNotContain("PostgresException", texto);
        Assert.DoesNotContain("42P01", texto);
    }

    [Fact]
    public async Task Excepcion_cualquiera_devuelve_500_generico_sin_su_mensaje()
    {
        var (status, json, texto) = await EjecutarAsync(
            new InvalidOperationException("Host=servidor-secreto;Password=clave"));

        Assert.Equal(500, status);
        Assert.Equal(ErrorHandlingMiddleware.MsgGenerico, json.GetProperty("message").GetString());
        Assert.DoesNotContain("servidor-secreto", texto);
        Assert.DoesNotContain("clave", texto);
    }

    [Fact]
    public async Task Codigo_fuera_del_rango_de_negocio_no_se_trata_como_negocio()
    {
        var (status, _, texto) = await EjecutarAsync(Pg("51900", "mensaje interno"));

        Assert.Equal(500, status);
        Assert.DoesNotContain("mensaje interno", texto);
    }
}
