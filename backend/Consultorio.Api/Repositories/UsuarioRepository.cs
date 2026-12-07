using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;

namespace Consultorio.Api.Repositories;

public interface IUsuarioRepository
{
    Task<UsuarioLogin?> ObtenerParaLoginAsync(string nombreUsuario);
    Task<ResultadoIntentoFallido> RegistrarFalloAsync(int usuarioId, string? direccionIp);
    Task RegistrarExitoAsync(int usuarioId, string? direccionIp);
    Task<SesionDb?> ObtenerSesionAsync(int usuarioId, int versionSesion);
    Task<string?> ObtenerHashAsync(int usuarioId);
    Task<int> CambiarContrasenaAsync(int usuarioId, string hash, string? direccionIp);
    Task<IReadOnlyList<UsuarioFila>> ListarAsync(string? texto, int? rolId, bool? activo, int limite);
    Task<UsuarioFila?> ObtenerAsync(int usuarioId);
    Task<int> CrearAsync(string nombreUsuario, string nombreCompleto, string? correo, int rolId, int? medicoId, string hash, int usuarioAccionId, string? direccionIp);
    Task EditarAsync(int usuarioId, string nombreCompleto, string? correo, int rolId, int? medicoId, int usuarioAccionId, string? direccionIp);
    Task CambiarEstadoAsync(int usuarioId, bool activo, int usuarioAccionId, string? direccionIp);
    Task ResetearContrasenaAsync(int usuarioId, string hash, int usuarioAccionId, string? direccionIp);
    Task<UsuarioActual?> ObtenerActualAsync(int usuarioId);
    Task RegistrarBitacoraAsync(int? usuarioId, string pantalla, string accion, string detalleJson, string? direccionIp);
}

public sealed class UsuarioRepository(IDb db) : IUsuarioRepository
{
    public Task<UsuarioLogin?> ObtenerParaLoginAsync(string nombreUsuario) =>
        db.QueryFirstOrDefaultAsync<UsuarioLogin>(
            "SELECT * FROM seg.fn_login_obtener_usuario(p_nombre_usuario => @nombreUsuario)",
            new { nombreUsuario });

    public async Task<ResultadoIntentoFallido> RegistrarFalloAsync(int usuarioId, string? direccionIp) =>
        await db.QueryFirstOrDefaultAsync<ResultadoIntentoFallido>(
            "SELECT * FROM seg.fn_login_registrar_fallo(p_usuario_id => @usuarioId, p_direccion_ip => @direccionIp)",
            new { usuarioId, direccionIp })
        ?? throw new InvalidOperationException("seg.fn_login_registrar_fallo no devolvió resultado.");

    public Task RegistrarExitoAsync(int usuarioId, string? direccionIp) =>
        db.ExecuteAsync(
            "SELECT seg.fn_login_registrar_exito(p_usuario_id => @usuarioId, p_direccion_ip => @direccionIp)",
            new { usuarioId, direccionIp });

    public Task<SesionDb?> ObtenerSesionAsync(int usuarioId, int versionSesion) =>
        db.QueryFirstOrDefaultAsync<SesionDb>(
            "SELECT * FROM seg.fn_sesion_obtener(p_usuario_id => @usuarioId, p_version_sesion => @versionSesion)",
            new { usuarioId, versionSesion });

    public Task<string?> ObtenerHashAsync(int usuarioId) =>
        db.QueryFirstOrDefaultAsync<string>(
            "SELECT seg.fn_usuario_obtener_hash(p_usuario_id => @usuarioId)", new { usuarioId });

    public async Task<int> CambiarContrasenaAsync(int usuarioId, string hash, string? direccionIp) =>
        await db.QueryFirstOrDefaultAsync<int>(
            "SELECT seg.fn_usuario_cambiar_contrasena(p_usuario_id => @usuarioId, p_contrasena_hash => @hash, p_direccion_ip => @direccionIp)",
            new { usuarioId, hash, direccionIp });

    public Task<IReadOnlyList<UsuarioFila>> ListarAsync(string? texto, int? rolId, bool? activo, int limite) =>
        db.QueryAsync<UsuarioFila>(
            "SELECT * FROM seg.fn_usuario_listar(p_texto => @texto, p_rol_id => @rolId, p_activo => @activo, p_limite => @limite)",
            new { texto, rolId, activo, limite });

