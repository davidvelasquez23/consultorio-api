using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;

namespace Consultorio.Api.Repositories;

public interface ISistemaRepository
{
    /// <summary>cfg.fn_ahora(): la hora de Honduras de la base, la única fuente de "hoy".</summary>
    Task<DateTime> ObtenerAhoraAsync();
    Task<ConsultorioPublico?> ObtenerConsultorioPublicoAsync();
}

public sealed class SistemaRepository(IDb db) : ISistemaRepository
{
    public async Task<DateTime> ObtenerAhoraAsync() =>
        await db.QueryFirstOrDefaultAsync<DateTime>("SELECT cfg.fn_ahora()");

    public Task<ConsultorioPublico?> ObtenerConsultorioPublicoAsync() =>
        db.QueryFirstOrDefaultAsync<ConsultorioPublico>("SELECT * FROM cfg.fn_consultorio_obtener_publico()");
}
