using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;

namespace Consultorio.Api.Repositories;

public interface IUsuarioRepository
{
    Task<UsuarioLogin?> ObtenerParaLoginAsync(string nombreUsuario);
    Task RegistrarAccesoAsync(int usuarioId, string? direccionIp);
    Task<ResultadoIntentoFallido> RegistrarIntentoFallidoAsync(int usuarioId, int maxIntentos, int minutosBloqueo, string? direccionIp);
}

public sealed class UsuarioRepository(ISqlExecutor sql) : IUsuarioRepository
{
    public Task<UsuarioLogin?> ObtenerParaLoginAsync(string nombreUsuario) =>
        sql.QueryFirstOrDefaultAsync<UsuarioLogin>("seg.usp_Usuario_ObtenerParaLogin",
            new { NombreUsuario = nombreUsuario });

    public Task RegistrarAccesoAsync(int usuarioId, string? direccionIp) =>
        sql.ExecuteAsync("seg.usp_Usuario_RegistrarAcceso",
            new { UsuarioId = usuarioId, DireccionIp = direccionIp });

    public async Task<ResultadoIntentoFallido> RegistrarIntentoFallidoAsync(
        int usuarioId, int maxIntentos, int minutosBloqueo, string? direccionIp) =>
        await sql.QueryFirstOrDefaultAsync<ResultadoIntentoFallido>("seg.usp_Usuario_RegistrarIntentoFallido",
            new { UsuarioId = usuarioId, MaxIntentos = maxIntentos, MinutosBloqueo = minutosBloqueo, DireccionIp = direccionIp })
        ?? throw new InvalidOperationException("seg.usp_Usuario_RegistrarIntentoFallido no devolvió resultado.");
}
