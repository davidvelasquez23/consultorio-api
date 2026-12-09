using System.Text.Json;
using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;

namespace Consultorio.Api.Repositories;

/// <summary>
/// EGR-01 y EGR-02: todo pasa por las funciones egr.fn_* (reglas, bloqueos, movimientos, egresos y
/// bitácora en la base). La sucursal sale siempre de la sesión.
/// </summary>
public interface IEgresosRepository
{
    Task<IReadOnlyList<EgresoFila>> ListarEgresosAsync(DateTime? desde, DateTime? hasta, string? origen, int? categoriaGastoId,
        int? proveedorId, string? estado, string? texto, int limite, int? id = null);
    Task<int> RegistrarGastoAsync(GastoGuardarRequest r, ComprobanteNuevo? comprobante, int usuarioAccionId, string? ip);
    Task EditarGastoAsync(int id, GastoGuardarRequest r, int usuarioAccionId, string? ip);
    Task AnularGastoAsync(int id, string motivo, int usuarioAccionId, string? ip);
    Task<int> GuardarComprobanteAsync(int id, ComprobanteNuevo comprobante, int usuarioAccionId, string? ip);
    Task<IReadOnlyList<ComprobanteFila>> ListarComprobantesAsync(int id);
    Task<ComprobanteAbiertoFila?> AbrirComprobanteAsync(int comprobanteId, string accion, int usuarioAccionId, string? ip);

    Task<IReadOnlyList<ConsumoFila>> ListarConsumosAsync(DateTime? desde, DateTime? hasta, int? pacienteId, string? estado, int limite,
        int? id = null);
    Task<IReadOnlyList<ConsumoLineaFila>> ListarLineasConsumoAsync(int consumoId);
    Task<int> RegistrarConsumoAsync(ConsumoCrearRequest r, int usuarioAccionId, string? ip);
    Task AnularConsumoAsync(int id, string motivo, int usuarioAccionId, string? ip);
}

/// <summary>Metadatos de un comprobante ya guardado en el almacén.</summary>
public sealed record ComprobanteNuevo(string NombreArchivo, string TipoMime, int TamanoBytes, string Clave);

public sealed class EgresosRepository(IDb db, ISucursalSesion sesion) : IEgresosRepository
{
    private static DateTime? Dia(DateOnly? d) => d?.ToDateTime(TimeOnly.MinValue);

    // ---------- EGR-01 ----------

    public Task<IReadOnlyList<EgresoFila>> ListarEgresosAsync(DateTime? desde, DateTime? hasta, string? origen, int? categoriaGastoId,
        int? proveedorId, string? estado, string? texto, int limite, int? id = null) =>
        db.QueryAsync<EgresoFila>(
            """
            SELECT * FROM egr.fn_egreso_listar(@sucursalId, @desde::date, @hasta::date, @origen, @categoriaGastoId, @proveedorId,
                                               @estado, @texto, @limite, @id)
            """,
            new { sucursalId = sesion.Requerida(), desde, hasta, origen, categoriaGastoId, proveedorId, estado, texto, limite, id });

    public async Task<int> RegistrarGastoAsync(GastoGuardarRequest r, ComprobanteNuevo? comprobante, int usuarioAccionId, string? ip) =>
        await db.QueryFirstOrDefaultAsync<int>(
            """
            SELECT egr.fn_gasto_registrar(@sucursalId, @categoriaGastoId, @fecha::date, @monto, @proveedorId, @numeroDocumento,
                                          @descripcion, @nombre, @tipo, @tamano, @clave, @usuarioAccionId, @ip)
            """,
            new
            {
                sucursalId = sesion.Requerida(),
                categoriaGastoId = r.CategoriaGastoId,
                fecha = Dia(r.Fecha),
                monto = r.Monto,
                proveedorId = r.ProveedorId,
                numeroDocumento = r.NumeroDocumento,
                descripcion = r.Descripcion,
                nombre = comprobante?.NombreArchivo,
                tipo = comprobante?.TipoMime,
                tamano = comprobante?.TamanoBytes,
                clave = comprobante?.Clave,
                usuarioAccionId,
                ip
            });

