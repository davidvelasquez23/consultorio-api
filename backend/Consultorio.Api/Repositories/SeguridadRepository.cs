using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;

namespace Consultorio.Api.Repositories;

public interface IRolRepository
{
    Task<IReadOnlyList<RolFila>> ListarAsync();
    Task<int> CrearAsync(string nombre, string? descripcion, int usuarioAccionId, string? direccionIp);
    Task EditarAsync(int rolId, string nombre, string? descripcion, int usuarioAccionId, string? direccionIp);
    Task CambiarEstadoAsync(int rolId, bool activo, int usuarioAccionId, string? direccionIp);
}

public sealed class RolRepository(IDb db) : IRolRepository
{
    public Task<IReadOnlyList<RolFila>> ListarAsync() =>
        db.QueryAsync<RolFila>("SELECT * FROM seg.fn_rol_listar()");

    public async Task<int> CrearAsync(string nombre, string? descripcion, int usuarioAccionId, string? direccionIp) =>
        await db.QueryFirstOrDefaultAsync<int>(
            """
            SELECT seg.fn_rol_crear(p_nombre => @nombre, p_descripcion => @descripcion,
                p_usuario_accion_id => @usuarioAccionId, p_direccion_ip => @direccionIp)
            """,
            new { nombre, descripcion, usuarioAccionId, direccionIp });

    public Task EditarAsync(int rolId, string nombre, string? descripcion, int usuarioAccionId, string? direccionIp) =>
        db.ExecuteAsync(
            """
            SELECT seg.fn_rol_editar(p_rol_id => @rolId, p_nombre => @nombre, p_descripcion => @descripcion,
                p_usuario_accion_id => @usuarioAccionId, p_direccion_ip => @direccionIp)
            """,
            new { rolId, nombre, descripcion, usuarioAccionId, direccionIp });

    public Task CambiarEstadoAsync(int rolId, bool activo, int usuarioAccionId, string? direccionIp) =>
        db.ExecuteAsync(
            """
            SELECT seg.fn_rol_cambiar_estado(p_rol_id => @rolId, p_activo => @activo,
                p_usuario_accion_id => @usuarioAccionId, p_direccion_ip => @direccionIp)
            """,
            new { rolId, activo, usuarioAccionId, direccionIp });
}

public interface IPermisoRepository
{
    Task<bool> TieneAsync(int rolId, string pantalla, string accion);
    /// <summary>Permisos efectivos (autorización): el rol de sistema todo, un rol inactivo nada.</summary>
    Task<IReadOnlyList<(string Pantalla, string Accion)>> ObtenerDelRolAsync(int rolId);
    /// <summary>Permisos guardados (matriz de SEG-04): también los de un rol inactivo.</summary>
    Task<IReadOnlyList<(string Pantalla, string Accion)>> ObtenerAsignadosAsync(int rolId);
    Task<IReadOnlyList<PantallaFila>> ListarPantallasAsync();
    Task<IReadOnlyList<PantallaFila>> MenuAsync(int rolId);
    Task GuardarAsync(int rolId, string permisosJson, int usuarioAccionId, string? direccionIp);
}

public sealed class PermisoRepository(IDb db) : IPermisoRepository
{
    public async Task<bool> TieneAsync(int rolId, string pantalla, string accion) =>
        await db.QueryFirstOrDefaultAsync<bool>(
            "SELECT seg.fn_permiso_tiene(p_rol_id => @rolId, p_pantalla_codigo => @pantalla, p_accion => @accion)",
            new { rolId, pantalla, accion });

    public async Task<IReadOnlyList<(string Pantalla, string Accion)>> ObtenerDelRolAsync(int rolId) =>
        (await db.QueryAsync<PermisoFila>("SELECT * FROM seg.fn_permisos_rol(p_rol_id => @rolId)", new { rolId }))
        .Select(p => (p.PantallaCodigo, p.Accion)).ToList();

    public async Task<IReadOnlyList<(string Pantalla, string Accion)>> ObtenerAsignadosAsync(int rolId) =>
        (await db.QueryAsync<PermisoFila>(
            """
            SELECT pantalla_codigo, accion
            FROM seg.fn_permisos_rol(p_rol_id => @rolId)
            WHERE EXISTS (SELECT 1 FROM seg.rol WHERE rol_id = @rolId AND es_sistema)
            UNION ALL
            SELECT p.codigo, rp.accion
            FROM seg.rol_permiso rp
            JOIN seg.pantalla p ON p.pantalla_id = rp.pantalla_id
            JOIN seg.rol r ON r.rol_id = rp.rol_id
            WHERE rp.rol_id = @rolId AND rp.permitido AND NOT r.es_sistema
            """, new { rolId }))
        .Select(p => (p.PantallaCodigo, p.Accion)).ToList();

    public Task<IReadOnlyList<PantallaFila>> ListarPantallasAsync() =>
        db.QueryAsync<PantallaFila>("SELECT * FROM seg.fn_pantalla_listar()");

    public Task<IReadOnlyList<PantallaFila>> MenuAsync(int rolId) =>
        db.QueryAsync<PantallaFila>("SELECT *, true AS habilitada FROM seg.fn_menu(p_rol_id => @rolId)", new { rolId });

    public Task GuardarAsync(int rolId, string permisosJson, int usuarioAccionId, string? direccionIp) =>
        db.ExecuteAsync(
            """
            SELECT seg.fn_permisos_guardar(p_rol_id => @rolId, p_permisos => @permisosJson::jsonb,
                p_usuario_accion_id => @usuarioAccionId, p_direccion_ip => @direccionIp)
            """,
            new { rolId, permisosJson, usuarioAccionId, direccionIp });
}

public interface IBitacoraRepository
{
    Task<IReadOnlyList<BitacoraFila>> ListarAsync(DateTime? desde, DateTime? hasta, int? usuarioId, string? pantalla,
        string? accion, int pagina, int tamano);
    Task<IReadOnlyList<string>> AccionesAsync();
}

public sealed class BitacoraRepository(IDb db) : IBitacoraRepository
{
    public Task<IReadOnlyList<BitacoraFila>> ListarAsync(DateTime? desde, DateTime? hasta, int? usuarioId,
        string? pantalla, string? accion, int pagina, int tamano) =>
        db.QueryAsync<BitacoraFila>(
            """
            SELECT bitacora_id, fecha, usuario_id, nombre_usuario, pantalla_codigo, accion, entidad, entidad_id,
                   detalle::text AS detalle, direccion_ip, total_filas
            FROM seg.fn_bitacora_listar(p_desde => @desde::date, p_hasta => @hasta::date, p_usuario_id => @usuarioId,
                p_pantalla_codigo => @pantalla, p_accion => @accion, p_pagina => @pagina, p_tamano => @tamano)
            """,
            new { desde, hasta, usuarioId, pantalla, accion, pagina, tamano });

    public Task<IReadOnlyList<string>> AccionesAsync() =>
        db.QueryAsync<string>("SELECT accion FROM seg.fn_bitacora_acciones()");
}
