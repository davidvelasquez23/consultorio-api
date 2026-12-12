using System.Net;
using System.Text.Json;
using Consultorio.Tests.Infraestructura;
using Consultorio.Tests.Integracion;

namespace Consultorio.Tests.Http;

/// <summary>
/// Fase 7 (revisión de listados): cada listado con tope devuelve como mucho su límite, informa el total y avisa que
/// está truncado. Una prueba por listado (los de proveedores, pacientes de PAC-01 y usuarios ya tenían la suya). Los
/// datos se crean dentro de la transacción de la prueba: 201 filas, más que cualquier tope (200 o 20).
/// </summary>
public sealed class ListadosConTopeHttpTests
{
    private const string Contrasena = "Correcta123";
    private const int Filas = 201;

    private sealed record Contexto(DbPrueba Db, int Sucursal, string Marca, int Admin);

    /// <summary>Prepara los datos, entra como administrador en una sucursal de prueba y revisa el tope del listado.</summary>
    private static async Task ProbarAsync(Func<Contexto, Task<string>> preparar, string? propiedad = null)
    {
        await using var db = await DbPrueba.AbrirAsync();
        var sucursal = await db.CrearSucursalAsync();
        var usuario = DbPrueba.NombreUnico();
        await db.CrearUsuarioAsync(usuario, Contrasena, await db.RolAdministradorAsync(), debeCambiarContrasena: false, sucursal);
        var marca = "tope" + Guid.NewGuid().ToString("N")[..10];
        var url = await preparar(new Contexto(db, sucursal, marca, await InventarioBaseTests.UsuarioAdminAsync(db)));

        await using var api = new ApiFactory(db);
        var cliente = api.CreateClient();
        var r = await cliente.GetConTokenAsync(url, await cliente.TokenAsync(usuario, Contrasena, sucursal));
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{url} → {(int)r.StatusCode}: {await r.Content.ReadAsStringAsync()}");
        var data = (await r.JsonAsync()).GetProperty("data");
        var listado = propiedad is null ? data : data.GetProperty(propiedad);

        var limite = listado.GetProperty("limite").GetInt32();
        Assert.True(limite is 20 or 200, $"{url}: límite {limite}");
        Assert.Equal(limite, listado.GetProperty("items").GetArrayLength());
        Assert.True(listado.GetProperty("totalFilas").GetInt64() > limite, $"{url}: totalFilas no supera el límite");
        Assert.True(listado.GetProperty("truncado").GetBoolean(), $"{url}: no avisa que está truncado");
        Assert.False(listado.GetProperty("items")[0].TryGetProperty("totalFilas", out _));
    }

    private static string Texto(Contexto c) => Uri.EscapeDataString(c.Marca);

    private static Task<string> HoyAsync(DbPrueba db) => db.ScalarAsync<string>("SELECT to_char(cfg.fn_ahora(), 'YYYY-MM-DD')");

    // ---------- Datos ----------

    private static Task ArticulosAsync(Contexto c, int minima = 0) =>
        c.Db.ExecuteAsync(
            """
            WITH cat AS (INSERT INTO cat.categoria_articulo (nombre) VALUES ('[PRUEBA] ' || @m) RETURNING categoria_articulo_id)
            INSERT INTO cat.articulo (nombre, presentacion, categoria_articulo_id, impuesto_id, precio, costo_promedio, existencia_minima)
            SELECT '[PRUEBA] ' || @m || ' ' || g, 'Unidad', cat.categoria_articulo_id, (SELECT min(impuesto_id) FROM cat.impuesto), 10, 1, @minima
            FROM cat, generate_series(1, @n) g
            """, new { m = c.Marca, n = Filas, minima });

    private static Task PacientesAsync(Contexto c) =>
        c.Db.ExecuteAsync(
            """
            INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo)
            SELECT '[PRUEBA] ' || @m || ' ' || g, 'Tope', DATE '2000-01-01', 'F' FROM generate_series(1, @n) g
            """, new { m = c.Marca, n = Filas });

