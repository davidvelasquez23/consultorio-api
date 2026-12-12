using System.Net;
using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Consultorio.Tests.Integracion;

namespace Consultorio.Tests.Http;

/// <summary>Fase 9D por HTTP: estado del paciente, búsquedas por pantalla y filtro de estado de roles.</summary>
public sealed class PacientesEstadoHttpTests
{
    private const string Contrasena = "Correcta123";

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

    private static async Task<int[]> IdsAsync(HttpClient cliente, string token, string url) =>
        (await DataAsync(await cliente.GetConTokenAsync(url, token))).GetProperty("items").EnumerateArray()
            .Select(p => p.GetProperty("pacienteId").GetInt32()).ToArray();

    [Fact]
    public async Task PAC_01_desactiva_y_reactiva_con_motivo_y_EDITAR()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var paciente = await EstadoPaciente.PacienteAsync(db);
        var url = $"/api/pac/pacientes/{paciente}/estado";

        var (soloVer, t0) = await EntrarAsync(db, api, ("PAC-01", "VER"));
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.EnviarAsync(HttpMethod.Put, url, t0,
            new { activo = false, motivo = "Se mudó" })).StatusCode);

        var (cliente, token) = await EntrarAsync(db, api, ("PAC-01", "VER"), ("PAC-01", "EDITAR"));
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.EnviarAsync(HttpMethod.Put, url, token,
            new { activo = false, motivo = "" })).StatusCode);

        var r = await cliente.EnviarAsync(HttpMethod.Put, url, token, new { activo = false, motivo = "Se mudó" });
        var p = await DataAsync(r);
        Assert.Equal("Paciente desactivado.", (await r.JsonAsync()).GetProperty("message").GetString());
        Assert.False(p.GetProperty("activo").GetBoolean());
        Assert.Equal("Se mudó", p.GetProperty("motivoEstado").GetString());
        Assert.False(string.IsNullOrEmpty(p.GetProperty("usuarioEstado").GetString()));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cliente.EnviarAsync(HttpMethod.Put, url, token,
            new { activo = false, motivo = "Otra vez" })).StatusCode);

        r = await cliente.EnviarAsync(HttpMethod.Put, url, token, new { activo = true, motivo = "Volvió" });
        Assert.True((await DataAsync(r)).GetProperty("activo").GetBoolean());
        Assert.Equal("Paciente reactivado.", (await r.JsonAsync()).GetProperty("message").GetString());

        // Con una cita programada a futuro no se desactiva (422)
        await EstadoPaciente.CitaAsync(db, paciente, 5);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cliente.EnviarAsync(HttpMethod.Put, url, token,
            new { activo = false, motivo = "Se mudó" })).StatusCode);
    }

    [Fact]
    public async Task Las_busquedas_para_registrar_omiten_inactivos_y_las_de_consulta_los_incluyen()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var nombre = DbPrueba.NombreUnico("inact");
        var paciente = await db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES (@nombre, 'Prueba', DATE '1990-05-10', 'F') RETURNING paciente_id",
            new { nombre });
        await EstadoPaciente.CambiarAsync(db, paciente, false);
        var (cliente, token) = await EntrarAsync(db, api,
            ("PAC-01", "VER"), ("PAC-02", "VER"), ("FAC-01", "VER"), ("EGR-02", "VER"), ("REP-06", "VER"));
        var texto = Uri.EscapeDataString(nombre);

        // PAC-01: el selector de estado
        Assert.Contains(paciente, await IdsAsync(cliente, token, $"/api/pac/pacientes?texto={texto}"));
        Assert.Contains(paciente, await IdsAsync(cliente, token, $"/api/pac/pacientes?texto={texto}&activo=false"));
        Assert.DoesNotContain(paciente, await IdsAsync(cliente, token, $"/api/pac/pacientes?texto={texto}&activo=true"));

        // Para registrar: sin inactivos
        Assert.DoesNotContain(paciente, await IdsAsync(cliente, token, $"/api/pac/citas/pacientes?texto={texto}"));
        Assert.DoesNotContain(paciente, await IdsAsync(cliente, token, $"/api/fac/pacientes?texto={texto}"));
        Assert.DoesNotContain(paciente, await IdsAsync(cliente, token, $"/api/egr/consumos/pacientes?texto={texto}"));

        // Para consultar: con inactivos (expediente, filtro de consumos y REP-06)
        Assert.Contains(paciente, await IdsAsync(cliente, token, $"/api/cli/pacientes?texto={texto}"));
        Assert.Contains(paciente, await IdsAsync(cliente, token, $"/api/egr/consumos/pacientes?texto={texto}&todos=true"));
        var rep = await DataAsync(await cliente.GetConTokenAsync($"/api/rep/pacientes?texto={texto}", token));
        Assert.False(Assert.Single(rep.GetProperty("items").EnumerateArray()).GetProperty("activo").GetBoolean());
    }

    [Fact]
    public async Task SEG_03_filtra_roles_por_estado()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var inactivo = await db.CrearRolAsync();
        await db.ExecuteAsync("UPDATE seg.rol SET activo = false WHERE rol_id = @inactivo", new { inactivo });
        var (cliente, token) = await EntrarAsync(db, api, ("SEG-03", "VER"));

        async Task<int[]> RolesAsync(string q) =>
            (await DataAsync(await cliente.GetConTokenAsync($"/api/seg/roles{q}", token))).EnumerateArray()
                .Select(r => r.GetProperty("rolId").GetInt32()).ToArray();

        Assert.Contains(inactivo, await RolesAsync(""));
        Assert.Contains(inactivo, await RolesAsync("?activo=false"));
        Assert.DoesNotContain(inactivo, await RolesAsync("?activo=true"));
        Assert.All((await DataAsync(await cliente.GetConTokenAsync("/api/seg/roles?activo=true", token))).EnumerateArray(),
            r => Assert.True(r.GetProperty("activo").GetBoolean()));
    }
}
