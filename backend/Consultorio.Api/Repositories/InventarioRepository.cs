using System.Text.Json;
using Consultorio.Api.Dtos;
using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;

namespace Consultorio.Api.Repositories;

/// <summary>
/// INV-01 a INV-05: todo pasa por las funciones inv.fn_* (reglas, bloqueos, movimientos y
/// bitácora en la base). La sucursal sale siempre de la sesión.
/// </summary>
public interface IInventarioRepository
{
    Task<IReadOnlyList<ExistenciaFila>> ListarExistenciasAsync(string? texto, int? categoriaArticuloId, string? estado, int limite,
        int? articuloId = null);
    Task<IReadOnlyList<MotivoAjusteFila>> ListarMotivosAsync();

    Task<IReadOnlyList<AjusteFila>> ListarAjustesAsync(DateTime? desde, DateTime? hasta, string? motivo, int limite, int? id = null);
    Task<IReadOnlyList<AjusteLineaFila>> ListarLineasAjusteAsync(int ajusteId);
    Task<int> RegistrarAjusteAsync(AjusteCrearRequest r, int usuarioAccionId, string? ip);
    Task<string> ImprimirAjusteAsync(int id, int usuarioAccionId, string? ip);

    Task<int> SaldoInicialKardexAsync(int articuloId, DateTime desde);
    Task<IReadOnlyList<KardexFila>> ListarKardexAsync(int articuloId, DateTime desde, DateTime hasta, int limite);
    Task<string> ImprimirKardexAsync(int articuloId, DateTime desde, DateTime hasta, int usuarioAccionId, string? ip);

    Task<IReadOnlyList<CompraFila>> ListarComprasAsync(DateTime? desde, DateTime? hasta, int? proveedorId, string? factura,
        string? estado, int limite, int? id = null);
    Task<IReadOnlyList<CompraLineaFila>> ListarLineasCompraAsync(int compraId);
    Task<int> RegistrarCompraAsync(CompraCrearRequest r, int usuarioAccionId, string? ip);
    Task AnularCompraAsync(int id, string motivo, int usuarioAccionId, string? ip);
}

public sealed class InventarioRepository(IDb db, ISucursalSesion sesion) : IInventarioRepository
{
    public Task<IReadOnlyList<ExistenciaFila>> ListarExistenciasAsync(string? texto, int? categoriaArticuloId, string? estado,
        int limite, int? articuloId = null) =>
        db.QueryAsync<ExistenciaFila>(
            "SELECT * FROM inv.fn_existencia_listar(@sucursalId, @texto, @categoriaArticuloId, @estado, @limite, @articuloId)",
            new { sucursalId = sesion.Requerida(), texto, categoriaArticuloId, estado, limite, articuloId });

    public Task<IReadOnlyList<MotivoAjusteFila>> ListarMotivosAsync() =>
        db.QueryAsync<MotivoAjusteFila>("SELECT codigo, nombre FROM inv.fn_ajuste_motivos() ORDER BY orden");

    // ---------- INV-03 ----------

    public Task<IReadOnlyList<AjusteFila>> ListarAjustesAsync(DateTime? desde, DateTime? hasta, string? motivo, int limite,
        int? id = null) =>
        db.QueryAsync<AjusteFila>(
            "SELECT * FROM inv.fn_ajuste_listar(@sucursalId, @desde::date, @hasta::date, @motivo, @limite, @id)",
            new { sucursalId = sesion.Requerida(), desde, hasta, motivo, limite, id });

    public Task<IReadOnlyList<AjusteLineaFila>> ListarLineasAjusteAsync(int ajusteId) =>
        db.QueryAsync<AjusteLineaFila>("SELECT * FROM inv.fn_ajuste_lineas(@ajusteId)", new { ajusteId });

