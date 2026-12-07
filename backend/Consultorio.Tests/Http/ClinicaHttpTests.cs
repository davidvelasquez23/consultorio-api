using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Consultorio.Tests.Integracion;

namespace Consultorio.Tests.Http;

/// <summary>CLI-01 a CLI-05 e impresiones por HTTP, con la API dentro de la transacción de la prueba.</summary>
public sealed class ClinicaHttpTests
{
    private const string Contrasena = "Correcta123";

    private static readonly byte[] Pdf = [.. "%PDF-1.4\n% prueba\n"u8, .. new byte[200]];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private static async Task<(HttpClient Cliente, string Token, int UsuarioId)> EntrarAsync(DbPrueba db, ApiFactory api, int rolId,
        int? medicoId = null)
    {
        var usuario = DbPrueba.NombreUnico();
        var id = await db.CrearUsuarioAsync(usuario, Contrasena, rolId, debeCambiarContrasena: false);
        if (medicoId is not null)
            await db.ExecuteAsync("SELECT seg.fn_usuario_medico_ligar(@id, @medicoId, NULL, NULL)", new { id, medicoId });
        var cliente = api.CreateClient();
        return (cliente, await cliente.TokenAsync(usuario, Contrasena), id);
    }

    private static async Task<(HttpClient Cliente, string Token, int UsuarioId)> AdminAsync(DbPrueba db, ApiFactory api) =>
        await EntrarAsync(db, api, await db.RolAdministradorAsync());

