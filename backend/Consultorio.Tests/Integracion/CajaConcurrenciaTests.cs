using Consultorio.Tests.Infraestructura;
using Npgsql;
using static Consultorio.Tests.Infraestructura.Concurrencia;

namespace Consultorio.Tests.Integracion;

/// <summary>
/// Fase 9B: caja con dos conexiones reales; patrón de <see cref="Concurrencia"/> (CLAUDE.md).
///
/// Lo confirmado va con SQL directo y la marca, sin bitácora: una sucursal "[CONCURRENCIA] …", dos usuarios, un
/// servicio y, cuando la prueba lo necesita, cajas y salidas (el lado que confirma toma los mismos bloqueos que las
/// funciones reales). Las funciones reales corren en transacciones que se revierten. Los documentos nunca se
/// confirman: se emiten dentro de la transacción que se revierte.
///
/// Las cajas no se borran (fac.fn_caja_proteger, 51660). La limpieza usa la excepción de V047, autorizada por el
/// usuario: fac.limpiando_pruebas_concurrencia = 'si' solo en su transacción, y solo borra cajas de sucursales
/// marcadas [CONCURRENCIA]. La Fase 10 revisa ese mecanismo antes de producción.
///
/// Comparte la colección sin paralelismo de <see cref="InventarioConcurrenciaTests"/>.
/// </summary>
[Collection(ColeccionInventarioConcurrencia.Nombre)]
public sealed class CajaConcurrenciaTests
{
    private const string Abrir = "SELECT fac.fn_caja_abrir(@s, 50, @u, NULL)";

    private const string Salida = "SELECT fac.fn_caja_salida_registrar(@s, @monto, 'Pago de agua', NULL, NULL, NULL, @u, NULL)";

    /// <summary>Recibo de @n lempiras en efectivo (servicio de precio 1, cantidad @n).</summary>
    private const string Emitir =
        "SELECT fac.fn_documento_emitir(@s, 'RECIBO', NULL, 'Consumidor final', NULL, NULL, NULL, "
        + "jsonb_build_array(jsonb_build_object('servicio_id', @x, 'cantidad', @n)), "
        + "jsonb_build_array(jsonb_build_object('forma_pago_id', (SELECT forma_pago_id FROM cat.forma_pago WHERE es_efectivo), 'monto', @n)), "
        + "false, @u, NULL)";

    private const string Anular = "SELECT fac.fn_documento_anular(@s, @doc, 'Cobro duplicado', @u, NULL)::text";

    /// <summary>Salida con SQL directo: el mismo bloqueo de la caja que fac.fn_caja_salida_registrar.</summary>
    private const string SalidaDirecta =
        """
        SELECT 1 FROM fac.caja_sesion WHERE caja_sesion_id = @c FOR UPDATE;
        INSERT INTO fac.caja_salida (caja_sesion_id, tipo, monto, concepto, usuario_creacion_id)
        VALUES (@c, 'SALIDA', @monto, 'Salida de la prueba', @u);
        """;

    /// <summary>Cierre con SQL directo: el mismo bloqueo de la caja que fac.fn_caja_cerrar.</summary>
    private const string CierreDirecto =
        """
        SELECT 1 FROM fac.caja_sesion WHERE caja_sesion_id = @c FOR UPDATE;
        UPDATE fac.caja_sesion SET estado = 'CERRADA', fecha_cierre = cfg.fn_ahora(), usuario_cierre_id = @u
        WHERE caja_sesion_id = @c;
        """;

    private sealed record Datos(int Sucursal, int Usuario, int Otro, int Servicio);

