using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;

namespace Consultorio.Api.Repositories;

/// <summary>CFG-05 (Fase 9C): el cierre es general (sin sucursal); la base valida el orden, el mes y los bloqueos.</summary>
public interface ICierreMesRepository
{
    Task<string> EstadoAsync();
    Task<IReadOnlyList<CierreMesHistorialFila>> HistorialAsync(int limite);
    Task<string> FotoAsync(int historialId);
    Task<int> CerrarAsync(int anio, int mes, int usuarioAccionId, string? ip);
    Task<int> ReabrirAsync(int anio, int mes, string motivo, int usuarioAccionId, string? ip);
    /// <summary>yyyy-MM del último mes cerrado o null.</summary>
    Task<string?> UltimoCerradoAsync();
}

public sealed class CierreMesRepository(IDb db) : ICierreMesRepository
{
    public async Task<string> EstadoAsync() =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT cfg.fn_cierre_estado()::text"))!;

    public Task<IReadOnlyList<CierreMesHistorialFila>> HistorialAsync(int limite) =>
        db.QueryAsync<CierreMesHistorialFila>("SELECT * FROM cfg.fn_cierre_historial_listar(@limite)", new { limite });

    public async Task<string> FotoAsync(int historialId) =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT cfg.fn_cierre_foto(@historialId)::text", new { historialId }))!;

    public Task<int> CerrarAsync(int anio, int mes, int usuarioAccionId, string? ip) =>
        db.QueryFirstOrDefaultAsync<int>("SELECT cfg.fn_mes_cerrar(@anio, @mes, @usuarioAccionId, @ip)",
            new { anio, mes, usuarioAccionId, ip });

    public Task<int> ReabrirAsync(int anio, int mes, string motivo, int usuarioAccionId, string? ip) =>
        db.QueryFirstOrDefaultAsync<int>("SELECT cfg.fn_mes_reabrir(@anio, @mes, @motivo, @usuarioAccionId, @ip)",
            new { anio, mes, motivo, usuarioAccionId, ip });

    public Task<string?> UltimoCerradoAsync() =>
        db.QueryFirstOrDefaultAsync<string?>("SELECT to_char(cfg.fn_mes_ultimo_cerrado(), 'YYYY-MM')");
}