    private static async Task<(HttpClient Cliente, string Token, int UsuarioId)> ConPermisosAsync(DbPrueba db, ApiFactory api,
        int? medicoId, params (string, string)[] permisos)
    {
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, permisos);
        return await EntrarAsync(db, api, rol, medicoId);
    }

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

    private static Task<int> MedicoAsync(DbPrueba db, bool conFirma = false) =>
        db.ScalarAsync<int>(
            "INSERT INTO cat.medico (nombre, numero_colegiacion, firma, firma_tipo_mime) VALUES (@n, @col, @firma, @mime) RETURNING medico_id",
            new { n = Nombre("med"), col = DbPrueba.NombreUnico("col"), firma = conFirma ? Png : null, mime = conFirma ? "image/png" : null });

    private static Task<int> AtencionAsync(DbPrueba db, int paciente, int medico) =>
        db.ScalarAsync<int>("SELECT cli.fn_atencion_crear((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @paciente, @medico, NULL, 'Control', NULL, NULL, 'Sano', NULL, NULL, NULL)",
            new { paciente, medico });

    private static Task<int> RecetaAsync(DbPrueba db, int atencion) =>
        db.ScalarAsync<int>(
            """SELECT cli.fn_receta_crear(@atencion, '[{"medicamento":"Suero oral","indicaciones":"Libre demanda","cantidad":2}]', NULL, NULL)""",
            new { atencion });

    private static Task<HttpResponseMessage> SubirAsync(HttpClient cliente, string token, int pacienteId, byte[] bytes,
        string nombre = "examen.pdf", int? atencionId = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(pacienteId.ToString()), "pacienteId" },
            { new StringContent("Hemograma"), "descripcion" },
            { new ByteArrayContent(bytes) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } }, "archivo", nombre }
        };
        if (atencionId is not null) form.Add(new StringContent(atencionId.ToString()!), "atencionId");
        var m = new HttpRequestMessage(HttpMethod.Post, "/api/cli/adjuntos") { Content = form };
        m.Headers.Authorization = new("Bearer", token);
        return cliente.SendAsync(m);
    }

    private static Task<long> BitacoraAsync(DbPrueba db, string entidad, int id, string accion) =>
        db.ScalarAsync<long>("SELECT count(*) FROM seg.bitacora WHERE entidad = @entidad AND entidad_id = @id AND accion = @accion",
            new { entidad, id, accion });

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

    // ---------- CLI-02 Atención ----------

    [Fact]
    public async Task Atencion_por_HTTP_con_medico_fijo_signos_y_edicion_solo_de_su_medico()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var otroMedico = await MedicoAsync(db);
        (string, string)[] permisos = [("CLI-02", "VER"), ("CLI-02", "CREAR"), ("CLI-02", "EDITAR")];
        var (cliente, token, _) = await ConPermisosAsync(db, api, medico, permisos);
        var (otro, tokenOtro, _) = await ConPermisosAsync(db, api, otroMedico, permisos);

        var opciones = await DataAsync(await cliente.GetConTokenAsync("/api/cli/atenciones/opciones", token));
        Assert.Equal(medico, opciones.GetProperty("medicoIdUsuario").GetInt32());
        Assert.Equal(9, opciones.GetProperty("signos").GetArrayLength());
        Assert.Contains(opciones.GetProperty("signos").EnumerateArray(), s => s.GetProperty("codigo").GetString() == "saturacionO2");

        var a = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/cli/atenciones", token, new
        {
            pacienteId = paciente, motivo = "Fiebre",
            signos = new { temperatura = 38.5m, peso = 70m, talla = 170m, presionSistolica = 120m, presionDiastolica = 80m },
            diagnostico = "J00 Rinofaringitis"
        }));
        Assert.Equal(medico, a.GetProperty("medicoId").GetInt32());
        Assert.Equal(24.2m, a.GetProperty("signos").GetProperty("imc").GetDecimal());
        Assert.True(a.GetProperty("puedeEditar").GetBoolean());
        var id = a.GetProperty("atencionId").GetInt32();

        var fuera = await cliente.EnviarAsync(HttpMethod.Post, "/api/cli/atenciones", token,
            new { pacienteId = paciente, motivo = "x", signos = new { temperatura = 50m } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, fuera.StatusCode);
        Assert.Contains("entre 30 y 45", await MensajeAsync(fuera));

        var ajeno = await otro.EnviarAsync(HttpMethod.Put, $"/api/cli/atenciones/{id}", tokenOtro, new { motivo = "Cambio" });
        Assert.Equal(HttpStatusCode.Forbidden, ajeno.StatusCode);
        var lista = await DataAsync(await otro.GetConTokenAsync($"/api/cli/atenciones?pacienteId={paciente}", tokenOtro));
        Assert.False(lista.GetProperty("items")[0].GetProperty("puedeEditar").GetBoolean());

        var editada = await DataAsync(await cliente.EnviarAsync(HttpMethod.Put, $"/api/cli/atenciones/{id}", token,
            new { motivo = "Fiebre alta", signos = new { temperatura = 39m } }));
        Assert.Equal("Fiebre alta", editada.GetProperty("motivo").GetString());
        Assert.Equal(JsonValueKind.Null, editada.GetProperty("signos").GetProperty("peso").ValueKind);
    }

    [Fact]
    public async Task Atender_desde_la_cita_la_marca_atendida()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await AdminAsync(db, api);
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db);
        var cita = await db.ScalarAsync<int>(
            "INSERT INTO pac.cita (sucursal_id, paciente_id, medico_id, inicio, fin) VALUES ((SELECT sucursal_id FROM cfg.sucursal WHERE codigo = 'PRI'), @paciente, @medico, cfg.fn_ahora()::date + time '00:05', cfg.fn_ahora()::date + time '00:35') RETURNING cita_id",
            new { paciente, medico });

        var a = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/cli/atenciones", token,
            new { pacienteId = paciente, medicoId = medico, citaId = cita, motivo = "Control" }));
        Assert.Equal(cita, a.GetProperty("citaId").GetInt32());
        Assert.Equal("ATENDIDA", await db.ScalarAsync<string>("SELECT estado FROM pac.cita WHERE cita_id = @cita", new { cita }));

        var otra = await cliente.EnviarAsync(HttpMethod.Post, "/api/cli/atenciones", token,
            new { pacienteId = paciente, medicoId = medico, citaId = cita, motivo = "Otra" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, otra.StatusCode);
    }

    // ---------- CLI-01 ----------

    [Fact]
    public async Task Antecedentes_por_HTTP_y_permisos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var paciente = await PacienteAsync(db);
        var (cliente, token, _) = await ConPermisosAsync(db, api, null, ("CLI-01", "VER"), ("CLI-01", "CREAR"));

        var a = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/cli/antecedentes", token,
            new { pacienteId = paciente, tipo = "ALERGIA", descripcion = "Sulfas" }));
        Assert.True(a.GetProperty("vigente").GetBoolean());
        var lista = await DataAsync(await cliente.GetConTokenAsync($"/api/cli/antecedentes?pacienteId={paciente}", token));
        Assert.Equal(1, lista.GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.EnviarAsync(HttpMethod.Put,
            $"/api/cli/antecedentes/{a.GetProperty("antecedenteId").GetInt32()}", token,
            new { tipo = "ALERGIA", descripcion = "Sulfas", vigente = false })).StatusCode);
    }

    // ---------- CLI-03 ----------

    [Fact]
    public async Task Recetas_por_HTTP_anular_exige_motivo_y_los_articulos_no_traen_precios()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await AdminAsync(db, api);
        var atencion = await AtencionAsync(db, await PacienteAsync(db), await MedicoAsync(db));
        var articulo = await ClinicaBaseTests.ArticuloAsync(db);

        var r = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/cli/recetas", token, new
        {
            atencionId = atencion,
            lineas = new object[]
            {
                new { articuloId = articulo, indicaciones = "1 tableta cada 8 horas", duracion = "5 días", cantidad = 15 },
                new { medicamento = "Suero oral", indicaciones = "Libre demanda" }
            }
        }));
        Assert.Equal(2, r.GetProperty("lineas").GetArrayLength());
        Assert.Equal("Tableta", r.GetProperty("lineas")[0].GetProperty("presentacion").GetString());
        var id = r.GetProperty("recetaId").GetInt32();

        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetConTokenAsync("/api/cli/recetas", token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await cliente.EnviarAsync(HttpMethod.Post, $"/api/cli/recetas/{id}/anular", token, new { motivo = "" })).StatusCode);
        var anulada = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/cli/recetas/{id}/anular", token,
            new { motivo = "Error de dosis" }));
        Assert.Equal("ANULADA", anulada.GetProperty("estado").GetString());

        var articulos = await DataAsync(await cliente.GetConTokenAsync("/api/cli/recetas/articulos?texto=PRUEBA", token));
        Assert.Equal(20, articulos.GetProperty("limite").GetInt32());
        SinMontos(articulos.GetProperty("items")); // totalFilas es del listado, no un monto
    }

    // ---------- CLI-04 Adjuntos ----------

    [Fact]
    public async Task Adjunto_PDF_se_sube_se_descarga_con_permiso_y_al_anularse_conserva_el_archivo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var paciente = await PacienteAsync(db);
        var (cliente, token, _) = await ConPermisosAsync(db, api, null, ("CLI-04", "VER"), ("CLI-04", "CREAR"), ("CLI-04", "ANULAR"));

        var a = await DataAsync(await SubirAsync(cliente, token, paciente, Pdf, "../../laboratorio.pdf"));
        var id = a.GetProperty("adjuntoId").GetInt32();
        Assert.Equal("application/pdf", a.GetProperty("tipoMime").GetString());
        Assert.Equal("laboratorio.pdf", a.GetProperty("nombreArchivo").GetString());
        Assert.Equal(Pdf.Length, a.GetProperty("tamanoBytes").GetInt32());
        Assert.False(a.TryGetProperty("clave", out _)); // la clave del almacén no sale de la API
        Assert.Single(api.ArchivosEnAlmacen());

        var descarga = await cliente.GetConTokenAsync($"/api/cli/adjuntos/{id}/archivo", token);
        Assert.Equal(HttpStatusCode.OK, descarga.StatusCode);
        Assert.Equal("application/pdf", descarga.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Pdf, await descarga.Content.ReadAsByteArrayAsync());

        var anulado = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/cli/adjuntos/{id}/anular", token,
            new { motivo = "Es de otro paciente" }));
        Assert.Equal("ANULADO", anulado.GetProperty("estado").GetString());
        Assert.Single(api.ArchivosEnAlmacen());
        Assert.Equal(Pdf, await (await cliente.GetConTokenAsync($"/api/cli/adjuntos/{id}/archivo", token)).Content.ReadAsByteArrayAsync());
        Assert.Equal(2L, await BitacoraAsync(db, "cli.adjunto", id, "DESCARGAR"));

        // Ver en el navegador: inline, con la sesión, y en la bitácora como VER
        var ver = await cliente.GetConTokenAsync($"/api/cli/adjuntos/{id}/ver", token);
        Assert.Equal(HttpStatusCode.OK, ver.StatusCode);
        Assert.Equal("inline", ver.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("application/pdf", ver.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Pdf, await ver.Content.ReadAsByteArrayAsync());
        Assert.Equal(1L, await BitacoraAsync(db, "cli.adjunto", id, "VER"));

        // Sin CLI-04 · VER no se descarga
        var (sinPermiso, tokenSin, _) = await ConPermisosAsync(db, api, null, ("CLI-01", "VER"));
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.GetConTokenAsync($"/api/cli/adjuntos/{id}/archivo", tokenSin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sinPermiso.GetConTokenAsync($"/api/cli/adjuntos/{id}/ver", tokenSin)).StatusCode);
        Assert.Equal(2L, await BitacoraAsync(db, "cli.adjunto", id, "DESCARGAR"));
        Assert.Equal(1L, await BitacoraAsync(db, "cli.adjunto", id, "VER"));
    }

    [Fact]
    public async Task Adjunto_rechaza_tipo_falso_y_mas_de_10_MB_y_no_deja_archivos_si_el_registro_falla()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await AdminAsync(db, api);
        var paciente = await PacienteAsync(db);
        var otro = await PacienteAsync(db);
        var atencionDeOtro = await AtencionAsync(db, otro, await MedicoAsync(db));

        var falso = await SubirAsync(cliente, token, paciente, "esto no es un PDF"u8.ToArray(), "examen.pdf");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, falso.StatusCode);
        Assert.Equal("El archivo debe ser PDF, JPG o PNG.", await MensajeAsync(falso));

        var grande = new byte[10 * 1024 * 1024 + 1];
        Pdf.CopyTo(grande, 0);
        var r = await SubirAsync(cliente, token, paciente, grande);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("El archivo no puede pesar más de 10 MB.", await MensajeAsync(r));

        var exacto = new byte[10 * 1024 * 1024];
        Png.CopyTo(exacto, 0);
        Assert.Equal("image/png", (await DataAsync(await SubirAsync(cliente, token, paciente, exacto, "foto.png"))).GetProperty("tipoMime").GetString());
        Assert.Single(api.ArchivosEnAlmacen());

        var ajena = await SubirAsync(cliente, token, paciente, Pdf, atencionId: atencionDeOtro);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, ajena.StatusCode);
        Assert.Single(api.ArchivosEnAlmacen()); // el archivo de la subida fallida se descartó
    }

    // ---------- Impresiones ----------

    [Fact]
    public async Task Impresiones_quedan_en_la_bitacora_y_no_traen_montos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await AdminAsync(db, api);
        var paciente = await PacienteAsync(db);
        var medico = await MedicoAsync(db, conFirma: true);
        var atencion = await AtencionAsync(db, paciente, medico);
        var receta = await RecetaAsync(db, atencion);
        var recetaAnulada = await RecetaAsync(db, atencion);
        await db.ExecuteAsync("SELECT cli.fn_receta_anular(@recetaAnulada, 'Duplicada', NULL, NULL)", new { recetaAnulada });
        await db.ExecuteAsync("SELECT cli.fn_antecedente_crear(@paciente, 'ALERGIA', 'Penicilina', NULL, NULL, NULL)", new { paciente });
        var adjunto = await DataAsync(await SubirAsync(cliente, token, paciente, Pdf, "rx.pdf", atencion));
        var adjuntoAnulado = await DataAsync(await SubirAsync(cliente, token, paciente, Png, "foto.png", atencion));
        await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/cli/adjuntos/{adjuntoAnulado.GetProperty("adjuntoId").GetInt32()}/anular",
            token, new { motivo = "Borrosa" }));

        // IMP-01 Receta, con la firma del médico
        var imp1 = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/cli/recetas/{receta}/impresion", token));
        Assert.Equal("image/png", imp1.GetProperty("medico").GetProperty("firma").GetProperty("tipoMime").GetString());
        Assert.True(imp1.GetProperty("encabezado").TryGetProperty("colorPrimario", out _));
        Assert.Equal(1, imp1.GetProperty("receta").GetProperty("lineas").GetArrayLength());
        SinMontos(imp1);
        Assert.Equal(1L, await BitacoraAsync(db, "cli.receta", receta, "IMPRIMIR"));

        // IMP-02 Nota de consulta, con las alergias, la lista de notas (vacía hasta la Fase 9) y la firma
        // del médico igual que la receta (V026)
        var imp2 = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/cli/atenciones/{atencion}/impresion", token));
        Assert.Equal(1, imp2.GetProperty("alergias").GetArrayLength());
        Assert.Equal(0, imp2.GetProperty("atencion").GetProperty("notas").GetArrayLength());
        Assert.Equal("image/png", imp2.GetProperty("medico").GetProperty("firma").GetProperty("tipoMime").GetString());
        Assert.False(string.IsNullOrEmpty(imp2.GetProperty("medico").GetProperty("numeroColegiacion").GetString()));
        // Atención completa (V027): todas las recetas (la anulada sin líneas, con su motivo) y los adjuntos vigentes
        var recetas = imp2.GetProperty("recetas");
        Assert.Equal(2, recetas.GetArrayLength());
        Assert.Equal(1, recetas[0].GetProperty("lineas").GetArrayLength());
        Assert.Equal("ANULADA", recetas[1].GetProperty("estado").GetString());
        Assert.Equal("Duplicada", recetas[1].GetProperty("motivoAnulacion").GetString());
        Assert.Equal(0, recetas[1].GetProperty("lineas").GetArrayLength());
        var adjuntos = imp2.GetProperty("adjuntos");
        Assert.Equal(1, adjuntos.GetArrayLength());
        Assert.Equal(adjunto.GetProperty("nombreArchivo").GetString(), adjuntos[0].GetProperty("nombreArchivo").GetString());
        Assert.Equal("application/pdf", adjuntos[0].GetProperty("tipoMime").GetString());
        SinMontos(imp2);
        Assert.Equal(1L, await BitacoraAsync(db, "cli.atencion", atencion, "IMPRIMIR"));

        // IMP-03 Expediente completo: por defecto el último año
        var imp3 = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/cli/historial/impresion?pacienteId={paciente}", token));
        Assert.Equal(1, imp3.GetProperty("atenciones").GetArrayLength());
        Assert.Equal(2, imp3.GetProperty("atenciones")[0].GetProperty("recetas").GetArrayLength()); // la vigente y la anulada
        var hoy = await db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora()::date");
        Assert.Equal(DateOnly.FromDateTime(hoy).AddYears(-1).ToString("yyyy-MM-dd"), imp3.GetProperty("desde").GetString());
        SinMontos(imp3);
        Assert.Equal(1L, await BitacoraAsync(db, "pac.paciente", paciente, "IMPRIMIR"));

        // Una receta anulada no se imprime
        await db.ExecuteAsync("SELECT cli.fn_receta_anular(@receta, 'Prueba', NULL, NULL)", new { receta });
        var anulada = await cliente.EnviarAsync(HttpMethod.Post, $"/api/cli/recetas/{receta}/impresion", token);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, anulada.StatusCode);
        Assert.Equal(1L, await BitacoraAsync(db, "cli.receta", receta, "IMPRIMIR"));
    }

    [Fact]
    public async Task Nota_de_consulta_de_un_medico_sin_firma_lleva_sus_datos_sin_imagen()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await AdminAsync(db, api);
        var atencion = await AtencionAsync(db, await PacienteAsync(db), await MedicoAsync(db));

        var imp2 = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/cli/atenciones/{atencion}/impresion", token));
        Assert.Equal(JsonValueKind.Null, imp2.GetProperty("medico").GetProperty("firma").ValueKind);
        Assert.False(string.IsNullOrEmpty(imp2.GetProperty("medico").GetProperty("nombre").GetString()));
    }

    // ---------- Paciente del expediente ----------

    [Fact]
    public async Task Buscar_pacientes_desde_el_expediente_exige_VER_en_PAC_01_o_en_alguna_pantalla_CLI()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var paciente = await PacienteAsync(db);
        var nombre = await db.ScalarAsync<string>("SELECT nombres FROM pac.paciente WHERE paciente_id = @paciente", new { paciente });

        foreach (var permiso in new[] { ("PAC-01", "VER"), ("CLI-04", "VER"), ("CLI-05", "VER") })
        {
            var (cliente, token, _) = await ConPermisosAsync(db, api, null, permiso);
            var lista = await DataAsync(await cliente.GetConTokenAsync($"/api/cli/pacientes?texto={Uri.EscapeDataString(nombre)}", token));
            Assert.Equal(paciente, lista.GetProperty("items")[0].GetProperty("pacienteId").GetInt32());
            var uno = await DataAsync(await cliente.GetConTokenAsync($"/api/cli/pacientes/{paciente}", token));
            Assert.Equal(nombre, uno.GetProperty("nombres").GetString());
        }

        // Sin VER en PAC-01 ni en CLI (aunque tenga la agenda o CREAR en CLI): 403
        var (otro, tokenOtro, _) = await ConPermisosAsync(db, api, null, ("PAC-02", "VER"), ("CLI-01", "CREAR"));
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetConTokenAsync("/api/cli/pacientes?texto=a", tokenOtro)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetConTokenAsync($"/api/cli/pacientes/{paciente}", tokenOtro)).StatusCode);

        var (medico, tokenMedico, _) = await ConPermisosAsync(db, api, null, ("CLI-02", "VER"));
        Assert.Equal(HttpStatusCode.NotFound, (await medico.GetConTokenAsync("/api/cli/pacientes/0", tokenMedico)).StatusCode);
    }

    // ---------- CLI-05 · ELIMINAR ----------

    [Fact]
    public async Task Eliminar_historial_exige_ELIMINAR_sin_cache_confirma_con_el_nombre_y_borra_los_archivos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var paciente = await PacienteAsync(db);
        var nombre = await db.ScalarAsync<string>("SELECT nombres || ' ' || apellidos FROM pac.paciente WHERE paciente_id = @paciente",
            new { paciente });
        await AtencionAsync(db, paciente, await MedicoAsync(db));
        var basicos = new[] { ("CLI-05", "VER"), ("CLI-04", "VER"), ("CLI-04", "CREAR") };
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, basicos);
        var (cliente, token, usuario) = await EntrarAsync(db, api, rol);
        await DataAsync(await SubirAsync(cliente, token, paciente, Pdf));
        await DataAsync(await SubirAsync(cliente, token, paciente, Png, "foto.png"));
        Assert.Equal(2, api.ArchivosEnAlmacen().Count);

        Task<HttpResponseMessage> EliminarAsync(string confirmacion) => cliente.EnviarAsync(HttpMethod.Post, "/api/cli/historial/eliminar",
            token, new { pacienteId = paciente, motivo = "Pedido del paciente", nombreConfirmacion = confirmacion });

        // Sin ELIMINAR: 403 y no se borra nada
        Assert.Equal(HttpStatusCode.Forbidden, (await EliminarAsync(nombre)).StatusCode);
        Assert.Equal(2, api.ArchivosEnAlmacen().Count);

        // Con ELIMINAR (asignado en SEG-04): el nombre equivocado no pasa
        await db.DarPermisosAsync(rol, [.. basicos, ("CLI-05", "ELIMINAR")]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await EliminarAsync("Otra Persona")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.EnviarAsync(HttpMethod.Post, "/api/cli/historial/eliminar", token,
            new { pacienteId = paciente, motivo = "", nombreConfirmacion = nombre })).StatusCode);

        var r = await DataAsync(await EliminarAsync(nombre.ToLowerInvariant()));
        Assert.Equal(1, r.GetProperty("atenciones").GetInt32());
        Assert.Equal(2, r.GetProperty("adjuntos").GetInt32());
        Assert.Equal(0, r.GetProperty("archivosNoBorrados").GetInt32());
        Assert.Empty(api.ArchivosEnAlmacen()); // los archivos salen del almacén después de confirmar
        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM seg.bitacora WHERE accion = 'ELIMINAR' AND entidad = 'pac.paciente' AND entidad_id = @paciente AND usuario_id = @usuario",
            new { paciente, usuario }));

        // Se quita el permiso: la siguiente petición ya no pasa (ELIMINAR no usa la caché de permisos)
        await db.DarPermisosAsync(rol, basicos);
        Assert.Equal(HttpStatusCode.Forbidden, (await EliminarAsync(nombre)).StatusCode);
    }

    [Fact]
    public async Task Con_R2_los_adjuntos_se_suben_se_ven_se_descargan_y_se_borran_al_eliminar_el_historial()
    {
        var r2 = new R2Simulado();
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db, almacen: r2.Almacen());
        var paciente = await PacienteAsync(db);
        var nombre = await db.ScalarAsync<string>("SELECT nombres || ' ' || apellidos FROM pac.paciente WHERE paciente_id = @paciente",
            new { paciente });
        var (cliente, token, _) = await ConPermisosAsync(db, api, null,
            ("CLI-04", "VER"), ("CLI-04", "CREAR"), ("CLI-05", "VER"), ("CLI-05", "ELIMINAR"));

        var id = (await DataAsync(await SubirAsync(cliente, token, paciente, Pdf))).GetProperty("adjuntoId").GetInt32();
        Assert.Single(r2.Objetos);
        Assert.Empty(api.ArchivosEnAlmacen()); // nada en la carpeta local

        Assert.Equal(Pdf, await (await cliente.GetConTokenAsync($"/api/cli/adjuntos/{id}/archivo", token)).Content.ReadAsByteArrayAsync());
        var ver = await cliente.GetConTokenAsync($"/api/cli/adjuntos/{id}/ver", token);
        Assert.Equal(HttpStatusCode.OK, ver.StatusCode);
        Assert.Equal(Pdf, await ver.Content.ReadAsByteArrayAsync());

        // Si el registro en la base falla, el archivo recién subido se descarta de R2
        Assert.False((await SubirAsync(cliente, token, int.MaxValue, Pdf)).IsSuccessStatusCode); // paciente inexistente
        Assert.Single(r2.Objetos);

        var r = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, "/api/cli/historial/eliminar", token,
            new { pacienteId = paciente, motivo = "Prueba con R2", nombreConfirmacion = nombre }));
        Assert.Equal(0, r.GetProperty("archivosNoBorrados").GetInt32());
        Assert.Empty(r2.Objetos);
    }

    [Fact]
    public async Task Imprimir_exige_IMPRIMIR_de_la_pantalla_de_origen()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var paciente = await PacienteAsync(db);
        var atencion = await AtencionAsync(db, paciente, await MedicoAsync(db));
        var receta = await RecetaAsync(db, atencion);
        var (cliente, token, _) = await ConPermisosAsync(db, api, null,
            ("CLI-02", "VER"), ("CLI-03", "VER"), ("CLI-05", "VER"));

        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.EnviarAsync(HttpMethod.Post, $"/api/cli/recetas/{receta}/impresion", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.EnviarAsync(HttpMethod.Post, $"/api/cli/atenciones/{atencion}/impresion", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.EnviarAsync(HttpMethod.Post, $"/api/cli/historial/impresion?pacienteId={paciente}", token)).StatusCode);

        var historial = await DataAsync(await cliente.GetConTokenAsync($"/api/cli/historial?pacienteId={paciente}", token));
        Assert.Equal(2, historial.GetProperty("eventos").GetProperty("items").GetArrayLength());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await cliente.GetConTokenAsync($"/api/cli/historial?pacienteId={paciente}&desde=2026-02-01&hasta=2026-01-01", token)).StatusCode);
    }
}