    private static async Task ConDatosAsync(Func<Datos, Task> prueba)
    {
        Requerir();
        var marca = Marca();
        try
        {
            Datos datos;
            await using (var cn = await AbrirAsync())
            {
                var s = await EscalarAsync<int>(cn, null,
                    """
                    INSERT INTO cfg.sucursal (codigo, nombre, establecimiento)
                    SELECT @c, @m, (SELECT e FROM (SELECT '7' || lpad(n::text, 2, '0') AS e FROM generate_series(0, 99) n) x
                                    WHERE NOT EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.establecimiento = x.e) LIMIT 1)
                    RETURNING sucursal_id
                    """, ("c", "K" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()), ("m", marca));
                // Administradores (emiten recibos sin CAI), con su sucursal en la misma sentencia: ninguna otra prueba
                // ve un usuario sin sucursal (SucursalesBaseTests lo comprueba)
                const string Usuario =
                    """
                    WITH u AS (
                        INSERT INTO seg.usuario (nombre_usuario, nombre_completo, contrasena_hash, rol_id, debe_cambiar_contrasena)
                        VALUES (@n, @m, 'x', (SELECT rol_id FROM seg.rol WHERE nombre = 'Administrador'), false)
                        RETURNING usuario_id),
                    us AS (INSERT INTO seg.usuario_sucursal (usuario_id, sucursal_id) SELECT usuario_id, @s FROM u)
                    SELECT usuario_id FROM u
                    """;
                var u = await EscalarAsync<int>(cn, null, Usuario, ("n", DbPrueba.NombreUnico("caj")), ("m", marca), ("s", s));
                var otro = await EscalarAsync<int>(cn, null, Usuario, ("n", DbPrueba.NombreUnico("caj")), ("m", marca), ("s", s));
                var servicio = await EscalarAsync<int>(cn, null,
                    "INSERT INTO cat.servicio (nombre, precio, impuesto_id) VALUES (@m, 1, (SELECT impuesto_id FROM cat.impuesto WHERE codigo = 'EXENTO')) RETURNING servicio_id",
                    ("m", marca));
                datos = new Datos(s, u, otro, servicio);
            }

            await prueba(datos);
        }
        finally
        {
            await using var cn = await AbrirAsync();
            // Excepción de V047: solo en esta transacción y solo cajas de la sucursal marcada
            await using (var tx = await cn.BeginTransactionAsync())
            {
                await EjecutarAsync(cn, tx,
                    """
                    SELECT set_config('fac.limpiando_pruebas_concurrencia', 'si', true);
                    DELETE FROM fac.caja_cierre_detalle WHERE caja_sesion_id IN
                        (SELECT c.caja_sesion_id FROM fac.caja_sesion c JOIN cfg.sucursal s USING (sucursal_id) WHERE s.nombre = @m);
                    DELETE FROM fac.caja_salida WHERE caja_sesion_id IN
                        (SELECT c.caja_sesion_id FROM fac.caja_sesion c JOIN cfg.sucursal s USING (sucursal_id) WHERE s.nombre = @m);
                    DELETE FROM fac.caja_sesion WHERE sucursal_id IN (SELECT sucursal_id FROM cfg.sucursal WHERE nombre = @m);
                    """, ("m", marca));
                await tx.CommitAsync();
            }

            await EjecutarAsync(cn, null,
                "DELETE FROM seg.usuario_sucursal WHERE usuario_id IN (SELECT usuario_id FROM seg.usuario WHERE nombre_completo = @m)",
                ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM seg.usuario WHERE nombre_completo = @m", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cat.servicio WHERE nombre = @m", ("m", marca));
            await EjecutarAsync(cn, null, "DELETE FROM cfg.sucursal WHERE nombre = @m", ("m", marca));
        }
    }

    /// <summary>Caja abierta confirmada con SQL directo (sin bitácora).</summary>
    private static async Task<int> CajaAsync(int sucursal, int usuario, decimal fondo)
    {
        await using var cn = await AbrirAsync();
        return await EscalarAsync<int>(cn, null,
            "INSERT INTO fac.caja_sesion (sucursal_id, usuario_id, monto_apertura) VALUES (@s, @u, @f) RETURNING caja_sesion_id",
            ("s", sucursal), ("u", usuario), ("f", fondo));
    }

