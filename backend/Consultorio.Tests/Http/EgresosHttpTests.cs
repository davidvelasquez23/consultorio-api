using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Consultorio.Tests.Integracion;

namespace Consultorio.Tests.Http;

/// <summary>EGR-01 Gastos y EGR-02 Consumo interno por HTTP (Fase 7), con la API dentro de la transacción de la prueba.</summary>
public sealed class EgresosHttpTests
{
    private const string Contrasena = "Correcta123";

    private static readonly byte[] Pdf = [.. "%PDF-1.4\n% comprobante\n"u8, .. new byte[100]];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private static readonly (string, string)[] TodoGastos =
        [("EGR-01", "VER"), ("EGR-01", "CREAR"), ("EGR-01", "EDITAR"), ("EGR-01", "ANULAR")];

    private static readonly (string, string)[] TodoConsumos = [("EGR-02", "VER"), ("EGR-02", "CREAR"), ("EGR-02", "ANULAR")];

    /// <summary>Usuario con esos permisos, asignado solo a una sucursal de prueba (el login entra en ella).</summary>
    private static async Task<(HttpClient Cliente, string Token, int Sucursal)> EntrarAsync(DbPrueba db, ApiFactory api,
        params (string, string)[] permisos)
    {
        var sucursal = await db.CrearSucursalAsync();
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, permisos);
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, Contrasena, rol, debeCambiarContrasena: false, sucursal);
        var cliente = api.CreateClient();
        return (cliente, await cliente.TokenAsync(usuario, Contrasena), sucursal);
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage r)
    {
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        return (await r.JsonAsync()).GetProperty("data");
    }

    private static async Task<string?> MensajeAsync(HttpResponseMessage r) => (await r.JsonAsync()).GetProperty("message").GetString();

    private static Task<string> HoyAsync(DbPrueba db) => db.ScalarAsync<string>("SELECT to_char(cfg.fn_ahora(), 'YYYY-MM-DD')");

    private static ByteArrayContent Archivo(byte[] bytes) =>
        new(bytes) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } };

    private static Task<HttpResponseMessage> CrearGastoAsync(HttpClient cliente, string token, int categoria, string fecha,
        string monto = "1500.50", int? proveedor = null, string? numero = null, byte[]? archivo = null, string nombre = "recibo.pdf")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(categoria.ToString()), "categoriaGastoId" },
            { new StringContent(fecha), "fecha" },
            { new StringContent(monto), "monto" },
            { new StringContent("Pago de energía eléctrica"), "descripcion" }
        };
        if (proveedor is not null) form.Add(new StringContent(proveedor.ToString()!), "proveedorId");
        if (numero is not null) form.Add(new StringContent(numero), "numeroDocumento");
        if (archivo is not null) form.Add(Archivo(archivo), "archivo", nombre);
        var m = new HttpRequestMessage(HttpMethod.Post, "/api/egr/gastos") { Content = form };
        m.Headers.Authorization = new("Bearer", token);
        return cliente.SendAsync(m);
    }

    private static Task<HttpResponseMessage> SubirComprobanteAsync(HttpClient cliente, string token, int id, byte[] archivo,
        string nombre = "foto.png")
    {
        var m = new HttpRequestMessage(HttpMethod.Post, $"/api/egr/gastos/{id}/comprobante")
        {
            Content = new MultipartFormDataContent { { Archivo(archivo), "archivo", nombre } }
        };
        m.Headers.Authorization = new("Bearer", token);
        return cliente.SendAsync(m);
    }

    // ---------- EGR-01 ----------

    [Fact]
    public async Task Gasto_con_comprobante_se_crea_edita_reemplaza_el_comprobante_y_anula_en_la_sucursal_de_la_sesion()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, sucursal) = await EntrarAsync(db, api, TodoGastos);
        var cat = await EgresosBaseTests.CategoriaAsync(db);
        var sistema = await db.ScalarAsync<int>("SELECT categoria_gasto_id FROM cat.categoria_gasto WHERE codigo = 'COMPRAS'");
        var prov = await ComprasBaseTests.ProveedorAsync(db);
        var hoy = await HoyAsync(db);

        // Opciones: categorías activas (con las de sistema marcadas) y proveedores
        var opciones = await DataAsync(await cliente.GetConTokenAsync("/api/egr/gastos/opciones", token));
        var categorias = opciones.GetProperty("categorias").EnumerateArray().ToList();
        Assert.Contains(categorias, c => c.GetProperty("categoriaGastoId").GetInt32() == sistema && c.GetProperty("esSistema").GetBoolean());
        Assert.Contains(categorias, c => c.GetProperty("categoriaGastoId").GetInt32() == cat);
        Assert.Contains(opciones.GetProperty("proveedores").EnumerateArray(), p => p.GetProperty("proveedorId").GetInt32() == prov);

        var r = await CrearGastoAsync(cliente, token, cat, hoy, proveedor: prov, numero: "REC-001", archivo: Pdf, nombre: "../luz.pdf");
        var gasto = await DataAsync(r);
        Assert.StartsWith("Gasto registrado", await MensajeAsync(r));
        var id = gasto.GetProperty("egresoId").GetInt32();
        Assert.Equal("MANUAL", gasto.GetProperty("origen").GetString());
        Assert.Equal(1500.50m, gasto.GetProperty("monto").GetDecimal());
        Assert.Equal(hoy, gasto.GetProperty("fecha").GetString());
        Assert.True(gasto.GetProperty("editableFechaMonto").GetBoolean());
        var comprobante = gasto.GetProperty("comprobante");
        Assert.Equal("luz.pdf", comprobante.GetProperty("nombreArchivo").GetString());
        Assert.Equal("application/pdf", comprobante.GetProperty("tipoMime").GetString());
        Assert.False(comprobante.TryGetProperty("clave", out _)); // la clave del almacén no sale de la API
        Assert.Single(api.ArchivosEnAlmacen());
        Assert.Contains("comprobantes", api.ArchivosEnAlmacen()[0]);
        Assert.Equal(sucursal, await db.ScalarAsync<int>("SELECT sucursal_id FROM egr.egreso WHERE egreso_id = @id", new { id }));

        // Ver y descargar solo por la API
        var primero = comprobante.GetProperty("comprobanteId").GetInt32();
        var ver = await cliente.GetConTokenAsync($"/api/egr/gastos/comprobantes/{primero}/ver", token);
        Assert.Equal(HttpStatusCode.OK, ver.StatusCode);
        Assert.Equal("inline", ver.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("nosniff", ver.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(Pdf, await ver.Content.ReadAsByteArrayAsync());
        var descarga = await cliente.GetConTokenAsync($"/api/egr/gastos/comprobantes/{primero}/archivo", token);
        Assert.Equal("attachment", descarga.Content.Headers.ContentDisposition!.DispositionType);

        // Editar: monto y descripción
        var editado = await DataAsync(await cliente.EnviarAsync(HttpMethod.Put, $"/api/egr/gastos/{id}", token, new
        {
            categoriaGastoId = cat, fecha = hoy, monto = 1600m, proveedorId = prov, numeroDocumento = "REC-001",
            descripcion = "Pago de energía (corregido)"
        }));
        Assert.Equal(1600m, editado.GetProperty("monto").GetDecimal());
        Assert.False(string.IsNullOrEmpty(editado.GetProperty("usuarioModificacion").GetString()));

        // Reemplazar el comprobante: el anterior se conserva
        var conNuevo = await DataAsync(await SubirComprobanteAsync(cliente, token, id, Png));
        Assert.Equal("image/png", conNuevo.GetProperty("comprobante").GetProperty("tipoMime").GetString());
        Assert.Equal(2, conNuevo.GetProperty("comprobantes").GetInt32());
        var historial = conNuevo.GetProperty("historial").EnumerateArray().ToList();
        Assert.Equal([true, false], historial.Select(h => h.GetProperty("vigente").GetBoolean()));
        Assert.Equal(2, api.ArchivosEnAlmacen().Count);
        Assert.Equal(Pdf, await (await cliente.GetConTokenAsync($"/api/egr/gastos/comprobantes/{primero}/archivo", token))
            .Content.ReadAsByteArrayAsync());

        // Listado y detalle
        var listado = await DataAsync(await cliente.GetConTokenAsync("/api/egr/gastos?origen=manual&texto=rec-0", token));
        Assert.Equal(1, listado.GetProperty("totalFilas").GetInt32());
        Assert.True(!listado.GetProperty("items")[0].TryGetProperty("historial", out var h) || h.ValueKind == JsonValueKind.Null);

        var anulado = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/egr/gastos/{id}/anular", token,
            new { motivo = "Registrado dos veces" }));
        Assert.Equal("ANULADO", anulado.GetProperty("estado").GetString());
        Assert.Equal("Registrado dos veces", anulado.GetProperty("motivoAnulacion").GetString());

        // Sin comprobante también se crea; un categoría de sistema no
        Assert.Equal(JsonValueKind.Null,
            (await DataAsync(await CrearGastoAsync(cliente, token, cat, hoy))).GetProperty("comprobante").ValueKind);
        var deSistema = await CrearGastoAsync(cliente, token, sistema, hoy);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, deSistema.StatusCode);
    }

    [Fact]
    public async Task El_comprobante_se_valida_por_su_contenido_y_si_el_registro_falla_no_deja_archivos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await EntrarAsync(db, api, TodoGastos);
        var cat = await EgresosBaseTests.CategoriaAsync(db);
        var hoy = await HoyAsync(db);

        var falso = await CrearGastoAsync(cliente, token, cat, hoy, archivo: "no soy un PDF"u8.ToArray());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, falso.StatusCode);
        Assert.Equal("El archivo debe ser PDF, JPG o PNG.", await MensajeAsync(falso));

        var vacio = await CrearGastoAsync(cliente, token, cat, hoy, archivo: []);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, vacio.StatusCode);

        var grande = new byte[10 * 1024 * 1024 + 1];
        Pdf.CopyTo(grande, 0);
        var r = await CrearGastoAsync(cliente, token, cat, hoy, archivo: grande);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("El archivo no puede pesar más de 10 MB.", await MensajeAsync(r));
        Assert.Empty(api.ArchivosEnAlmacen());

        // El archivo es válido pero el gasto no (fecha futura): el archivo se descarta
        var futura = DateOnly.Parse(hoy).AddDays(1).ToString("yyyy-MM-dd");
        var invalido = await CrearGastoAsync(cliente, token, cat, futura, archivo: Pdf);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalido.StatusCode);
        Assert.Equal("La fecha del gasto no puede ser futura.", await MensajeAsync(invalido));
        Assert.Empty(api.ArchivosEnAlmacen());

        // Comprobante para un gasto que no existe: 404 y sin archivo
        var noExiste = await SubirComprobanteAsync(cliente, token, int.MaxValue, Png);
        Assert.Equal(HttpStatusCode.NotFound, noExiste.StatusCode);
        Assert.Empty(api.ArchivosEnAlmacen());
        var sinArchivo = new HttpRequestMessage(HttpMethod.Post, "/api/egr/gastos/1/comprobante") { Content = new MultipartFormDataContent() };
        sinArchivo.Headers.Authorization = new("Bearer", token);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.SendAsync(sinArchivo)).StatusCode); // formulario sin partes
    }

    [Fact]
    public async Task Errores_de_negocio_y_filtros_no_validos_se_responden_sin_detalles_de_la_base()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, sucursal) = await EntrarAsync(db, api, TodoGastos);
        var cat = await EgresosBaseTests.CategoriaAsync(db);
        var prov = await ComprasBaseTests.ProveedorAsync(db);
        var hoy = await HoyAsync(db);

        await DataAsync(await CrearGastoAsync(cliente, token, cat, hoy, proveedor: prov, numero: "R-9"));
        var repetido = await CrearGastoAsync(cliente, token, cat, hoy, proveedor: prov, numero: "r-9");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, repetido.StatusCode);
        Assert.StartsWith("Ya hay un gasto vigente de", await MensajeAsync(repetido));

        var sinProveedor = await CrearGastoAsync(cliente, token, cat, hoy, numero: "R-10");
        Assert.Equal("Para registrar el número de documento, elija el proveedor.", await MensajeAsync(sinProveedor));

        // Un egreso que no es manual: no se edita ni se anula en Gastos
        var a = await InventarioBaseTests.ArticuloAsync(db);
        var compra = await ComprasBaseTests.CompraAsync(db, sucursal, prov, "C-1", (a, 1, 5m));
        var deCompra = await db.ScalarAsync<int>("SELECT egreso_id FROM egr.egreso WHERE origen = 'COMPRA' AND origen_id = @compra", new { compra });
        var r = await cliente.EnviarAsync(HttpMethod.Post, $"/api/egr/gastos/{deCompra}/anular", token, new { motivo = "x" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.StartsWith("Solo los gastos manuales", await MensajeAsync(r));
        var detalle = await DataAsync(await cliente.GetConTokenAsync($"/api/egr/gastos/{deCompra}", token));
        Assert.Equal("Compra · Fact. C-1", detalle.GetProperty("origenReferencia").GetString());

        // Validación del modelo (sin llegar a la base)
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.EnviarAsync(HttpMethod.Put, $"/api/egr/gastos/{deCompra}", token,
            new { categoriaGastoId = 0, monto = 1m, descripcion = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.EnviarAsync(HttpMethod.Post, "/api/egr/gastos/1/anular", token,
            new { motivo = "" })).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetConTokenAsync("/api/egr/gastos/2147483647", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await cliente.GetConTokenAsync("/api/egr/gastos/comprobantes/2147483647/ver", token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetConTokenAsync("/api/egr/gastos?origen=OTRO", token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetConTokenAsync("/api/egr/gastos?estado=BORRADO", token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await cliente.GetConTokenAsync("/api/egr/gastos?desde=2026-12-10&hasta=2026-12-01", token)).StatusCode);
    }

    [Fact]
    public async Task Cada_accion_de_gastos_exige_su_permiso_y_el_comprobante_no_se_lee_sin_EGR01_VER()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (admin, tokenAdmin, sucursal) = await EntrarAsync(db, api, TodoGastos);
        var cat = await EgresosBaseTests.CategoriaAsync(db);
        var hoy = await HoyAsync(db);
        var gasto = await DataAsync(await CrearGastoAsync(admin, tokenAdmin, cat, hoy, archivo: Pdf));
        var id = gasto.GetProperty("egresoId").GetInt32();
        var comprobante = gasto.GetProperty("comprobante").GetProperty("comprobanteId").GetInt32();

        // Solo VER, en la misma sucursal
        var rol = await db.CrearRolAsync();
        await db.DarPermisosAsync(rol, ("EGR-01", "VER"));
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, Contrasena, rol, debeCambiarContrasena: false, sucursal);
        var cliente = api.CreateClient();
        var token = await cliente.TokenAsync(usuario, Contrasena);

        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync("/api/egr/gastos", token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await cliente.GetConTokenAsync($"/api/egr/gastos/comprobantes/{comprobante}/ver", token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await CrearGastoAsync(cliente, token, cat, hoy)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.EnviarAsync(HttpMethod.Put, $"/api/egr/gastos/{id}", token,
            new { categoriaGastoId = cat, fecha = hoy, monto = 1m, descripcion = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SubirComprobanteAsync(cliente, token, id, Png)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cliente.EnviarAsync(HttpMethod.Post, $"/api/egr/gastos/{id}/anular", token,
            new { motivo = "x" })).StatusCode);

        // Sin EGR-01 no se ve nada, ni el comprobante
        var (otro, tokenOtro, _) = await EntrarAsync(db, api, ("EGR-02", "VER"));
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetConTokenAsync("/api/egr/gastos", tokenOtro)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetConTokenAsync("/api/egr/gastos/opciones", tokenOtro)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await otro.GetConTokenAsync($"/api/egr/gastos/comprobantes/{comprobante}/archivo", tokenOtro)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await api.CreateClient().GetAsync($"/api/egr/gastos/comprobantes/{comprobante}/ver")).StatusCode);

        // Con EGR-01 en otra sucursal: el comprobante no existe para ella
        var (ajeno, tokenAjeno, _) = await EntrarAsync(db, api, TodoGastos);
        Assert.Equal(HttpStatusCode.NotFound,
            (await ajeno.GetConTokenAsync($"/api/egr/gastos/comprobantes/{comprobante}/ver", tokenAjeno)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ajeno.GetConTokenAsync($"/api/egr/gastos/{id}", tokenAjeno)).StatusCode);
    }

    // ---------- EGR-02 ----------

    [Fact]
    public async Task Consumo_desde_una_atencion_saca_la_existencia_genera_el_egreso_y_se_anula()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, sucursal) = await EntrarAsync(db, api, [.. TodoConsumos, ("EGR-01", "VER"), ("CLI-05", "VER")]);
        var a = await InventarioBaseTests.ArticuloAsync(db, costo: 2.5m);
        await InventarioBaseTests.AjusteAsync(db, sucursal, "INVENTARIO_INICIAL", (a, 10));
        var nombre = await db.ScalarAsync<string>("SELECT nombre FROM cat.articulo WHERE articulo_id = @a", new { a });
        var paciente = await db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES (@n, 'Prueba', DATE '1990-01-01', 'M') RETURNING paciente_id",
            new { n = "[PRUEBA] " + DbPrueba.NombreUnico("pac") });
        var medico = await db.ScalarAsync<int>("INSERT INTO cat.medico (nombre) VALUES ('[PRUEBA] Médico') RETURNING medico_id");
        var atencion = await db.ScalarAsync<int>(
            "SELECT cli.fn_atencion_crear(@sucursal, @paciente, @medico, NULL, 'Curación', NULL, NULL, NULL, NULL, NULL, NULL)",
            new { sucursal, paciente, medico });

        // "Insumos usados" de CLI-02: la atención trae al paciente
        var at = await DataAsync(await cliente.GetConTokenAsync($"/api/egr/consumos/atenciones/{atencion}", token));
        Assert.Equal(paciente, at.GetProperty("pacienteId").GetInt32());
        var articulos = await DataAsync(await cliente.GetConTokenAsync($"/api/egr/consumos/articulos?texto={Uri.EscapeDataString(nombre)}", token));
        Assert.Equal(10, articulos.GetProperty("items")[0].GetProperty("existencia").GetInt32());

        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/egr/consumos", token, new
        {
            pacienteId = paciente, atencionId = atencion, observacion = "  Curación de herida  ",
            lineas = new[] { new { articuloId = a, cantidad = 4 } }
        });
        var consumo = await DataAsync(r);
        var id = consumo.GetProperty("consumoId").GetInt32();
        Assert.Equal($"Consumo N.º {id} registrado.", await MensajeAsync(r));
        Assert.Equal(10m, consumo.GetProperty("total").GetDecimal());
        Assert.Equal("Curación de herida", consumo.GetProperty("observacion").GetString());
        Assert.Equal(atencion, consumo.GetProperty("atencionId").GetInt32());
        Assert.Equal("VIGENTE", consumo.GetProperty("egresoEstado").GetString());
        var linea = consumo.GetProperty("detalle")[0];
        Assert.Equal((4, 2.5m, 6), (linea.GetProperty("cantidad").GetInt32(), linea.GetProperty("costoUnitario").GetDecimal(),
            linea.GetProperty("existenciaResultante").GetInt32()));
        Assert.Equal(sucursal, await db.ScalarAsync<int>("SELECT sucursal_id FROM egr.consumo WHERE consumo_id = @id", new { id }));

        // El egreso aparece en EGR-01 con su referencia
        var egresos = await DataAsync(await cliente.GetConTokenAsync("/api/egr/gastos?origen=CONSUMO", token));
        Assert.Equal($"Consumo N.º {id}", egresos.GetProperty("items")[0].GetProperty("origenReferencia").GetString());

        // CLI-05: el consumo aparece en el historial del paciente
        var historial = await DataAsync(await cliente.GetConTokenAsync($"/api/cli/historial?pacienteId={paciente}", token));
        Assert.Contains(historial.GetProperty("eventos").GetProperty("items").EnumerateArray(),
            e => e.GetProperty("tipo").GetString() == "CONSUMO" && e.GetProperty("referenciaId").GetInt32() == id);

        var listado = await DataAsync(await cliente.GetConTokenAsync($"/api/egr/consumos?pacienteId={paciente}&estado=vigente", token));
        Assert.Equal(1, listado.GetProperty("totalFilas").GetInt32());

        var anulado = await DataAsync(await cliente.EnviarAsync(HttpMethod.Post, $"/api/egr/consumos/{id}/anular", token,
            new { motivo = "Se registró de más" }));
        Assert.Equal("ANULADO", anulado.GetProperty("estado").GetString());
        Assert.Equal("ANULADO", anulado.GetProperty("egresoEstado").GetString());
        Assert.Equal(10, await Fac.ExistenciaAsync(db, sucursal, a));
    }

    [Fact]
    public async Task Consumo_sin_existencia_o_con_datos_no_validos_se_rechaza_y_cada_accion_exige_su_permiso()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, _) = await EntrarAsync(db, api, TodoConsumos);
        var a = await InventarioBaseTests.ArticuloAsync(db);

        var r = await cliente.EnviarAsync(HttpMethod.Post, "/api/egr/consumos", token,
            new { lineas = new[] { new { articuloId = a, cantidad = 1 } } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.DoesNotContain("egr.", await MensajeAsync(r));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cliente.EnviarAsync(HttpMethod.Post, "/api/egr/consumos", token,
            new { lineas = Array.Empty<object>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.EnviarAsync(HttpMethod.Post, "/api/egr/consumos", token,
            new { observacion = new string('x', 501), lineas = new[] { new { articuloId = a, cantidad = 1 } } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.EnviarAsync(HttpMethod.Post, "/api/egr/consumos/2147483647/anular", token,
            new { motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetConTokenAsync("/api/egr/consumos/2147483647", token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cliente.GetConTokenAsync("/api/egr/consumos/atenciones/2147483647", token)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await cliente.GetConTokenAsync("/api/egr/consumos?estado=X", token)).StatusCode);

        // Solo VER: lista y busca pacientes, pero no registra ni anula ni busca artículos
        var (lector, tokenLector, _) = await EntrarAsync(db, api, ("EGR-02", "VER"));
        Assert.Equal(HttpStatusCode.OK, (await lector.GetConTokenAsync("/api/egr/consumos", tokenLector)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await lector.GetConTokenAsync("/api/egr/consumos/pacientes", tokenLector)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lector.GetConTokenAsync("/api/egr/consumos/articulos", tokenLector)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lector.EnviarAsync(HttpMethod.Post, "/api/egr/consumos", tokenLector,
            new { lineas = new[] { new { articuloId = a, cantidad = 1 } } })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await lector.EnviarAsync(HttpMethod.Post, "/api/egr/consumos/1/anular", tokenLector,
            new { motivo = "x" })).StatusCode);

        // Sin EGR-02 no se ve nada
        var (otro, tokenOtro, _) = await EntrarAsync(db, api, ("EGR-01", "VER"));
        Assert.Equal(HttpStatusCode.Forbidden, (await otro.GetConTokenAsync("/api/egr/consumos", tokenOtro)).StatusCode);
    }

    [Fact]
    public async Task Sin_EGR02_VER_el_historial_no_muestra_los_insumos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        await using var api = new ApiFactory(db);
        var (cliente, token, sucursal) = await EntrarAsync(db, api, ("CLI-05", "VER"));
        var a = await InventarioBaseTests.ArticuloAsync(db, costo: 1m);
        await InventarioBaseTests.AjusteAsync(db, sucursal, "INVENTARIO_INICIAL", (a, 5));
        var paciente = await db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES ('[PRUEBA] Insumos', 'Prueba', DATE '1990-01-01', 'M') RETURNING paciente_id");
        await db.ScalarAsync<int>(
            "SELECT egr.fn_consumo_registrar(@sucursal, @paciente, NULL, NULL, @lineas::jsonb, @usuario, NULL)",
            new { sucursal, paciente, lineas = InventarioBaseTests.Lineas((a, 1)), usuario = await InventarioBaseTests.UsuarioAdminAsync(db) });

        var historial = await DataAsync(await cliente.GetConTokenAsync($"/api/cli/historial?pacienteId={paciente}", token));
        Assert.DoesNotContain(historial.GetProperty("eventos").GetProperty("items").EnumerateArray(),
            e => e.GetProperty("tipo").GetString() == "CONSUMO");
    }
}
