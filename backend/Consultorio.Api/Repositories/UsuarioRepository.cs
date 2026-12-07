using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;

namespace Consultorio.Api.Repositories;

public interface IUsuarioRepository
{
    Task<UsuarioLogin?> ObtenerParaLoginAsync(string nombreUsuario);
    Task<ResultadoIntentoFallido> RegistrarFalloAsync(int usuarioId, string? direccionIp);
    Task RegistrarExitoAsync(int usuarioId, string? direccionIp);
    Task<bool> ValidarSesionAsync(int usuarioId, int versionSesion);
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

    public async Task<bool> ValidarSesionAsync(int usuarioId, int versionSesion) =>
        await db.QueryFirstOrDefaultAsync<bool>(
            "SELECT seg.fn_sesion_validar(p_usuario_id => @usuarioId, p_version_sesion => @versionSesion)",
            new { usuarioId, versionSesion });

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