    public async Task<int> RegistrarAjusteAsync(AjusteCrearRequest r, int usuarioAccionId, string? ip)
    {
        var lineas = JsonSerializer.Serialize(r.Lineas.Select(l => new Dictionary<string, object?>
        {
            ["articulo_id"] = l.ArticuloId,
            ["cantidad"] = l.Cantidad
        }));
        return await db.QueryFirstOrDefaultAsync<int>(
            "SELECT inv.fn_ajuste_registrar(@sucursalId, @motivo, @observacion, @lineas::jsonb, @usuarioAccionId, @ip)",
            new { sucursalId = sesion.Requerida(), motivo = r.Motivo, observacion = r.Observacion, lineas, usuarioAccionId, ip });
    }

    public async Task<string> ImprimirAjusteAsync(int id, int usuarioAccionId, string? ip) =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT inv.fn_ajuste_imprimir(@sucursalId, @id, @usuarioAccionId, @ip)::text",
            new { sucursalId = sesion.Requerida(), id, usuarioAccionId, ip }))!;

    // ---------- INV-04 ----------

    public async Task<int> SaldoInicialKardexAsync(int articuloId, DateTime desde) =>
        await db.QueryFirstOrDefaultAsync<int>("SELECT inv.fn_kardex_saldo_inicial(@sucursalId, @articuloId, @desde::date)",
            new { sucursalId = sesion.Requerida(), articuloId, desde });

    public Task<IReadOnlyList<KardexFila>> ListarKardexAsync(int articuloId, DateTime desde, DateTime hasta, int limite) =>
        db.QueryAsync<KardexFila>("SELECT * FROM inv.fn_kardex(@sucursalId, @articuloId, @desde::date, @hasta::date, @limite)",
            new { sucursalId = sesion.Requerida(), articuloId, desde, hasta, limite });

    public async Task<string> ImprimirKardexAsync(int articuloId, DateTime desde, DateTime hasta, int usuarioAccionId, string? ip) =>
        (await db.QueryFirstOrDefaultAsync<string>(
            "SELECT inv.fn_kardex_imprimir(@sucursalId, @articuloId, @desde::date, @hasta::date, @usuarioAccionId, @ip)::text",
            new { sucursalId = sesion.Requerida(), articuloId, desde, hasta, usuarioAccionId, ip }))!;

    // ---------- INV-02 ----------

    public Task<IReadOnlyList<CompraFila>> ListarComprasAsync(DateTime? desde, DateTime? hasta, int? proveedorId, string? factura,
        string? estado, int limite, int? id = null) =>
        db.QueryAsync<CompraFila>(
            "SELECT * FROM inv.fn_compra_listar(@sucursalId, @desde::date, @hasta::date, @proveedorId, @factura, @estado, @limite, @id)",
            new { sucursalId = sesion.Requerida(), desde, hasta, proveedorId, factura, estado, limite, id });

    public Task<IReadOnlyList<CompraLineaFila>> ListarLineasCompraAsync(int compraId) =>
        db.QueryAsync<CompraLineaFila>("SELECT * FROM inv.fn_compra_lineas(@compraId)", new { compraId });

    public async Task<int> RegistrarCompraAsync(CompraCrearRequest r, int usuarioAccionId, string? ip)
    {
        var lineas = JsonSerializer.Serialize(r.Lineas.Select(l => new Dictionary<string, object?>
        {
            ["articulo_id"] = l.ArticuloId,
            ["cantidad"] = l.Cantidad,
            ["total"] = l.Total
        }));
        return await db.QueryFirstOrDefaultAsync<int>(
            "SELECT inv.fn_compra_registrar(@sucursalId, @proveedorId, @numeroFactura, @fecha::date, @lineas::jsonb, @usuarioAccionId, @ip)",
            new
            {
                sucursalId = sesion.Requerida(),
                proveedorId = r.ProveedorId,
                numeroFactura = r.NumeroFactura,
                fecha = r.Fecha!.Value.ToDateTime(TimeOnly.MinValue),
                lineas,
                usuarioAccionId,
                ip
            });
    }

    public Task AnularCompraAsync(int id, string motivo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT inv.fn_compra_anular(@sucursalId, @id, @motivo, @usuarioAccionId, @ip)",
            new { sucursalId = sesion.Requerida(), id, motivo, usuarioAccionId, ip });
}
