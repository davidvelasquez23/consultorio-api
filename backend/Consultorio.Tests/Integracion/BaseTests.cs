using Consultorio.Api.Infrastructure;
using Consultorio.Tests.Infraestructura;
using Npgsql;

namespace Consultorio.Tests.Integracion;

/// <summary>Reglas que viven en la base (todo dentro de una transacción que se revierte).</summary>
public sealed class BaseTests
{
    [Fact]
    public async Task Fn_ahora_es_la_hora_UTC_menos_6()
    {
        await using var db = await DbPrueba.AbrirAsync();

        var diferencia = await db.ScalarAsync<double>(
            "SELECT extract(epoch FROM cfg.fn_ahora() - (now() AT TIME ZONE 'UTC')::timestamp(0))");

        Assert.Equal(-6 * 3600, diferencia);
    }

    [Fact]
    public async Task El_reloj_de_la_API_y_la_base_coinciden_en_la_hora_de_Honduras()
    {
        await using var db = await DbPrueba.AbrirAsync();

        // Fuera de la transacción de prueba: now() de la transacción queda fijo al abrirla.
        await using var cn = new NpgsqlConnection(ConexionPrueba.Cadena);
        await cn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT cfg.fn_ahora()", cn);
        var baseAhora = (DateTime)(await cmd.ExecuteScalarAsync())!;
        var apiAhora = new RelojHonduras(TimeProvider.System).Ahora();

        Assert.InRange((apiAhora - baseAhora).Duration(), TimeSpan.Zero, TimeSpan.FromMinutes(2));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("CONFIRMAR:SIN_STOCK", "CONFIRMAR:SIN_STOCK")]
    [InlineData("BLOQUEADO", "BLOQUEADO")]
    public async Task Fn_error_lanza_el_codigo_de_negocio_con_su_tipo(string? tipo, string? hintEsperado)
    {
        await using var db = await DbPrueba.AbrirAsync();

        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync("SELECT cfg.fn_error('51099', 'Mensaje de prueba.', @tipo)", new { tipo }));