    public Task EditarGastoAsync(int id, GastoGuardarRequest r, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync(
            """
            SELECT egr.fn_gasto_editar(@sucursalId, @id, @categoriaGastoId, @fecha::date, @monto, @proveedorId, @numeroDocumento,
                                       @descripcion, @usuarioAccionId, @ip)
            """,
            new
            {
                sucursalId = sesion.Requerida(),
                id,
                categoriaGastoId = r.CategoriaGastoId,
                fecha = Dia(r.Fecha),
                monto = r.Monto,
                proveedorId = r.ProveedorId,
                numeroDocumento = r.NumeroDocumento,
                descripcion = r.Descripcion,
                usuarioAccionId,
                ip
            });

    public Task AnularGastoAsync(int id, string motivo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT egr.fn_gasto_anular(@sucursalId, @id, @motivo, @usuarioAccionId, @ip)",
            new { sucursalId = sesion.Requerida(), id, motivo, usuarioAccionId, ip });

    public async Task<int> GuardarComprobanteAsync(int id, ComprobanteNuevo c, int usuarioAccionId, string? ip) =>
        await db.QueryFirstOrDefaultAsync<int>(
            "SELECT egr.fn_gasto_comprobante_guardar(@sucursalId, @id, @nombre, @tipo, @tamano, @clave, @usuarioAccionId, @ip)",
            new
            {
                sucursalId = sesion.Requerida(),
                id,
                nombre = c.NombreArchivo,
                tipo = c.TipoMime,
                tamano = c.TamanoBytes,
                clave = c.Clave,
                usuarioAccionId,
                ip
            });

    public Task<IReadOnlyList<ComprobanteFila>> ListarComprobantesAsync(int id) =>
        db.QueryAsync<ComprobanteFila>("SELECT * FROM egr.fn_gasto_comprobantes(@sucursalId, @id)",
            new { sucursalId = sesion.Requerida(), id });

    public Task<ComprobanteAbiertoFila?> AbrirComprobanteAsync(int comprobanteId, string accion, int usuarioAccionId, string? ip) =>
        db.QueryFirstOrDefaultAsync<ComprobanteAbiertoFila>(
            "SELECT * FROM egr.fn_gasto_comprobante_abrir(@sucursalId, @comprobanteId, @accion, @usuarioAccionId, @ip)",
            new { sucursalId = sesion.Requerida(), comprobanteId, accion, usuarioAccionId, ip });

    // ---------- EGR-02 ----------

    public Task<IReadOnlyList<ConsumoFila>> ListarConsumosAsync(DateTime? desde, DateTime? hasta, int? pacienteId, string? estado,
        int limite, int? id = null) =>
        db.QueryAsync<ConsumoFila>(
            "SELECT * FROM egr.fn_consumo_listar(@sucursalId, @desde::date, @hasta::date, @pacienteId, @estado, @limite, @id)",
            new { sucursalId = sesion.Requerida(), desde, hasta, pacienteId, estado, limite, id });

    public Task<IReadOnlyList<ConsumoLineaFila>> ListarLineasConsumoAsync(int consumoId) =>
        db.QueryAsync<ConsumoLineaFila>("SELECT * FROM egr.fn_consumo_lineas(@consumoId)", new { consumoId });

    public async Task<int> RegistrarConsumoAsync(ConsumoCrearRequest r, int usuarioAccionId, string? ip)
    {
        var lineas = JsonSerializer.Serialize(r.Lineas.Select(l => new Dictionary<string, object?>
        {
            ["articulo_id"] = l.ArticuloId,
            ["cantidad"] = l.Cantidad
        }));
        return await db.QueryFirstOrDefaultAsync<int>(
            "SELECT egr.fn_consumo_registrar(@sucursalId, @pacienteId, @atencionId, @observacion, @lineas::jsonb, @usuarioAccionId, @ip)",
            new
            {
                sucursalId = sesion.Requerida(),
                pacienteId = r.PacienteId,
                atencionId = r.AtencionId,
                observacion = r.Observacion,
                lineas,
                usuarioAccionId,
                ip
            });
    }

    public Task AnularConsumoAsync(int id, string motivo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT egr.fn_consumo_anular(@sucursalId, @id, @motivo, @usuarioAccionId, @ip)",
            new { sucursalId = sesion.Requerida(), id, motivo, usuarioAccionId, ip });
}
