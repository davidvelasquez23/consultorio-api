using System.Text.Json;
using Consultorio.Api.Dtos;
using Consultorio.Api.Repositories;

namespace Consultorio.Api.Services;

public interface ICierreMesService
{
    Task<JsonElement> EstadoAsync();
    Task<ListadoConTope<CierreMesHistorialDto>> HistorialAsync();
    Task<JsonElement> FotoAsync(int historialId);
    Task<JsonElement> CerrarAsync(CierreMesRequest r, int usuarioAccionId, string? ip);
    Task<JsonElement> ReabrirAsync(ReaperturaMesRequest r, int usuarioAccionId, string? ip);
}

/// <summary>CFG-05 Cierre de mes (Fase 9C). Cerrar devuelve la foto guardada; reabrir, el estado nuevo.</summary>
public sealed class CierreMesService(ICierreMesRepository repositorio) : ICierreMesService
{
    public async Task<JsonElement> EstadoAsync() => Clinica.Documento(await repositorio.EstadoAsync());

    public async Task<ListadoConTope<CierreMesHistorialDto>> HistorialAsync()
    {
        const int limite = ListadoConTope<object>.LimitePorDefecto;
        var filas = await repositorio.HistorialAsync(limite);
        return ListadoConTope<CierreMesHistorialDto>.Crear(filas, f => f.TotalFilas, f => new CierreMesHistorialDto
        {
            CierreMesHistorialId = f.CierreMesHistorialId,
            Anio = f.Anio,
            Mes = f.Mes,
            Accion = f.Accion,
            Version = f.Version,
            Fecha = f.Fecha,
            Usuario = f.Usuario,
            Motivo = f.Motivo
        }, limite);
    }

    public async Task<JsonElement> FotoAsync(int historialId) => Clinica.Documento(await repositorio.FotoAsync(historialId));

    public async Task<JsonElement> CerrarAsync(CierreMesRequest r, int usuarioAccionId, string? ip)
    {
        var historialId = await repositorio.CerrarAsync(r.Anio, r.Mes, usuarioAccionId, ip);
        return await FotoAsync(historialId);
    }

    public async Task<JsonElement> ReabrirAsync(ReaperturaMesRequest r, int usuarioAccionId, string? ip)
    {
        await repositorio.ReabrirAsync(r.Anio, r.Mes, r.Motivo, usuarioAccionId, ip);
        return await EstadoAsync();
    }
}