    public Task<UsuarioFila?> ObtenerAsync(int usuarioId) =>
        db.QueryFirstOrDefaultAsync<UsuarioFila>(
            "SELECT *, 1::bigint AS total_filas FROM seg.fn_usuario_obtener(p_usuario_id => @usuarioId)", new { usuarioId });

    /// <summary>Crea y liga el médico en una sola sentencia: todo o nada.</summary>
    public async Task<int> CrearAsync(string nombreUsuario, string nombreCompleto, string? correo, int rolId, int? medicoId,
        string hash, int usuarioAccionId, string? direccionIp) =>
        await db.QueryFirstOrDefaultAsync<int>(
            """
            SELECT seg.fn_usuario_medico_ligar(
                seg.fn_usuario_crear(p_nombre_usuario => @nombreUsuario, p_nombre_completo => @nombreCompleto,
                    p_correo => @correo, p_rol_id => @rolId, p_contrasena_hash => @hash,
                    p_usuario_accion_id => @usuarioAccionId, p_direccion_ip => @direccionIp),
                @medicoId, @usuarioAccionId, @direccionIp)
            """,
            new { nombreUsuario, nombreCompleto, correo, rolId, medicoId, hash, usuarioAccionId, direccionIp });

    /// <summary>Edita y liga (o desliga) el médico en una sola sentencia: todo o nada, en ese orden.</summary>
    public Task EditarAsync(int usuarioId, string nombreCompleto, string? correo, int rolId, int? medicoId, int usuarioAccionId,
        string? direccionIp) =>
        db.ExecuteAsync(
            """
            WITH editado AS (
                SELECT seg.fn_usuario_editar(p_usuario_id => @usuarioId, p_nombre_completo => @nombreCompleto,
                    p_correo => @correo, p_rol_id => @rolId, p_usuario_accion_id => @usuarioAccionId,
                    p_direccion_ip => @direccionIp)
            )
            SELECT seg.fn_usuario_medico_ligar(@usuarioId, @medicoId, @usuarioAccionId, @direccionIp) FROM editado
            """,
            new { usuarioId, nombreCompleto, correo, rolId, medicoId, usuarioAccionId, direccionIp });

    public Task CambiarEstadoAsync(int usuarioId, bool activo, int usuarioAccionId, string? direccionIp) =>
        db.ExecuteAsync(
            """
            SELECT seg.fn_usuario_cambiar_estado(p_usuario_id => @usuarioId, p_activo => @activo,
                p_usuario_accion_id => @usuarioAccionId, p_direccion_ip => @direccionIp)
            """,
            new { usuarioId, activo, usuarioAccionId, direccionIp });

    public Task ResetearContrasenaAsync(int usuarioId, string hash, int usuarioAccionId, string? direccionIp) =>
        db.ExecuteAsync(
            """
            SELECT seg.fn_usuario_resetear_contrasena(p_usuario_id => @usuarioId, p_contrasena_hash => @hash,
                p_usuario_accion_id => @usuarioAccionId, p_direccion_ip => @direccionIp)
            """,
            new { usuarioId, hash, usuarioAccionId, direccionIp });

    public Task<UsuarioActual?> ObtenerActualAsync(int usuarioId) =>
        db.QueryFirstOrDefaultAsync<UsuarioActual>(
            "SELECT * FROM seg.fn_usuario_obtener_actual(p_usuario_id => @usuarioId)",
            new { usuarioId });

    public Task RegistrarBitacoraAsync(int? usuarioId, string pantalla, string accion, string detalleJson, string? direccionIp) =>
        db.ExecuteAsync(
            """
            SELECT seg.fn_bitacora_registrar(
                p_usuario_id => @usuarioId, p_pantalla_codigo => @pantalla, p_accion => @accion,
                p_entidad => 'seg.usuario', p_entidad_id => @usuarioId::bigint,
                p_detalle => @detalleJson::jsonb, p_direccion_ip => @direccionIp)
            """,
            new { usuarioId, pantalla, accion, detalleJson, direccionIp });
}
