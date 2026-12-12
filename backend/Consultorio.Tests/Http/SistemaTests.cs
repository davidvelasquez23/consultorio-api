using System.Net;
using System.Net.Http.Json;
using Consultorio.Api.Auth;
using Consultorio.Tests.Infraestructura;

namespace Consultorio.Tests.Http;

/// <summary>En la colección sin paralelismo del cierre de mes: el último mes cerrado no cambia a media prueba.</summary>
[Collection(Consultorio.Tests.Integracion.ColeccionInventarioConcurrencia.Nombre)]
public sealed class SistemaTests
{
    [Fact]
    public async Task Fecha_del_sistema_coincide_con_la_hora_de_Honduras_de_la_base()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, "Correcta123");
        await using var api = new ApiFactory(db);
        var cliente = api.CreateClient();
        var token = await cliente.TokenAsync(usuario, "Correcta123");

        var r = await cliente.GetConTokenAsync("/api/sistema/fecha", token);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var data = (await r.JsonAsync()).GetProperty("data");
        var baseHoy = await db.ScalarAsync<string>("SELECT to_char(cfg.fn_ahora(), 'YYYY-MM-DD')");
        var baseAhora = await db.ScalarAsync<string>("SELECT to_char(cfg.fn_ahora(), 'YYYY-MM-DD\"T\"HH24:MI:SS')");
        Assert.Equal(baseHoy, data.GetProperty("hoy").GetString());
        Assert.Equal(baseAhora, data.GetProperty("ahora").GetString());
        Assert.Equal(await db.ScalarAsync<string?>("SELECT to_char(cfg.fn_mes_ultimo_cerrado(), 'YYYY-MM')"),
            data.GetProperty("ultimoMesCerrado").GetString());
    }

    [Fact]
    public async Task Fecha_del_sistema_exige_token()
    {
        await using var api = new ApiFactory();
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/sistema/fecha")).StatusCode);
    }

    [Fact]
    public async Task Consultorio_publico_sin_token_devuelve_nombre_y_colores_de_la_base()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await db.ExecuteAsync(
            // Sin logo de login: no depende de si el consultorio real ya subió uno (todo se revierte)
            """
            UPDATE cfg.consultorio SET nombre = '[PRUEBA] Clínica', color_primario = '#112233', color_secundario = '#FFEEDD',
                   logo_login = NULL, logo_login_tipo_mime = NULL
             WHERE consultorio_id IS NOT NULL
            """);
        await using var api = new ApiFactory(db);

        var r = await api.CreateClient().GetAsync("/api/sistema/consultorio-publico");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var data = (await r.JsonAsync()).GetProperty("data");
        Assert.Equal("[PRUEBA] Clínica", data.GetProperty("nombre").GetString());
        Assert.Equal("#112233", data.GetProperty("colorPrimario").GetString());
        Assert.Equal("#FFEEDD", data.GetProperty("colorSecundario").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, data.GetProperty("logo").ValueKind);
    }

    [Fact]
    public async Task Health_responde_sin_token()
    {
        await using var api = new ApiFactory();
        Assert.Equal(HttpStatusCode.OK, (await api.CreateClient().GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task El_login_tiene_limite_de_peticiones_por_IP()
    {
        await using var api = new ApiFactory(limiteLogin: 2);
        var cliente = api.CreateClient();

        // Cuerpo vacío: lo rechaza la validación (400) sin llegar a la base.
        var r1 = await cliente.PostAsJsonAsync("/api/auth/login", new { });
        var r2 = await cliente.PostAsJsonAsync("/api/auth/login", new { });
        var r3 = await cliente.PostAsJsonAsync("/api/auth/login", new { });

        Assert.Equal(HttpStatusCode.BadRequest, r1.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, r2.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, r3.StatusCode);
        Assert.Equal(Seguridad.MsgDemasiadosIntentos, (await r3.JsonAsync()).GetProperty("message").GetString());
    }
}
