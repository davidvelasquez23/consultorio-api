using Consultorio.Api.Infrastructure;
using Consultorio.Api.Models;

namespace Consultorio.Api.Repositories;

/// <summary>CFG-01 a CFG-04. Toda escritura pasa por las funciones cfg.fn_* (reglas y bitácora en la base).</summary>
public interface IConfiguracionRepository
{
    // CFG-01
    Task<ConsultorioFila?> ObtenerConsultorioAsync();
    Task EditarConsultorioAsync(string nombre, string? direccion, string? telefonos, string? correo, string? rtn,
        string? leyendaFactura, string? leyendaRecibo, int usuarioAccionId, string? ip);
    Task GuardarLogoAsync(string tipo, byte[]? logo, string? tipoMime, int usuarioAccionId, string? ip);
    Task GuardarColoresAsync(string primario, string secundario, int usuarioAccionId, string? ip);
    Task RestaurarColoresAsync(int usuarioAccionId, string? ip);

    // CFG-02
    Task<IReadOnlyList<CaiFila>> ListarCaiAsync(int limite);
    Task<int> CrearCaiAsync(string cai, string establecimiento, string puntoEmision, string tipo, int rangoInicial,
        int rangoFinal, DateTime fechaLimite, int usuarioAccionId, string? ip);
    Task CorregirCaiAsync(int caiId, string cai, string establecimiento, string puntoEmision, string tipo,
        int rangoInicial, int rangoFinal, int numeroSiguiente, DateTime fechaLimite, int usuarioAccionId, string? ip);

    // CFG-03
    Task<IReadOnlyList<TipoDocumentoFila>> ListarTiposDocumentoAsync();
    Task EditarTipoDocumentoAsync(int tipoDocumentoId, string nombre, string? prefijo, int? numeroSiguiente,
        int usuarioAccionId, string? ip);

    // CFG-04
    Task<IReadOnlyList<ParametroFila>> ListarParametrosAsync();
    Task GuardarParametrosAsync(string parametrosJson, int usuarioAccionId, string? ip);
}

public sealed class ConfiguracionRepository(IDb db) : IConfiguracionRepository
{
    public Task<ConsultorioFila?> ObtenerConsultorioAsync() =>
        db.QueryFirstOrDefaultAsync<ConsultorioFila>("SELECT * FROM cfg.fn_consultorio_obtener()");

    public Task EditarConsultorioAsync(string nombre, string? direccion, string? telefonos, string? correo, string? rtn,
        string? leyendaFactura, string? leyendaRecibo, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync(
            """
            SELECT cfg.fn_consultorio_editar(@nombre, @direccion, @telefonos, @correo, @rtn,
                                             @leyendaFactura, @leyendaRecibo, @usuarioAccionId, @ip)
            """,
            new { nombre, direccion, telefonos, correo, rtn, leyendaFactura, leyendaRecibo, usuarioAccionId, ip });

    public Task GuardarLogoAsync(string tipo, byte[]? logo, string? tipoMime, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cfg.fn_consultorio_logo_guardar(@tipo, @logo, @tipoMime, @usuarioAccionId, @ip)",
            new { tipo, logo, tipoMime, usuarioAccionId, ip });

    public Task GuardarColoresAsync(string primario, string secundario, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cfg.fn_consultorio_colores_guardar(@primario, @secundario, @usuarioAccionId, @ip)",
            new { primario, secundario, usuarioAccionId, ip });

    public Task RestaurarColoresAsync(int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cfg.fn_consultorio_colores_restaurar(@usuarioAccionId, @ip)", new { usuarioAccionId, ip });

    public Task<IReadOnlyList<CaiFila>> ListarCaiAsync(int limite) =>
        db.QueryAsync<CaiFila>("SELECT * FROM cfg.fn_cai_listar(@limite)", new { limite });

    public async Task<int> CrearCaiAsync(string cai, string establecimiento, string puntoEmision, string tipo,
        int rangoInicial, int rangoFinal, DateTime fechaLimite, int usuarioAccionId, string? ip) =>
        await db.QueryFirstOrDefaultAsync<int>(
            """
            SELECT cfg.fn_cai_crear(@cai, @establecimiento, @puntoEmision, @tipo, @rangoInicial, @rangoFinal,
                                    @fechaLimite::date, @usuarioAccionId, @ip)
            """,
            new { cai, establecimiento, puntoEmision, tipo, rangoInicial, rangoFinal, fechaLimite, usuarioAccionId, ip });

    public Task CorregirCaiAsync(int caiId, string cai, string establecimiento, string puntoEmision, string tipo,
        int rangoInicial, int rangoFinal, int numeroSiguiente, DateTime fechaLimite, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync(
            """
            SELECT cfg.fn_cai_corregir(@caiId, @cai, @establecimiento, @puntoEmision, @tipo, @rangoInicial, @rangoFinal,
                                       @numeroSiguiente, @fechaLimite::date, @usuarioAccionId, @ip)
            """,
            new { caiId, cai, establecimiento, puntoEmision, tipo, rangoInicial, rangoFinal, numeroSiguiente, fechaLimite, usuarioAccionId, ip });

    public Task<IReadOnlyList<TipoDocumentoFila>> ListarTiposDocumentoAsync() =>
        db.QueryAsync<TipoDocumentoFila>("SELECT * FROM cfg.fn_tipo_documento_listar()");

    public Task EditarTipoDocumentoAsync(int tipoDocumentoId, string nombre, string? prefijo, int? numeroSiguiente,
        int usuarioAccionId, string? ip) =>
        db.ExecuteAsync(
            "SELECT cfg.fn_tipo_documento_editar(@tipoDocumentoId, @nombre, @prefijo, @numeroSiguiente, @usuarioAccionId, @ip)",
            new { tipoDocumentoId, nombre, prefijo, numeroSiguiente, usuarioAccionId, ip });

    public Task<IReadOnlyList<ParametroFila>> ListarParametrosAsync() =>
        db.QueryAsync<ParametroFila>("SELECT * FROM cfg.fn_parametro_listar()");

    public Task GuardarParametrosAsync(string parametrosJson, int usuarioAccionId, string? ip) =>
        db.ExecuteAsync("SELECT cfg.fn_parametros_guardar(@parametrosJson::jsonb, @usuarioAccionId, @ip)",
            new { parametrosJson, usuarioAccionId, ip });
}
