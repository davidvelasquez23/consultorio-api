using System.Net;
using System.Text.Json;
using Consultorio.Tests.Infraestructura;

namespace Consultorio.Tests.Http;

/// <summary>Fase 9A por HTTP: notas aclaratorias, constancias e incapacidades (CLI-02) e IMP-04.</summary>
public sealed class NotasConstanciasHttpTests
{
    private const string Contrasena = "Correcta123";

    private static async Task<(HttpClient Cliente, string Token, int UsuarioId)> EntrarAsync(DbPrueba db, ApiFactory api, int rolId,
        int? medicoId = null)
    {
        var usuario = DbPrueba.NombreUnico();
        var id = await db.CrearUsuarioAsync(usuario, Contrasena, rolId, debeCambiarContrasena: false);
        if (medicoId is not null)
            await db.ExecuteAsync("UPDATE seg.usuario SET medico_id = @medicoId WHERE usuario_id = @id", new { id, medicoId });
        var cliente = api.CreateClient();
        return (cliente, await cliente.TokenAsync(usuario, Contrasena), id);
    }

    private static async Task<(HttpClient Cliente, string Token, int UsuarioId)> ConPermisosAsync(DbPrueba db, ApiFactory api,
        int? medicoId, params (string, string)[] permisos)
    {
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, permisos);
        return await EntrarAsync(db, api, rol, medicoId);
    }

    private static readonly (string, string)[] Todos =
        [("CLI-02", "VER"), ("CLI-02", "CREAR"), ("CLI-02", "EDITAR"), ("CLI-02", "ANULAR"), ("CLI-02", "IMPRIMIR")];

    private static string Nombre(string prefijo) => "[PRUEBA] " + DbPrueba.NombreUnico(prefijo);

    private static async Task<JsonElement> DataAsync(HttpResponseMessage r)
    {
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return (await r.JsonAsync()).GetProperty("data");
    }

    private static async Task<string> MensajeAsync(HttpResponseMessage r) =>
        (await r.JsonAsync()).GetProperty("message").GetString()!;

    private static Task<int> PacienteAsync(DbPrueba db) =>
        db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES (@n, 'Prueba', DATE '1990-05-10', 'F') RETURNING paciente_id",
            new { n = Nombre("pac") });

    private static Task<int> MedicoAsync(DbPrueba db) =>
        db.ScalarAsync<int>("INSERT INTO cat.medico (nombre) VALUES (@n) RETURNING medico_id", new { n = Nombre("med") });

    private static async Task<int> AtencionAsync(DbPrueba db, int paciente, int medico, int diasAtras = 0)
    {
        var id = await db.ScalarAsync<int>(
            "INSERT INTO cli.atencion (sucursal_id, paciente_id, medico_id, motivo, diagnostico) VALUES ((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @paciente, @medico, 'Control', 'Gripe') RETURNING atencion_id",
            new { paciente, medico });
        if (diasAtras > 0)
            await db.ExecuteAsync("UPDATE cli.atencion SET fecha = fecha - make_interval(days => @diasAtras) WHERE atencion_id = @id",
                new { id, diasAtras });
        return id;
    }

    /// <summary>Ninguna propiedad del JSON es un monto (las impresiones clínicas no los muestran).</summary>
    private static void SinMontos(JsonElement e)
    {
        string[] montos = ["precio", "costo", "total", "monto", "subtotal", "impuesto", "descuento", "isv"];
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject())
                {
                    Assert.DoesNotContain(montos, m => p.Name.Contains(m, StringComparison.OrdinalIgnoreCase));
                    SinMontos(p.Value);
                }
                break;
            case JsonValueKind.Array:
                foreach (var x in e.EnumerateArray()) SinMontos(x);
                break;
        }
    }

    [Fact]
    public async Task Incapacidad_y_nota_por_HTTP_de_punta_a_punta()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var (cliente, token, _) = await ConPermisosAsync(db, api, medico, Todos);
        var hoy = await AtencionAsync(db, paciente, medico);
        var ayer = await AtencionAsync(db, paciente, medico, 1);

        // Acciones: hoy se emite la incapacidad pero no la nota; ayer, la nota
        var acciones = await DataAsync(await cliente.GetConTokenAsync($"/api/cli/atenciones/{hoy}/acciones", token));
        Assert.False(acciones.GetProperty("puedeNota").GetBoolean());
        Assert.True(acciones.GetProperty("puedeIncapacidad").GetBoolean());
        var inicioMinimo = DateOnly.Parse(acciones.GetProperty("inicioMinimo").GetString()!);
        Assert.Equal(inicioMinimo.AddDays(7), DateOnly.Parse(acciones.GetProperty("inicioMaximo").GetString()!));
        Assert.True((await DataAsync(await cliente.GetConTokenAsync($"/api/cli/atenciones/{ayer}/acciones", token)))
            .GetProperty("puedeNota").GetBoolean());

        // Incapacidad: inicio por omisión la fecha de la atención
        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/cli/constancias", token,
            new { atencionId = hoy, tipo = "INCAPACIDAD", diasReposo = 3, texto = "Gripe" });
        Assert.Equal("Incapacidad emitida.", await MensajeAsync(r));
        var c = await DataAsync(r);
        Assert.Equal(medico, c.GetProperty("medicoId").GetInt32());
        Assert.Equal(inicioMinimo, DateOnly.Parse(c.GetProperty("fechaInicio").GetString()!));
        Assert.Equal(inicioMinimo.AddDays(2), DateOnly.Parse(c.GetProperty("fechaFin").GetString()!));
        Assert.True(c.GetProperty("puedeAnular").GetBoolean());
        var id = c.GetProperty("constanciaId").GetInt32();

        var fuera = await cliente.EnviarAsync(HttpMethod.Post, "/api/cli/constancias", token,
            new { atencionId = hoy, tipo = "INCAPACIDAD", diasReposo = 3, fechaInicio = inicioMinimo.AddDays(8) });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, fuera.StatusCode);
        Assert.Contains("7 días después", await MensajeAsync(fuera));

        var lista = await DataAsync(await cliente.GetConTokenAsync($"/api/cli/constancias?atencionId={hoy}", token));
        Assert.Equal(1, lista.GetProperty("totalFilas").GetInt32());

        // IMP-04: sin montos, con firma y sello
        var imp = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/cli/constancias/{id}/impresion", token, new { }));
        SinMontos(imp);
        Assert.True(imp.GetProperty("medico").TryGetProperty("sello", out _));
        Assert.True(imp.GetProperty("medico").TryGetProperty("firma", out _));

        // Anular y la anulada no se imprime
        var anulada = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/cli/constancias/{id}/anular", token,
            new { motivo = "Error de días" }));
        Assert.Equal("ANULADA", anulada.GetProperty("estado").GetString());
        var otraVez = await cliente.EnviarAsync(HttpMethod.Post, $"/api/cli/constancias/{id}/impresion", token, new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, otraVez.StatusCode);

        // Notas: la de hoy no; la de ayer sí
        var notaHoy = await cliente.EnviarAsync(HttpMethod.Post, "/api/cli/notas", token, new { atencionId = hoy, texto = "x" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, notaHoy.StatusCode);
        var nota = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/cli/notas", token,
            new { atencionId = ayer, texto = "Se aclara el diagnóstico." }));
        Assert.Equal("Se aclara el diagnóstico.", nota.GetProperty("texto").GetString());
        var notas = await DataAsync(await cliente.GetConTokenAsync($"/api/cli/notas?atencionId={ayer}", token));
        Assert.Equal(1, notas.GetArrayLength());
    }

    [Fact]
    public async Task Cada_accion_exige_su_permiso_y_las_reglas_de_quien_responden_403_sin_detalles_de_la_base()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var otroMedico = await MedicoAsync(db);
        var (cliente, token, _) = await ConPermisosAsync(db, api, medico, Todos);
        var (soloVer, tokenVer, _) = await ConPermisosAsync(db, api, otroMedico, ("CLI-02", "VER"));
        var (recepcion, tokenRecepcion, _) = await ConPermisosAsync(db, api, null, Todos);
        var hoy = await AtencionAsync(db, paciente, medico);
        var ayer = await AtencionAsync(db, paciente, medico, 1);
        var id = (await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/cli/constancias", token,
            new { atencionId = hoy, tipo = "CONSTANCIA", texto = "Asistió a consulta." }))).GetProperty("constanciaId").GetInt32();

        // Solo VER: lista, pero no crea, anula, imprime ni agrega notas
        Assert.Equal(HttpStatusCode.OK, (await soloVer.GetConTokenAsync($"/api/cli/constancias?pacienteId={paciente}", tokenVer)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.EnviarAsync(HttpMethod.Post, "/api/cli/constancias", tokenVer,
            new { atencionId = hoy, tipo = "CONSTANCIA", texto = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.EnviarAsync(HttpMethod.Post, $"/api/cli/constancias/{id}/anular", tokenVer,
            new { motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.EnviarAsync(HttpMethod.Post, $"/api/cli/constancias/{id}/impresion", tokenVer,
            new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await soloVer.EnviarAsync(HttpMethod.Post, "/api/cli/notas", tokenVer,
            new { atencionId = ayer, texto = "x" })).StatusCode);

        // Con todos los permisos, pero sin médico ligado: la base responde 403 (NO_AUTORIZADO), sin detalles
        foreach (var (url, cuerpo) in new (string, object)[]
                 {
                     ("/api/cli/constancias", new { atencionId = hoy, tipo = "CONSTANCIA", texto = "x" }),
                     ("/api/cli/notas", new { atencionId = ayer, texto = "x" }),
                     ($"/api/cli/constancias/{id}/anular", new { motivo = "x" })
                 })
        {
            var r = await recepcion.EnviarAsync(HttpMethod.Post, url, tokenRecepcion, cuerpo);
            Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
            var texto = await r.Content.ReadAsStringAsync();
            Assert.DoesNotContain("cli.", texto);
            Assert.DoesNotContain("Postgres", texto);
        }

        var noExiste = await cliente.EnviarAsync(HttpMethod.Post, "/api/cli/constancias/0/impresion", token, new { });
        Assert.Equal(HttpStatusCode.NotFound, noExiste.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetConTokenAsync("/api/cli/constancias", token)).StatusCode);
    }

    [Fact]
    public async Task Eliminar_historial_por_HTTP_informa_notas_y_constancias()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var (cliente, token, _) = await ConPermisosAsync(db, api, medico, Todos);
        var (admin, tokenAdmin, _) = await EntrarAsync(db, api, await db.RolAdministradorAsync());
        var ayer = await AtencionAsync(db, paciente, medico, 1);
        await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/cli/notas", token, new { atencionId = ayer, texto = "Nota" }));
        await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/cli/constancias", token,
            new { atencionId = ayer, tipo = "INCAPACIDAD", diasReposo = 2 }));
        var nombre = await db.ScalarAsync<string>("SELECT nombres || ' ' || apellidos FROM pac.paciente WHERE paciente_id = @paciente", new { paciente });

        var r = await DataAsync(await admin.EnviarAsync(HttpMethod.Post, "/api/cli/historial/eliminar", tokenAdmin,
            new { pacienteId = paciente, motivo = "Pedido", nombreConfirmacion = nombre }));
        Assert.Equal(1, r.GetProperty("notas").GetInt32());
        Assert.Equal(1, r.GetProperty("constancias").GetInt32());
        Assert.Equal(1, r.GetProperty("atenciones").GetInt32());
    }
}
