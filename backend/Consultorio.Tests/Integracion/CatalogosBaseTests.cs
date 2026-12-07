using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>Reglas de MNT-01 a MNT-08 y del vínculo usuario–médico que hace cumplir la base (todo se revierte).</summary>
public sealed class CatalogosBaseTests
{
    private static async Task<string> CodigoErrorAsync(DbPrueba db, string sql, object? p = null) =>
        (await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(sql, p))).SqlState;

    private static string Nombre(string prefijo) => "[PRUEBA] " + DbPrueba.NombreUnico(prefijo);

    private static Task<int> ImpuestoAsync(DbPrueba db, string codigo = "ISV15") =>
        db.ScalarAsync<int>("SELECT impuesto_id FROM cat.impuesto WHERE codigo = @codigo", new { codigo });

    private static Task<int> CategoriaAsync(DbPrueba db, string? nombre = null) =>
        db.ScalarAsync<int>("SELECT cat.fn_categoria_articulo_crear(@nombre, NULL, NULL)", new { nombre = nombre ?? Nombre("cat") });

    private static async Task<int> ArticuloAsync(DbPrueba db, int categoriaId, string? nombre = null, string? codigo = null,
        decimal costo = 10m, bool controla = true, int minima = 0) =>
        await db.ScalarAsync<int>(
            "SELECT cat.fn_articulo_crear(@codigo, @nombre, 'Tableta', @categoriaId, @impuesto, 25.50, @costo, @controla, @minima, NULL, NULL)",
            new { codigo, nombre = nombre ?? Nombre("art"), categoriaId, impuesto = await ImpuestoAsync(db), costo, controla, minima });

    private const string EditarArticulo =
        """
        SELECT cat.fn_articulo_editar(@id, NULL, @nombre, NULL, @categoriaId, @impuesto, @precio, @costo, @controla, 0, NULL, NULL)
        """;

    private static Task<int> MedicoAsync(DbPrueba db, string? colegiacion = null) =>
        db.ScalarAsync<int>("SELECT cat.fn_medico_crear('Dra.', @nombre, 'Pediatría', @colegiacion, NULL, NULL, NULL)",
            new { nombre = Nombre("med"), colegiacion });

    // ---------- Texto ----------

    [Fact]
    public async Task La_clave_de_texto_ignora_mayusculas_tildes_y_espacios_de_mas()
    {
        await using var db = await DbPrueba.AbrirAsync();
        Assert.Equal("acetaminofen 500 mg", await db.ScalarAsync<string>("SELECT cfg.fn_texto_clave('  ACETAMINOFÉN   500 mg ')"));
        Assert.True(await db.ScalarAsync<bool>("SELECT cfg.fn_texto_contiene('Consulta pediátrica', 'PEDIATRICA')"));
        Assert.True(await db.ScalarAsync<bool>("SELECT cfg.fn_texto_contiene('Consulta', '  ')"));
        Assert.False(await db.ScalarAsync<bool>("SELECT cfg.fn_texto_contiene('Consulta', 'receta')"));
    }

    [Fact]
    public async Task Los_nombres_no_se_repiten_sin_importar_mayusculas_ni_tildes_tampoco_contra_inactivos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var sufijo = DbPrueba.NombreUnico("x");
        var id = await db.ScalarAsync<int>("SELECT cat.fn_proveedor_crear(@n, NULL, NULL, NULL, NULL, NULL)",
            new { n = "Droguería Ñandú " + sufijo });
        await db.ExecuteAsync("SELECT cat.fn_proveedor_cambiar_estado(@id, false, NULL, NULL)", new { id });

        Assert.Equal("51203", await CodigoErrorAsync(db, "SELECT cat.fn_proveedor_crear(@n, NULL, NULL, NULL, NULL, NULL)",
            new { n = "  DROGUERIA  ñandu " + sufijo.ToUpperInvariant() }));
        Assert.Equal("51203", await CodigoErrorAsync(db, "SELECT cat.fn_forma_pago_crear('EFECTIVO', NULL, NULL)"));
        Assert.Equal("51203", await CodigoErrorAsync(db, "SELECT cat.fn_categoria_gasto_crear('compras de INSUMOS', NULL, NULL)"));
    }

    // ---------- MNT-05 Impuestos ----------

    [Fact]
    public async Task Impuestos_vienen_en_el_seed_y_no_se_crean_ni_se_desactivan()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var codigos = await db.QueryAsync<(string Codigo, decimal Porcentaje)>(
            "SELECT codigo, porcentaje FROM cat.fn_impuesto_listar() ORDER BY codigo");
        Assert.Equal(["EXENTO", "ISV15", "ISV18"], codigos.Select(c => c.Codigo));
        Assert.Equal(0m, codigos[0].Porcentaje);

        // Sin funciones para crear o desactivar, y sin columna de estado
        Assert.Equal(0, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname = 'cat' AND p.proname IN ('fn_impuesto_crear', 'fn_impuesto_cambiar_estado')
            """));
        Assert.Equal(0, await db.ScalarAsync<long>(
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'cat' AND table_name = 'impuesto' AND column_name = 'activo'"));
    }

    [Fact]
    public async Task Impuesto_nombre_y_porcentaje_se_editan_con_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var id = await ImpuestoAsync(db, "ISV18");

        await db.ExecuteAsync("SELECT cat.fn_impuesto_editar(@id, 'ISV dieciocho', 18.5, NULL, '10.0.0.1')", new { id });

        Assert.Equal(18.5m, await db.ScalarAsync<decimal>("SELECT porcentaje FROM cat.impuesto WHERE impuesto_id = @id", new { id }));
        var detalle = await db.ScalarAsync<string>(
            """
            SELECT detalle::text FROM seg.bitacora
            WHERE pantalla_codigo = 'MNT-05' AND accion = 'EDITAR' AND entidad_id = @id AND direccion_ip = '10.0.0.1'
            """, new { id });
        Assert.Contains("\"porcentaje\": 18.00", detalle);
        Assert.Contains("\"porcentaje\": 18.50", detalle);
    }

    [Fact]
    public async Task El_porcentaje_del_exento_no_se_edita_y_el_de_un_ISV_va_de_mas_de_0_a_100()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var exento = await ImpuestoAsync(db, "EXENTO");
        var isv = await ImpuestoAsync(db);
        const string editar = "SELECT cat.fn_impuesto_editar(@id, @nombre, @porcentaje, NULL, NULL)";

        Assert.Equal("51205", await CodigoErrorAsync(db, editar, new { id = exento, nombre = "Exento", porcentaje = 1m }));
        Assert.Equal("51204", await CodigoErrorAsync(db, editar, new { id = isv, nombre = "ISV", porcentaje = 0m }));
        Assert.Equal("51204", await CodigoErrorAsync(db, editar, new { id = isv, nombre = "ISV", porcentaje = 100.01m }));
        Assert.Equal("51204", await CodigoErrorAsync(db, editar, new { id = isv, nombre = "ISV", porcentaje = 15.123m }));
        Assert.Equal("51203", await CodigoErrorAsync(db, editar, new { id = isv, nombre = "exento", porcentaje = 15m }));
        // El nombre del exento sí se edita
        await db.ExecuteAsync(editar, new { id = exento, nombre = "Exento de ISV", porcentaje = 0m });
    }

    // ---------- MNT-02 Servicios ----------

    [Fact]
    public async Task Los_servicios_nunca_controlan_inventario()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var columnas = await db.QueryAsync<string>(
            "SELECT column_name FROM information_schema.columns WHERE table_schema = 'cat' AND table_name = 'servicio'");
        Assert.DoesNotContain(columnas, c => c.Contains("inventario") || c.Contains("existencia") || c.Contains("costo"));
    }

    [Fact]
    public async Task Servicio_precio_mayor_que_0_con_bitacora_y_estado()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var impuesto = await ImpuestoAsync(db, "EXENTO");
        const string crear = "SELECT cat.fn_servicio_crear(@nombre, @precio, @impuesto, NULL, NULL)";

        Assert.Equal("51209", await CodigoErrorAsync(db, crear, new { nombre = Nombre("srv"), precio = 0m, impuesto }));
        Assert.Equal("51209", await CodigoErrorAsync(db, crear, new { nombre = Nombre("srv"), precio = 1.005m, impuesto }));
        Assert.Equal("51201", await CodigoErrorAsync(db, crear, new { nombre = Nombre("srv"), precio = 10m, impuesto = -1 }));

        var id = await db.ScalarAsync<int>(crear, new { nombre = Nombre("srv"), precio = 500m, impuesto });
        await db.ExecuteAsync("SELECT cat.fn_servicio_cambiar_estado(@id, false, NULL, NULL)", new { id });

        var acciones = await db.QueryAsync<string>(
            "SELECT accion FROM seg.bitacora WHERE pantalla_codigo = 'MNT-02' AND entidad_id = @id ORDER BY bitacora_id", new { id });
        Assert.Equal(["CREAR", "DESACTIVAR"], acciones);
    }

    // ---------- MNT-04 / MNT-03 Categorías y artículos ----------

    [Fact]
    public async Task Una_categoria_con_articulos_activos_no_se_desactiva()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var categoria = await CategoriaAsync(db);
        var articulo = await ArticuloAsync(db, categoria);
        const string desactivar = "SELECT cat.fn_categoria_articulo_cambiar_estado(@categoria, false, NULL, NULL)";

        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync(desactivar, new { categoria }));
        Assert.Equal("51207", ex.SqlState);
        Assert.Contains("1 artículo(s) activo(s)", ex.MessageText);

        await db.ExecuteAsync("SELECT cat.fn_articulo_cambiar_estado(@articulo, false, NULL, NULL)", new { articulo });
        await db.ExecuteAsync(desactivar, new { categoria });
        Assert.False(await db.ScalarAsync<bool>(
            "SELECT activo FROM cat.categoria_articulo WHERE categoria_articulo_id = @categoria", new { categoria }));
    }

    [Fact]
    public async Task Un_articulo_no_se_activa_ni_se_crea_ni_se_mueve_a_una_categoria_inactiva()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var categoria = await CategoriaAsync(db);
        var otra = await CategoriaAsync(db);
        var articulo = await ArticuloAsync(db, categoria);
        await db.ExecuteAsync("SELECT cat.fn_articulo_cambiar_estado(@articulo, false, NULL, NULL)", new { articulo });
        await db.ExecuteAsync("SELECT cat.fn_categoria_articulo_cambiar_estado(@categoria, false, NULL, NULL)", new { categoria });

        Assert.Equal("51210", await CodigoErrorAsync(db, "SELECT cat.fn_articulo_cambiar_estado(@articulo, true, NULL, NULL)",
            new { articulo }));
        Assert.Equal("51210", (await Assert.ThrowsAsync<PostgresException>(() => ArticuloAsync(db, categoria))).SqlState);

        // Un artículo activo no pasa a una categoría inactiva
        var activo = await ArticuloAsync(db, otra);
        Assert.Equal("51210", await CodigoErrorAsync(db, EditarArticulo, new
        {
            id = activo, nombre = Nombre("art"), categoriaId = categoria, impuesto = await ImpuestoAsync(db), precio = 20m,
            costo = 10m, controla = true
        }));

        // Al reactivar la categoría, el artículo se activa
        await db.ExecuteAsync("SELECT cat.fn_categoria_articulo_cambiar_estado(@categoria, true, NULL, NULL)", new { categoria });
        await db.ExecuteAsync("SELECT cat.fn_articulo_cambiar_estado(@articulo, true, NULL, NULL)", new { articulo });
    }

    [Fact]
    public async Task Costo_y_control_de_inventario_se_editan_solo_sin_movimientos()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var categoria = await CategoriaAsync(db);
        var nombre = Nombre("art");
        var id = await ArticuloAsync(db, categoria, nombre, costo: 10m);
        var impuesto = await ImpuestoAsync(db);

        // Sin movimientos: se editan
        await db.ExecuteAsync(EditarArticulo,
            new { id, nombre, categoriaId = categoria, impuesto, precio = 30m, costo = 12.345678m, controla = false });
        Assert.Equal(12.345678m, await db.ScalarAsync<decimal>("SELECT costo_promedio FROM cat.articulo WHERE articulo_id = @id", new { id }));

        // Movimientos simulados (la Fase 5 reemplaza esta función por la real; aquí, dentro de la transacción)
        await db.ExecuteAsync(
            "CREATE OR REPLACE FUNCTION cat.fn_articulo_tiene_movimientos(p_articulo_id integer) RETURNS boolean LANGUAGE sql STABLE AS $$ SELECT true $$");

        Assert.Equal("51214", await CodigoErrorAsync(db, EditarArticulo,
            new { id, nombre, categoriaId = categoria, impuesto, precio = 30m, costo = 15m, controla = false }));
        Assert.Equal("51214", await CodigoErrorAsync(db, EditarArticulo,
            new { id, nombre, categoriaId = categoria, impuesto, precio = 30m, costo = 12.345678m, controla = true }));
        // El resto sí se edita
        await db.ExecuteAsync(EditarArticulo,
            new { id, nombre, categoriaId = categoria, impuesto, precio = 35m, costo = 12.345678m, controla = false });
        Assert.True(await db.ScalarAsync<bool>("SELECT tiene_movimientos FROM cat.fn_articulo_listar(NULL, NULL, NULL, 1, @id)", new { id }));
    }

    [Fact]
    public async Task La_existencia_del_articulo_no_esta_en_el_mantenimiento()
    {
        await using var db = await DbPrueba.AbrirAsync();
        Assert.Equal(0, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM information_schema.columns
            WHERE table_schema = 'cat' AND table_name = 'articulo' AND column_name = 'existencia'
            """));
    }

    [Fact]
    public async Task Codigo_de_articulo_opcional_unico_sin_importar_mayusculas_y_la_busqueda_lo_encuentra()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var categoria = await CategoriaAsync(db);
        var codigo = "Ab-" + Guid.NewGuid().ToString("N")[..8];
        var id = await ArticuloAsync(db, categoria, codigo: codigo);
        await ArticuloAsync(db, categoria); // sin código
        await ArticuloAsync(db, categoria); // otro sin código

        var ex = await Assert.ThrowsAsync<PostgresException>(() => ArticuloAsync(db, categoria, codigo: codigo.ToUpperInvariant()));
        Assert.Equal("51215", ex.SqlState);

        var encontrados = await db.QueryAsync<int>("SELECT articulo_id FROM cat.fn_articulo_listar(@texto, NULL, NULL, 200)",
            new { texto = codigo.ToLowerInvariant() });
        Assert.Equal([id], encontrados);
    }

    [Fact]
    public async Task La_existencia_minima_solo_aplica_si_controla_inventario_y_el_costo_no_es_negativo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var categoria = await CategoriaAsync(db);
        Assert.Equal("51213", (await Assert.ThrowsAsync<PostgresException>(() =>
            ArticuloAsync(db, categoria, controla: false, minima: 5))).SqlState);
        Assert.Equal("51213", (await Assert.ThrowsAsync<PostgresException>(() =>
            ArticuloAsync(db, categoria, minima: -1))).SqlState);
        Assert.Equal("51212", (await Assert.ThrowsAsync<PostgresException>(() =>
            ArticuloAsync(db, categoria, costo: -0.01m))).SqlState);

        await ArticuloAsync(db, categoria, minima: 5);
        await ArticuloAsync(db, categoria, costo: 0m); // muestra médica
    }

    // ---------- MNT-06 Formas de pago ----------

    [Fact]
    public async Task Efectivo_viene_en_el_seed_no_se_desactiva_y_las_nuevas_nunca_son_efectivo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var efectivo = await db.ScalarAsync<int>("SELECT forma_pago_id FROM cat.forma_pago WHERE es_efectivo");

        Assert.Equal("51220", await CodigoErrorAsync(db, "SELECT cat.fn_forma_pago_cambiar_estado(@efectivo, false, NULL, NULL)",
            new { efectivo }));

        var nueva = await db.ScalarAsync<int>("SELECT cat.fn_forma_pago_crear(@n, NULL, NULL)", new { n = Nombre("fp") });
        Assert.False(await db.ScalarAsync<bool>("SELECT es_efectivo FROM cat.forma_pago WHERE forma_pago_id = @nueva", new { nueva }));
        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM cat.forma_pago WHERE es_efectivo"));
    }

    [Fact]
    public async Task Siempre_queda_al_menos_una_forma_de_pago_activa()
    {
        await using var db = await DbPrueba.AbrirAsync();
        // Caso límite fabricado dentro de la transacción: sin forma en efectivo (hoy no se puede
        // llegar aquí por la aplicación) y una sola activa.
        await db.ExecuteAsync("UPDATE cat.forma_pago SET es_efectivo = false WHERE es_efectivo");
        var ids = await db.QueryAsync<int>("SELECT forma_pago_id FROM cat.forma_pago WHERE activo ORDER BY forma_pago_id");
        foreach (var id in ids.Skip(1))
            await db.ExecuteAsync("SELECT cat.fn_forma_pago_cambiar_estado(@id, false, NULL, NULL)", new { id });

        Assert.Equal("51221", await CodigoErrorAsync(db, "SELECT cat.fn_forma_pago_cambiar_estado(@id, false, NULL, NULL)",
            new { id = ids[0] }));
    }

    // ---------- MNT-07 Categorías de gasto ----------

    [Fact]
    public async Task Las_categorias_de_gasto_de_sistema_no_se_editan_ni_se_desactivan()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var sistema = await db.QueryAsync<(int Id, string Codigo)>(
            "SELECT categoria_gasto_id, codigo FROM cat.categoria_gasto WHERE es_sistema ORDER BY codigo");
        Assert.Equal(["COMPRAS", "CONSUMO"], sistema.Select(s => s.Codigo));

        foreach (var (id, _) in sistema)
        {
            Assert.Equal("51223", await CodigoErrorAsync(db, "SELECT cat.fn_categoria_gasto_editar(@id, 'Otro nombre', NULL, NULL)", new { id }));
            Assert.Equal("51223", await CodigoErrorAsync(db, "SELECT cat.fn_categoria_gasto_cambiar_estado(@id, false, NULL, NULL)", new { id }));
        }

        // Las del usuario sí, y nunca son de sistema
        var propia = await db.ScalarAsync<int>("SELECT cat.fn_categoria_gasto_crear(@n, NULL, NULL)", new { n = Nombre("gasto") });
        await db.ExecuteAsync("SELECT cat.fn_categoria_gasto_cambiar_estado(@propia, false, NULL, NULL)", new { propia });
        Assert.False(await db.ScalarAsync<bool>("SELECT es_sistema FROM cat.categoria_gasto WHERE categoria_gasto_id = @propia", new { propia }));
    }

    // ---------- MNT-08 Proveedores ----------

    [Fact]
    public async Task Proveedor_RTN_opcional_de_14_digitos_y_unico_si_se_llena_con_bitacora()
    {
        await using var db = await DbPrueba.AbrirAsync();
        const string crear = "SELECT cat.fn_proveedor_crear(@nombre, @rtn, '9999-9999', 'Ana', NULL, NULL)";
        var rtn = "0801" + Random.Shared.NextInt64(1_000_000_000, 9_999_999_999);

        Assert.Equal("51225", await CodigoErrorAsync(db, crear, new { nombre = Nombre("prov"), rtn = "0801-1990-123456" }));
        var id = await db.ScalarAsync<int>(crear, new { nombre = Nombre("prov"), rtn });
        Assert.Equal("51226", await CodigoErrorAsync(db, crear, new { nombre = Nombre("prov"), rtn }));
        await db.ScalarAsync<int>(crear, new { nombre = Nombre("prov"), rtn = (string?)null });
        await db.ScalarAsync<int>(crear, new { nombre = Nombre("prov"), rtn = "  " });

        await db.ExecuteAsync("SELECT cat.fn_proveedor_editar(@id, 'Nuevo nombre ' || @id, NULL, NULL, NULL, NULL, NULL)", new { id });
        var detalle = await db.ScalarAsync<string>(
            "SELECT detalle::text FROM seg.bitacora WHERE pantalla_codigo = 'MNT-08' AND accion = 'EDITAR' AND entidad_id = @id",
            new { id });
        Assert.Contains(rtn, detalle);          // antes
        Assert.Contains("\"rtn\": null", detalle); // después
    }

    // ---------- MNT-01 Médicos y SEG-02 ----------

    [Fact]
    public async Task La_colegiacion_es_opcional_y_unica_si_se_llena()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var colegiacion = "CMH-" + Guid.NewGuid().ToString("N")[..6];
        await MedicoAsync(db, colegiacion);
        await MedicoAsync(db);
        await MedicoAsync(db);
        Assert.Equal("51217", (await Assert.ThrowsAsync<PostgresException>(() => MedicoAsync(db, colegiacion.ToLowerInvariant()))).SqlState);
    }

    [Fact]
    public async Task Medico_con_titulo_se_muestra_como_se_imprime()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var id = await MedicoAsync(db);
        var nombre = await db.ScalarAsync<string>("SELECT nombre FROM cat.medico WHERE medico_id = @id", new { id });
        Assert.Equal("Dra. " + nombre, await db.ScalarAsync<string>(
            "SELECT nombre_mostrar FROM cat.fn_medico_listar(NULL, NULL, 1, @id)", new { id }));
        Assert.Equal("Sin título", await db.ScalarAsync<string>("SELECT cat.fn_medico_nombre_mostrar(NULL, 'Sin título')"));
    }

    [Fact]
    public async Task Un_medico_se_liga_a_un_solo_usuario_y_no_se_liga_si_esta_inactivo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var medico = await MedicoAsync(db);
        var u1 = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123");
        var u2 = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123");
        const string ligar = "SELECT seg.fn_usuario_medico_ligar(@usuario, @medico, NULL, NULL)";

        await db.ExecuteAsync(ligar, new { usuario = u1, medico });
        Assert.Equal("51012", await CodigoErrorAsync(db, ligar, new { usuario = u2, medico }));

        // Desactivar el médico no quita el vínculo, pero no se liga uno inactivo
        await db.ExecuteAsync("SELECT cat.fn_medico_cambiar_estado(@medico, false, NULL, NULL)", new { medico });
        Assert.Equal(medico, await db.ScalarAsync<int>("SELECT medico_id FROM seg.usuario WHERE usuario_id = @u1", new { u1 }));
        await db.ExecuteAsync(ligar, new { usuario = u1, medico = (int?)null });
        Assert.Equal("51011", await CodigoErrorAsync(db, ligar, new { usuario = u2, medico }));

        // El vínculo y el desvínculo quedan en la bitácora con el médico antes y después
        Assert.Equal(2, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM seg.bitacora
            WHERE pantalla_codigo = 'SEG-02' AND entidad_id = @u1 AND detalle->>'cambio' = 'MEDICO'
            """, new { u1 }));
    }

    [Fact]
    public async Task Firma_y_sello_solo_PNG_o_JPEG_de_hasta_512_KB()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var id = await MedicoAsync(db);
        const string guardar = "SELECT cat.fn_medico_imagen_guardar(@id, @tipo, @img, @mime, NULL, NULL)";

        Assert.Equal("51218", await CodigoErrorAsync(db, guardar, new { id, tipo = "FIRMA", img = new byte[] { 1 }, mime = "image/gif" }));
        Assert.Equal("51218", await CodigoErrorAsync(db, guardar, new { id, tipo = "SELLO", img = new byte[524289], mime = "image/png" }));
        Assert.Equal("51218", await CodigoErrorAsync(db, guardar, new { id, tipo = "FOTO", img = new byte[] { 1 }, mime = "image/png" }));

        await db.ExecuteAsync(guardar, new { id, tipo = "SELLO", img = new byte[] { 1, 2, 3 }, mime = "image/png" });
        Assert.True(await db.ScalarAsync<bool>("SELECT tiene_sello FROM cat.fn_medico_listar(NULL, NULL, 1, @id)", new { id }));
        // La bitácora no guarda la imagen, solo su tipo y tamaño
        Assert.Contains("\"bytes\": 3", await db.ScalarAsync<string>(
            "SELECT detalle::text FROM seg.bitacora WHERE pantalla_codigo = 'MNT-01' AND entidad_id = @id AND detalle->>'cambio' = 'SELLO'",
            new { id }));
    }
}
