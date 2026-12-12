using System.Net;
using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Consultorio.Tests.Integracion;

namespace Consultorio.Tests.Http;

/// <summary>
/// CFG-05 Cierre de mes por HTTP (Fase 9C), con la API dentro de la transacción de la prueba. En la colección sin
/// paralelismo de las pruebas de concurrencia (ver <see cref="CierreMesBaseTests"/>).
/// </summary>
[Collection(ColeccionInventarioConcurrencia.Nombre)]
public sealed class CierreMesHttpTests
{
    private const string Contrasena = "Correcta123";
    private const string Ruta = "/api/cfg/cierre-mes";

    private static async Task<(HttpClient Cliente, string Token)> EntrarAsync(DbPrueba db, ApiFactory api,
        params (string Pantalla, string Accion)[] permisos)
    {
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, permisos);
        var nombre = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(nombre, Contrasena, rol, debeCambiarContrasena: false);
        var cliente = api.CreateClient();
        return (cliente, await cliente.TokenAsync(nombre, Contrasena));
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage r)
    {
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return (await r.JsonAsync()).GetProperty("data");
    }

    private static readonly (string, string)[] Todos = [("CFG-05", "VER"), ("CFG-05", "EDITAR"), ("CFG-05", "ANULAR")];

    [Fact]
    public async Task CFG_05_cierra_en_orden_reabre_el_ultimo_con_motivo_y_muestra_historial_y_foto()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        await Cierre.GastoAntiguoAsync(db);
        var (cliente, token) = await EntrarAsync(db, api, Todos);

        var estado = await DataAsync(await cliente.GetConTokenAsync(Ruta, token));
        Assert.Equal((2001, 3), Cierre.Mes(estado.GetProperty("siguiente")));
        Assert.True(estado.GetProperty("puedeCerrar").GetBoolean());
        Assert.Equal(JsonValueKind.Array, estado.GetProperty("avisos").GetProperty("cajasAbiertas").ValueKind);

        // Cuerpo inválido (400) y reglas de la base (422)
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.EnviarAsync(HttpMethod.Post, $"{Ruta}/cerrar", token,
            new { anio = 2001, mes = 13 })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cliente.EnviarAsync(HttpMethod.Post, $"{Ruta}/cerrar", token,
            new { anio = 2001, mes = 4 })).StatusCode);

        var r = await cliente.EnviarAsync(HttpMethod.Post, $"{Ruta}/cerrar", token, new { anio = 2001, mes = 3 });
        var foto = await DataAsync(r);
        Assert.Equal("Mes 03/2001 cerrado.", (await r.JsonAsync()).GetProperty("message").GetString());
        Assert.Equal(1, foto.GetProperty("version").GetInt32());
        Assert.Equal(JsonValueKind.Object, foto.GetProperty("foto").ValueKind);
        var h1 = foto.GetProperty("cierreMesHistorialId").GetInt32();

        // "Hoy" del sistema trae el último mes cerrado (para la ayuda visual del frontend)
        Assert.Equal("2001-03", (await DataAsync(await cliente.GetConTokenAsync("/api/sistema/fecha", token)))
            .GetProperty("ultimoMesCerrado").GetString());

        // Reabrir: motivo obligatorio (400), solo el último (422)
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.EnviarAsync(HttpMethod.Post, $"{Ruta}/reabrir", token,
            new { anio = 2001, mes = 3, motivo = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cliente.EnviarAsync(HttpMethod.Post, $"{Ruta}/reabrir", token,
            new { anio = 2001, mes = 2, motivo = "No es el último" })).StatusCode);
        r = await cliente.EnviarAsync(HttpMethod.Post, $"{Ruta}/reabrir", token,
            new { anio = 2001, mes = 3, motivo = "Faltó una compra" });
        estado = await DataAsync(r);
        Assert.Equal("Mes 03/2001 reabierto.", (await r.JsonAsync()).GetProperty("message").GetString());
        Assert.Equal((2001, 3), Cierre.Mes(estado.GetProperty("siguiente")));

        // Historial: lo más reciente primero; la foto solo de un CIERRE (404 si no)
        var historial = await DataAsync(await cliente.GetConTokenAsync($"{Ruta}/historial", token));
        var filas = historial.GetProperty("items").EnumerateArray()
            .Where(f => f.GetProperty("anio").GetInt32() == 2001).ToArray();
        Assert.Equal(["REAPERTURA", "CIERRE"], filas.Select(f => f.GetProperty("accion").GetString()!).ToArray());
        Assert.Equal("Faltó una compra", filas[0].GetProperty("motivo").GetString());
        var reapertura = filas[0].GetProperty("cierreMesHistorialId").GetInt32();

        var guardada = await DataAsync(await cliente.GetConTokenAsync($"{Ruta}/historial/{h1}", token));
        Assert.Equal(foto.GetProperty("foto").GetRawText(), guardada.GetProperty("foto").GetRawText());
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetConTokenAsync($"{Ruta}/historial/{reapertura}", token)).StatusCode);
    }

    [Fact]
    public async Task CFG_05_exige_ver_para_consultar_editar_para_cerrar_y_anular_para_reabrir()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        await Cierre.GastoAntiguoAsync(db);

        var (sinNada, t0) = await EntrarAsync(db, api, ("CFG-01", "VER"));
        Assert.Equal(HttpStatusCode.Forbidden, (await sinNada.GetConTokenAsync(Ruta, t0)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinNada.GetConTokenAsync($"{Ruta}/historial", t0)).StatusCode);

        var (soloVer, t1) = await EntrarAsync(db, api, ("CFG-05", "VER"));
        await DataAsync(await soloVer.GetConTokenAsync(Ruta, t1));
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.EnviarAsync(HttpMethod.Post, $"{Ruta}/cerrar", t1,
            new { anio = 2001, mes = 3 })).StatusCode);

        var (cierra, t2) = await EntrarAsync(db, api, ("CFG-05", "VER"), ("CFG-05", "EDITAR"));
        await DataAsync(await cierra.EnviarAsync(HttpMethod.Post, $"{Ruta}/cerrar", t2, new { anio = 2001, mes = 3 }));
        Assert.Equal(HttpStatusCode.Forbidden, (await cierra.EnviarAsync(HttpMethod.Post, $"{Ruta}/reabrir", t2,
            new { anio = 2001, mes = 3, motivo = "Corrección" })).StatusCode);

        var (reabre, t3) = await EntrarAsync(db, api, ("CFG-05", "VER"), ("CFG-05", "ANULAR"));
        await DataAsync(await reabre.EnviarAsync(HttpMethod.Post, $"{Ruta}/reabrir", t3,
            new { anio = 2001, mes = 3, motivo = "Corrección" }));
    }
}
