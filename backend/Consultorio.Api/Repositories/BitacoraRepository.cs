using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;

namespace Consultorio.Api.Repositories;

public interface IBitacoraRepository
{
    Task<long> RegistrarAsync(RegistroBitacora registro);
}

public sealed class BitacoraRepository(ISqlExecutor sql) : IBitacoraRepository
{
    public Task<long> RegistrarAsync(RegistroBitacora r) =>
        sql.QueryFirstOrDefaultAsync<long>("seg.usp_Bitacora_Registrar", new
        {
            r.UsuarioId,
            r.PantallaCodigo,
            r.Accion,
            r.Entidad,
            r.EntidadId,
            r.Detalle,
            r.DireccionIp
        });
}