    /// <summary>
    /// Dentro de la transacción (que se revierte): el otro usuario abre una caja, emite un recibo de 80 en efectivo y la
    /// cierra. El documento queda de una caja cerrada: al anularlo, el efectivo sale de la caja de quien anula.
    /// </summary>
    private static async Task<int> DocumentoDeCajaCerradaAsync(NpgsqlConnection cn, NpgsqlTransaction tx, Datos d)
    {
        var otra = await EscalarAsync<int>(cn, tx,
            "INSERT INTO fac.caja_sesion (sucursal_id, usuario_id, monto_apertura) VALUES (@s, @u, 0) RETURNING caja_sesion_id",
            ("s", d.Sucursal), ("u", d.Otro));
        var documento = await EscalarAsync<int>(cn, tx, Emitir, ("s", d.Sucursal), ("x", d.Servicio), ("n", 80), ("u", d.Otro));
        await EjecutarAsync(cn, tx, CierreDirecto, ("c", otra), ("u", d.Otro));
        return documento;
    }

    private static async Task<T> ConLimiteAsync<T>(Task<T> tarea)
    {
        if (await Task.WhenAny(tarea, Task.Delay(TimeSpan.FromSeconds(20))) != tarea)
            Assert.Fail("La operación no terminó: posible espera circular.");
        return await tarea;
    }

    [Fact]
    public Task Dos_aperturas_simultaneas_del_mismo_usuario_se_esperan_y_queda_una_sola_caja() =>
        ConDatosAsync(async d =>
        {
            await using var cnA = await AbrirAsync();
            await using var cnB = await AbrirAsync();

            // A: abre su caja (sin confirmar)
            await using var txA = await cnA.BeginTransactionAsync();
            await EscalarAsync<int>(cnA, txA, Abrir, ("s", d.Sucursal), ("u", d.Usuario));

            // B: la misma apertura espera el candado de la caja del usuario
            await using var txB = await cnB.BeginTransactionAsync();
            var apertura = EscalarAsync<int>(cnB, txB, Abrir, ("s", d.Sucursal), ("u", d.Usuario));
            await EsperarBloqueoAsync(cnB, apertura);

            // A se revierte: B abre la suya y es la única abierta del usuario
            await txA.RollbackAsync();
            var caja = await ConLimiteAsync(apertura);
            Assert.Equal(1L, await EscalarAsync<long>(cnB, txB,
                "SELECT count(*) FROM fac.caja_sesion WHERE usuario_id = @u AND estado = 'ABIERTA'", ("u", d.Usuario)));
            Assert.True(caja > 0);
            await txB.RollbackAsync();
        });