        Assert.Equal("51099", ex.SqlState);
        Assert.Equal("Mensaje de prueba.", ex.MessageText);
        Assert.Equal(hintEsperado, string.IsNullOrEmpty(ex.Hint) ? null : ex.Hint);
    }

    [Theory]
    [InlineData("50001")]
    [InlineData("51900")]
    public async Task Fn_error_rechaza_codigos_fuera_de_510xx_518xx(string codigo)
    {
        await using var db = await DbPrueba.AbrirAsync();

        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync("SELECT cfg.fn_error(@codigo, 'x')", new { codigo }));

        Assert.NotEqual(codigo, ex.SqlState);
    }

    [Fact]
    public async Task La_bitacora_no_se_modifica_ni_se_borra()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var id = await db.ScalarAsync<long>(
            "SELECT seg.fn_bitacora_registrar(NULL, 'SEG-01', 'PRUEBA', NULL, NULL, '{\"prueba\":true}', NULL)");

        var upd = await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync("UPDATE seg.bitacora SET accion = 'OTRA' WHERE bitacora_id = @id", new { id }));
        var del = await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync("DELETE FROM seg.bitacora WHERE bitacora_id = @id", new { id }));

        Assert.Equal("51001", upd.SqlState);
        Assert.Equal("51001", del.SqlState);
    }

    [Fact]
    public async Task La_bitacora_no_se_vacia_con_TRUNCATE()
    {
        await using var db = await DbPrueba.AbrirAsync();

        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteAsync("TRUNCATE seg.bitacora"));

        Assert.Equal("51001", ex.SqlState);
    }

    [Fact]
    public async Task Cinco_fallos_bloquean_15_minutos_y_el_exito_reinicia_el_contador()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var usuarioId = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123");

        for (var i = 1; i <= 4; i++)
        {
            var r = await db.QueryFirstOrDefaultAsync<(int Intentos, DateTime? Hasta)>(
                "SELECT * FROM seg.fn_login_registrar_fallo(@usuarioId, NULL)", new { usuarioId });
            Assert.Equal(i, r.Intentos);
            Assert.Null(r.Hasta);
        }

        var quinto = await db.QueryFirstOrDefaultAsync<(int Intentos, DateTime? Hasta)>(
            "SELECT * FROM seg.fn_login_registrar_fallo(@usuarioId, NULL)", new { usuarioId });
        var esperado = await db.ScalarAsync<DateTime>("SELECT cfg.fn_ahora() + interval '15 minutes'");
        Assert.Equal(5, quinto.Intentos);
        Assert.Equal(esperado, quinto.Hasta);

        // Mientras está bloqueado, el éxito se rechaza con 51002 (BLOQUEADO)
        var principal = await db.SucursalPrincipalAsync();
        var bloqueado = await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync("SELECT seg.fn_login_registrar_exito(@usuarioId, @principal, NULL)", new { usuarioId, principal }));
        Assert.Equal("51002", bloqueado.SqlState);
        Assert.Equal("BLOQUEADO", bloqueado.Hint);

        // Vencido el bloqueo, el éxito pone el contador en 0
        await db.ExecuteAsync("UPDATE seg.usuario SET bloqueado_hasta = cfg.fn_ahora() - interval '1 minute' WHERE usuario_id = @usuarioId", new { usuarioId });
        await db.ExecuteAsync("SELECT seg.fn_login_registrar_exito(@usuarioId, @principal, NULL)", new { usuarioId, principal });
        var estado = await db.QueryFirstOrDefaultAsync<(int Intentos, DateTime? Hasta)>(
            "SELECT intentos_fallidos, bloqueado_hasta FROM seg.usuario WHERE usuario_id = @usuarioId", new { usuarioId });
        Assert.Equal(0, estado.Intentos);
        Assert.Null(estado.Hasta);
    }

    [Fact]
    public async Task Un_bloqueo_vencido_no_cuenta_el_contador_empieza_de_nuevo()
    {
        await using var db = await DbPrueba.AbrirAsync();
        var usuarioId = await db.CrearUsuarioAsync(DbPrueba.NombreUnico(), "Correcta123");
        await db.ExecuteAsync(
            "UPDATE seg.usuario SET intentos_fallidos = 5, bloqueado_hasta = cfg.fn_ahora() - interval '1 minute' WHERE usuario_id = @usuarioId",
            new { usuarioId });

        var r = await db.QueryFirstOrDefaultAsync<(int Intentos, DateTime? Hasta)>(
            "SELECT * FROM seg.fn_login_registrar_fallo(@usuarioId, NULL)", new { usuarioId });

        Assert.Equal(1, r.Intentos);
        Assert.Null(r.Hasta);
    }

    [Theory]
    [InlineData("#1f5f8b")]
    [InlineData("1F5F8B")]
    [InlineData("#1F5F8")]
    [InlineData("#1F5F8G")]
    [InlineData("azul")]
    public async Task Los_colores_del_consultorio_solo_aceptan_RRGGBB_en_mayusculas(string color)
    {
        await using var db = await DbPrueba.AbrirAsync();

        var p = await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync("UPDATE cfg.consultorio SET color_primario = @color WHERE consultorio_id IS NOT NULL", new { color }));
        var s = await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync("UPDATE cfg.consultorio SET color_secundario = @color WHERE consultorio_id IS NOT NULL", new { color }));

        Assert.Equal(PostgresErrorCodes.CheckViolation, p.SqlState);
        Assert.Equal(PostgresErrorCodes.CheckViolation, s.SqlState);
    }

    [Fact]
    public async Task Los_colores_predeterminados_son_1F5F8B_y_2A9D8F()
    {
        await using var db = await DbPrueba.AbrirAsync();

        var defaults = await db.QueryAsync<(string Columna, string Defecto)>(
            """
            SELECT column_name, column_default FROM information_schema.columns
            WHERE table_schema = 'cfg' AND table_name = 'consultorio'
              AND column_name IN ('color_primario', 'color_secundario')
            ORDER BY column_name
            """);

        Assert.Contains("#1F5F8B", defaults.Single(d => d.Columna == "color_primario").Defecto);
        Assert.Contains("#2A9D8F", defaults.Single(d => d.Columna == "color_secundario").Defecto);
    }

    [Fact]
    public async Task El_consultorio_tiene_una_sola_fila()
    {
        await using var db = await DbPrueba.AbrirAsync();

        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            db.ExecuteAsync("INSERT INTO cfg.consultorio (nombre) VALUES ('[PRUEBA] segundo')"));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, ex.SqlState);
    }
}