    /// <summary>Un paciente con 201 atenciones (en la sucursal de la sesión); devuelve el paciente.</summary>
    private static async Task<int> PacienteConAtencionesAsync(Contexto c)
    {
        var paciente = await c.Db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES ('[PRUEBA] ' || @m, 'Tope', DATE '2000-01-01', 'F') RETURNING paciente_id",
            new { m = c.Marca });
        var medico = await c.Db.ScalarAsync<int>("INSERT INTO cat.medico (nombre) VALUES ('[PRUEBA] ' || @m) RETURNING medico_id",
            new { m = c.Marca });
        await c.Db.ExecuteAsync(
            "SELECT cli.fn_atencion_crear(@suc, @paciente, @medico, NULL, 'Control ' || g, NULL, NULL, NULL, NULL, NULL, NULL) FROM generate_series(1, @n) g",
            new { suc = c.Sucursal, paciente, medico, n = Filas });
        return paciente;
    }

    /// <summary>Un artículo con 201 ajustes de +1 en la sucursal; devuelve el artículo.</summary>
    private static async Task<int> ArticuloConAjustesAsync(Contexto c)
    {
        var a = await InventarioBaseTests.ArticuloAsync(c.Db);
        await c.Db.ExecuteAsync(
            "SELECT inv.fn_ajuste_registrar(@suc, 'OTRO', 'Tope ' || g, @lineas::jsonb, @admin, NULL) FROM generate_series(1, @n) g",
            new { suc = c.Sucursal, lineas = InventarioBaseTests.Lineas((a, 1)), admin = c.Admin, n = Filas });
        return a;
    }

    // ---------- MNT (catálogos) ----------

    [Fact]
    public Task Medicos() => ProbarAsync(async c =>
    {
        await c.Db.ExecuteAsync("INSERT INTO cat.medico (nombre) SELECT '[PRUEBA] ' || @m || ' ' || g FROM generate_series(1, @n) g",
            new { m = c.Marca, n = Filas });
        return $"/api/cat/medicos?texto={Texto(c)}";
    });

    [Fact]
    public Task Servicios() => ProbarAsync(async c =>
    {
        await c.Db.ExecuteAsync(
            "INSERT INTO cat.servicio (nombre, precio, impuesto_id) SELECT '[PRUEBA] ' || @m || ' ' || g, 10, (SELECT min(impuesto_id) FROM cat.impuesto) FROM generate_series(1, @n) g",
            new { m = c.Marca, n = Filas });
        return $"/api/cat/servicios?texto={Texto(c)}";
    });

    [Fact]
    public Task Articulos() => ProbarAsync(async c =>
    {
        await ArticulosAsync(c);
        return $"/api/cat/articulos?texto={Texto(c)}";
    });

    [Fact]
    public Task Categorias_de_articulo() => ProbarAsync(async c =>
    {
        await c.Db.ExecuteAsync(
            "INSERT INTO cat.categoria_articulo (nombre) SELECT '[PRUEBA] ' || @m || ' ' || g FROM generate_series(1, @n) g",
            new { m = c.Marca, n = Filas });
        return $"/api/cat/categorias-articulo?texto={Texto(c)}";
    });

    [Fact]
    public Task Formas_de_pago() => ProbarAsync(async c =>
    {
        await c.Db.ExecuteAsync("INSERT INTO cat.forma_pago (nombre) SELECT '[PRUEBA] ' || @m || ' ' || g FROM generate_series(1, @n) g",
            new { m = c.Marca, n = Filas });
        return $"/api/cat/formas-pago?texto={Texto(c)}";
    });

    [Fact]
    public Task Categorias_de_gasto() => ProbarAsync(async c =>
    {
        await c.Db.ExecuteAsync(
            "INSERT INTO cat.categoria_gasto (nombre) SELECT '[PRUEBA] ' || @m || ' ' || g FROM generate_series(1, @n) g",
            new { m = c.Marca, n = Filas });
        return $"/api/cat/categorias-gasto?texto={Texto(c)}";
    });

    // ---------- CFG ----------

    [Fact]
    public Task Sucursales() => ProbarAsync(async c =>
    {
        await c.Db.ExecuteAsync(
            """
            INSERT INTO cfg.sucursal (codigo, nombre, establecimiento)
            SELECT 'T' || upper(substr(md5(@m || e), 1, 8)), '[PRUEBA] ' || @m || ' ' || e, e
            FROM (SELECT lpad(n::text, 3, '0') AS e FROM generate_series(1, 999) n) x
            WHERE NOT EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.establecimiento = x.e)
            ORDER BY e LIMIT @n
            """, new { m = c.Marca, n = Filas });
        return $"/api/cfg/sucursales?texto={Texto(c)}";
    });

    [Fact]
    public Task Cai() => ProbarAsync(async c =>
    {
        await c.Db.ExecuteAsync(
            """
            INSERT INTO cfg.cai (sucursal_id, tipo_documento_id, cai, establecimiento, punto_emision, tipo, rango_inicial,
                                 rango_final, numero_siguiente, fecha_limite, activo, usuario_creacion_id)
            SELECT @suc, t.tipo_documento_id,
                   substr(h, 1, 6) || '-' || substr(h, 7, 6) || '-' || substr(h, 13, 6) || '-' || substr(h, 19, 6) || '-'
                       || substr(h, 25, 6) || '-' || substr(h, 31, 2),
                   s.establecimiento, '001', '01', g * 100, g * 100 + 99, g * 100, cfg.fn_ahora()::date + 30, false, @admin
            FROM generate_series(1, @n) g
            CROSS JOIN LATERAL (SELECT upper(md5(@m || g)) AS h) x
            CROSS JOIN cfg.tipo_documento t CROSS JOIN cfg.sucursal s
            WHERE t.codigo = 'FACTURA' AND s.sucursal_id = @suc
            """, new { suc = c.Sucursal, m = c.Marca, admin = c.Admin, n = Filas });
        return "/api/cfg/cai";
    });

    // ---------- PAC ----------

    [Fact]
    public Task Pacientes_de_la_agenda() => ProbarAsync(async c =>
    {
        await PacientesAsync(c);
        return $"/api/pac/citas/pacientes?texto={Texto(c)}";
    });

    [Fact]
    public Task Citas() => ProbarAsync(async c =>
    {
        var paciente = await c.Db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES ('[PRUEBA] ' || @m, 'Tope', DATE '2000-01-01', 'F') RETURNING paciente_id",
            new { m = c.Marca });
        var medico = await c.Db.ScalarAsync<int>("INSERT INTO cat.medico (nombre) VALUES ('[PRUEBA] ' || @m) RETURNING medico_id",
            new { m = c.Marca });
        // Citas atendidas de 5 minutos, seguidas, el día siguiente
        await c.Db.ExecuteAsync(
            """
            INSERT INTO pac.cita (sucursal_id, paciente_id, medico_id, inicio, fin, estado, motivo)
            SELECT @suc, @paciente, @medico, cfg.fn_ahora()::date + 1 + g * interval '5 minutes',
                   cfg.fn_ahora()::date + 1 + (g + 1) * interval '5 minutes', 'ATENDIDA', 'Tope'
            FROM generate_series(1, @n) g
            """, new { suc = c.Sucursal, paciente, medico, n = Filas });
        var manana = DateOnly.Parse(await HoyAsync(c.Db)).AddDays(1).ToString("yyyy-MM-dd");
        return $"/api/pac/citas?desde={manana}&hasta={manana}";
    });

    // ---------- CLI ----------

    [Fact]
    public Task Pacientes_de_la_clinica() => ProbarAsync(async c =>
    {
        await PacientesAsync(c);
        return $"/api/cli/pacientes?texto={Texto(c)}";
    });

    [Fact]
    public Task Atenciones() => ProbarAsync(async c => $"/api/cli/atenciones?pacienteId={await PacienteConAtencionesAsync(c)}");

    [Fact]
    public Task Recetas() => ProbarAsync(async c =>
    {
        var paciente = await PacienteConAtencionesAsync(c);
        await c.Db.ExecuteAsync(
            """SELECT cli.fn_receta_crear(a.atencion_id, '[{"medicamento":"Suero oral","indicaciones":"Libre demanda"}]', NULL, NULL) FROM cli.atencion a WHERE a.paciente_id = @paciente""",
            new { paciente });
        return $"/api/cli/recetas?pacienteId={paciente}";
    });

    [Fact]
    public Task Articulos_para_la_receta() => ProbarAsync(async c =>
    {
        await ArticulosAsync(c);
        return $"/api/cli/recetas/articulos?texto={Texto(c)}";
    });

    [Fact]
    public Task Adjuntos() => ProbarAsync(async c =>
    {
        var paciente = await c.Db.ScalarAsync<int>(
            "INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo) VALUES ('[PRUEBA] ' || @m, 'Tope', DATE '2000-01-01', 'F') RETURNING paciente_id",
            new { m = c.Marca });
        await c.Db.ExecuteAsync(
            """
            SELECT cli.fn_adjunto_crear(@suc, @paciente, NULL, 'examen.pdf', 'application/pdf', 10,
                                        'adjuntos/2026/12/' || md5(@m || g) || '.pdf', NULL, NULL, NULL)
            FROM generate_series(1, @n) g
            """, new { suc = c.Sucursal, paciente, m = c.Marca, n = Filas });
        return $"/api/cli/adjuntos?pacienteId={paciente}";
    });

    [Fact]
    public Task Historial() => ProbarAsync(async c => $"/api/cli/historial?pacienteId={await PacienteConAtencionesAsync(c)}", "eventos");

    // ---------- INV ----------

    [Fact]
    public Task Existencias() => ProbarAsync(async c =>
    {
        await ArticulosAsync(c);
        return $"/api/inv/existencias?texto={Texto(c)}";
    });

    [Fact]
    public Task Alertas() => ProbarAsync(async c =>
    {
        // Bajo mínimo (existencia 1 de 5): sale en las alertas aunque no tenga movimientos (V042)
        await ArticulosAsync(c, minima: 5);
        await c.Db.ExecuteAsync(
            $"INSERT INTO inv.existencia (articulo_id, sucursal_id, cantidad) SELECT a.articulo_id, @s, 1 FROM ({ArticulosDeLaMarca}) a",
            new { m = c.Marca, s = c.Sucursal });
        return $"/api/inv/alertas?texto={Texto(c)}";
    });

    [Fact]
    public Task Articulos_de_inventario() => ProbarAsync(async c =>
    {
        await ArticulosAsync(c);
        return $"/api/inv/articulos?texto={Texto(c)}";
    });

    [Fact]
    public Task Ajustes() => ProbarAsync(async c =>
    {
        await ArticuloConAjustesAsync(c);
        return "/api/inv/ajustes";
    });

    [Fact]
    public Task Kardex() => ProbarAsync(async c => $"/api/inv/kardex?articuloId={await ArticuloConAjustesAsync(c)}", "movimientos");

    [Fact]
    public Task Compras() => ProbarAsync(async c =>
    {
        var prov = await ComprasBaseTests.ProveedorAsync(c.Db);
        var a = await InventarioBaseTests.ArticuloAsync(c.Db);
        await c.Db.ExecuteAsync(
            "SELECT inv.fn_compra_registrar(@suc, @prov, 'T-' || g, cfg.fn_ahora()::date, @lineas::jsonb, @admin, NULL) FROM generate_series(1, @n) g",
            new { suc = c.Sucursal, prov, lineas = ComprasBaseTests.Lineas((a, 1, 1m)), admin = c.Admin, n = Filas });
        return "/api/inv/compras";
    });

    [Fact]
    public Task Proveedores_de_la_compra() => ProbarAsync(async c =>
    {
        await c.Db.ExecuteAsync("INSERT INTO cat.proveedor (nombre) SELECT '[PRUEBA] ' || @m || ' ' || g FROM generate_series(1, @n) g",
            new { m = c.Marca, n = Filas });
        return $"/api/inv/compras/proveedores?texto={Texto(c)}";
    });

    // ---------- FAC ----------

    [Fact]
    public Task Items_facturables() => ProbarAsync(async c =>
    {
        await ArticulosAsync(c);
        return $"/api/fac/items?texto={Texto(c)}";
    });

    [Fact]
    public Task Pacientes_de_facturacion() => ProbarAsync(async c =>
    {
        await PacientesAsync(c);
        return $"/api/fac/pacientes?texto={Texto(c)}";
    });

    [Fact]
    public Task Documentos() => ProbarAsync(async c =>
    {
        var servicio = await Fac.ServicioAsync(c.Db, 10m);
        await c.Db.ExecuteAsync(
            """
            SELECT fac.fn_documento_emitir(@suc, 'RECIBO', NULL, 'Consumidor final', NULL, NULL, NULL, @lineas::jsonb,
                                           @pagos::jsonb, false, @admin, NULL)
            FROM generate_series(1, @n) g
            """, new
            {
                suc = c.Sucursal, lineas = Fac.Json(Fac.S(servicio)), pagos = Fac.Pagos((await Fac.EfectivoAsync(c.Db), 10m)),
                admin = c.Admin, n = Filas
            });
        return "/api/fac/documentos";
    });

    // ---------- EGR ----------

    [Fact]
    public Task Gastos() => ProbarAsync(async c =>
    {
        var cat = await EgresosBaseTests.CategoriaAsync(c.Db);
        await c.Db.ExecuteAsync(
            """
            INSERT INTO egr.egreso (sucursal_id, origen, categoria_gasto_id, fecha, descripcion, monto, usuario_creacion_id)
            SELECT @suc, 'MANUAL', @cat, cfg.fn_ahora()::date, 'Tope ' || g, 1, @admin FROM generate_series(1, @n) g
            """, new { suc = c.Sucursal, cat, admin = c.Admin, n = Filas });
        return "/api/egr/gastos";
    });

    [Fact]
    public Task Consumos() => ProbarAsync(async c =>
    {
        await c.Db.ExecuteAsync(
            "INSERT INTO egr.consumo (sucursal_id, fecha, total, usuario_creacion_id) SELECT @suc, cfg.fn_ahora()::date, 0, @admin FROM generate_series(1, @n) g",
            new { suc = c.Sucursal, admin = c.Admin, n = Filas });
        return "/api/egr/consumos";
    });

    [Fact]
    public Task Articulos_para_el_consumo() => ProbarAsync(async c =>
    {
        await ArticulosAsync(c);
        return $"/api/egr/consumos/articulos?texto={Texto(c)}";
    });

    [Fact]
    public Task Pacientes_para_el_consumo() => ProbarAsync(async c =>
    {
        await PacientesAsync(c);
        return $"/api/egr/consumos/pacientes?texto={Texto(c)}";
    });

    // ---------- REP (Fase 8B) ----------

    private const string ArticulosDeLaMarca = "SELECT articulo_id FROM cat.articulo WHERE nombre LIKE '[PRUEBA] ' || @m || ' %'";

    [Fact]
    public Task Rep07_existencias_valorizadas() => ProbarAsync(async c =>
    {
        await ArticulosAsync(c);
        await c.Db.ExecuteAsync(
            $"INSERT INTO inv.existencia (articulo_id, sucursal_id, cantidad) SELECT a.articulo_id, @s, 1 FROM ({ArticulosDeLaMarca}) a",
            new { m = c.Marca, s = c.Sucursal });
        return $"/api/rep/existencias?texto={Texto(c)}";
    }, "existencias");

    [Fact]
    public Task Rep08_articulos_del_filtro() => ProbarAsync(async c =>
    {
        await ArticulosAsync(c);
        return $"/api/rep/articulos?texto={Texto(c)}";
    });

    [Fact]
    public Task Rep08_movimientos() => ProbarAsync(async c =>
    {
        await ArticulosAsync(c);
        await c.Db.ExecuteAsync(
            $"""
            INSERT INTO inv.movimiento (sucursal_id, articulo_id, tipo, origen_tabla, origen_id, fecha, cantidad, costo_unitario,
                                        existencia_resultante, usuario_id)
            SELECT @s, a.articulo_id, 'AJUSTE', 'inv.ajuste', 0, cfg.fn_ahora(), 1, 1, 1, @u FROM ({ArticulosDeLaMarca}) a
            """, new { m = c.Marca, s = c.Sucursal, u = c.Admin });
        var hoy = await HoyAsync(c.Db);
        return $"/api/rep/movimientos?desde={hoy}&hasta={hoy}";
    }, "detalle");

    [Fact]
    public Task Rep09_consumo_interno() => ProbarAsync(async c =>
    {
        await ArticulosAsync(c);
        await c.Db.ExecuteAsync(
            $"""
            WITH con AS (INSERT INTO egr.consumo (sucursal_id, fecha, total, usuario_creacion_id)
                         VALUES (@s, cfg.fn_ahora()::date, 201, @u) RETURNING consumo_id)
            INSERT INTO egr.consumo_linea (consumo_id, orden, articulo_id, cantidad, costo_unitario, importe)
            SELECT con.consumo_id, row_number() OVER (), a.articulo_id, 1, 1, 1 FROM con, ({ArticulosDeLaMarca}) a
            """, new { m = c.Marca, s = c.Sucursal, u = c.Admin });
        var hoy = await HoyAsync(c.Db);
        return $"/api/rep/consumo?desde={hoy}&hasta={hoy}&agrupar=ARTICULO";
    }, "detalle");
}