    [Fact]
    public Task Desactivar_la_sucursal_espera_a_la_apertura_en_curso_y_la_apertura_espera_a_la_desactivacion() =>
        ConDatosAsync(async d =>
        {
            const string Desactivar = "SELECT cfg.fn_sucursal_cambiar_estado(@s, false, NULL, NULL)";

            // 1) Apertura en curso (sucursal FOR SHARE): la desactivación espera; al revertirse, desactiva
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txA = await cnA.BeginTransactionAsync();
                await EscalarAsync<int>(cnA, txA, Abrir, ("s", d.Sucursal), ("u", d.Usuario));

                await using var txB = await cnB.BeginTransactionAsync();
                var desactivacion = EjecutarAsync(cnB, txB, Desactivar, ("s", d.Sucursal));
                await EsperarBloqueoAsync(cnB, desactivacion);
                await txA.RollbackAsync();
                await ConLimiteAsync(desactivacion);
                Assert.False(await EscalarAsync<bool>(cnB, txB, "SELECT activo FROM cfg.sucursal WHERE sucursal_id = @s", ("s", d.Sucursal)));
                await txB.RollbackAsync();
            }

            // 2) Desactivación en curso (sucursal FOR UPDATE): la apertura espera y, al confirmarse, falla con 51139
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txA = await cnA.BeginTransactionAsync();
                // Mismo bloqueo que cfg.fn_sucursal_cambiar_estado, con SQL directo (sin bitácora): se confirma
                await EjecutarAsync(cnA, txA,
                    """
                    SELECT 1 FROM cfg.sucursal WHERE sucursal_id = @s FOR UPDATE;
                    UPDATE cfg.sucursal SET activo = false WHERE sucursal_id = @s;
                    """, ("s", d.Sucursal));

                await using var txB = await cnB.BeginTransactionAsync();
                var apertura = EscalarAsync<int>(cnB, txB, Abrir, ("s", d.Sucursal), ("u", d.Usuario));
                await EsperarBloqueoAsync(cnB, apertura);
                await txA.CommitAsync();
                var e = await Assert.ThrowsAsync<PostgresException>(() => ConLimiteAsync(apertura));
                Assert.Equal("51139", e.SqlState);
                await txB.RollbackAsync();
            }
        });

    [Fact]
    public Task Dos_salidas_a_la_vez_se_esperan_y_la_segunda_ve_el_esperado_que_dejo_la_primera() =>
        ConDatosAsync(async d =>
        {
            var caja = await CajaAsync(d.Sucursal, d.Usuario, 100m);
            await using var cnA = await AbrirAsync();
            await using var cnB = await AbrirAsync();

            // A: una salida de 70 en curso (se confirmará)
            await using var txA = await cnA.BeginTransactionAsync();
            await EjecutarAsync(cnA, txA, SalidaDirecta, ("c", caja), ("monto", 70m), ("u", d.Usuario));

            // B: otra salida de 70 espera la caja
            await using (var txB = await cnB.BeginTransactionAsync())
            {
                var salida = EscalarAsync<int>(cnB, txB, Salida, ("s", d.Sucursal), ("monto", 70m), ("u", d.Usuario));
                await EsperarBloqueoAsync(cnB, salida);

                // A confirma: B ve que solo quedan 30 y no deja el esperado en negativo
                await txA.CommitAsync();
                var e = await Assert.ThrowsAsync<PostgresException>(() => ConLimiteAsync(salida));
                Assert.Equal("51645", e.SqlState);
                await txB.RollbackAsync();
            }

            // Lo que sí cabe: una salida de 30 deja el esperado en 0
            await using (var txB = await cnB.BeginTransactionAsync())
            {
                await EscalarAsync<int>(cnB, txB, Salida, ("s", d.Sucursal), ("monto", 30m), ("u", d.Usuario));
                Assert.Equal(0m, await EscalarAsync<decimal>(cnB, txB, "SELECT fac.fn_caja_efectivo_esperado(@c)", ("c", caja)));
                await txB.RollbackAsync();
            }
        });

    [Fact]
    public Task Emitir_mientras_se_cierra_la_caja_espera_y_el_cierre_espera_a_la_emision_en_curso() =>
        ConDatosAsync(async d =>
        {
            // 1) Cierre en curso (se confirma): la emisión espera la caja y, ya cerrada, no entra en ella
            var caja = await CajaAsync(d.Sucursal, d.Usuario, 0m);
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txA = await cnA.BeginTransactionAsync();
                await EjecutarAsync(cnA, txA, CierreDirecto, ("c", caja), ("u", d.Usuario));

                await using var txB = await cnB.BeginTransactionAsync();
                var obligatoria = await EscalarAsync<string>(cnB, txB, "SELECT cfg.fn_parametro_valor('CAJA_OBLIGATORIA')");
                var emision = EscalarAsync<int>(cnB, txB, Emitir, ("s", d.Sucursal), ("x", d.Servicio), ("n", 25), ("u", d.Usuario));
                await EsperarBloqueoAsync(cnB, emision);
                await txA.CommitAsync();

                if (obligatoria == "SI")
                {
                    var e = await Assert.ThrowsAsync<PostgresException>(() => ConLimiteAsync(emision));
                    Assert.Equal("51605", e.SqlState);
                }
                else
                {
                    var documento = await ConLimiteAsync(emision);
                    Assert.True(await EscalarAsync<bool>(cnB, txB,
                        "SELECT caja_sesion_id IS NULL FROM fac.documento WHERE documento_id = @d", ("d", documento)));
                }

                await txB.RollbackAsync();
            }

            // 2) Emisión en curso (caja FOR SHARE): el cierre real espera y, al revertirse la emisión, cierra
            var nueva = await CajaAsync(d.Sucursal, d.Usuario, 0m);
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txA = await cnA.BeginTransactionAsync();
                var documento = await EscalarAsync<int>(cnA, txA, Emitir, ("s", d.Sucursal), ("x", d.Servicio), ("n", 25), ("u", d.Usuario));
                Assert.Equal(nueva, await EscalarAsync<int>(cnA, txA,
                    "SELECT caja_sesion_id FROM fac.documento WHERE documento_id = @d", ("d", documento)));

                await using var txB = await cnB.BeginTransactionAsync();
                var cierre = EjecutarAsync(cnB, txB,
                    """
                    SELECT fac.fn_caja_cerrar(@s, @c,
                        jsonb_build_array(jsonb_build_object('forma_pago_id', (SELECT forma_pago_id FROM cat.forma_pago WHERE es_efectivo), 'monto', 0)),
                        NULL, @u, NULL)
                    """, ("s", d.Sucursal), ("c", nueva), ("u", d.Usuario));
                await EsperarBloqueoAsync(cnB, cierre);
                await txA.RollbackAsync();
                await ConLimiteAsync(cierre);
                Assert.Equal("CERRADA", await EscalarAsync<string>(cnB, txB,
                    "SELECT estado FROM fac.caja_sesion WHERE caja_sesion_id = @c", ("c", nueva)));
                await txB.RollbackAsync();
            }
        });

    [Fact]
    public Task Anular_mientras_se_registra_una_salida_espera_la_caja_y_ve_lo_que_quedo() =>
        ConDatosAsync(async d =>
        {
            // La caja de quien anula tiene 100; anular el recibo devuelve 80 desde ella
            var caja = await CajaAsync(d.Sucursal, d.Usuario, 100m);

            // 1) Salida de 30 en curso que se revierte: la anulación espera la caja y luego devuelve los 80
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txB = await cnB.BeginTransactionAsync();
                var documento = await DocumentoDeCajaCerradaAsync(cnB, txB, d);

                await using var txA = await cnA.BeginTransactionAsync();
                await EjecutarAsync(cnA, txA, SalidaDirecta, ("c", caja), ("monto", 30m), ("u", d.Usuario));

                var anulacion = EscalarAsync<string>(cnB, txB, Anular, ("s", d.Sucursal), ("doc", documento), ("u", d.Usuario));
                await EsperarBloqueoAsync(cnB, anulacion);
                await txA.RollbackAsync();
                Assert.Contains("\"modo\": \"DEVOLUCION\"", await ConLimiteAsync(anulacion));
                Assert.Equal(20m, await EscalarAsync<decimal>(cnB, txB, "SELECT fac.fn_caja_efectivo_esperado(@c)", ("c", caja)));
                await txB.RollbackAsync();
            }

            // 2) Salida de 30 en curso que se confirma: la anulación espera y ve que solo quedan 70 (51658)
            await using (var cnA = await AbrirAsync())
            await using (var cnB = await AbrirAsync())
            {
                await using var txB = await cnB.BeginTransactionAsync();
                var documento = await DocumentoDeCajaCerradaAsync(cnB, txB, d);

                await using var txA = await cnA.BeginTransactionAsync();
                await EjecutarAsync(cnA, txA, SalidaDirecta, ("c", caja), ("monto", 30m), ("u", d.Usuario));

                var anulacion = EscalarAsync<string>(cnB, txB, Anular, ("s", d.Sucursal), ("doc", documento), ("u", d.Usuario));
                await EsperarBloqueoAsync(cnB, anulacion);
                await txA.CommitAsync();
                var e = await Assert.ThrowsAsync<PostgresException>(() => ConLimiteAsync(anulacion));
                Assert.Equal("51658", e.SqlState);
                await txB.RollbackAsync();
            }
        });
}
