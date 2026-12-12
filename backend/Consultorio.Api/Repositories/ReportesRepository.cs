using Consultorio.Api.Infrastructure;

namespace Consultorio.Api.Repositories;

/// <summary>
/// Reportes (Fase 8): cada uno es una función rep.fn_* de solo lectura que devuelve su JSON completo. La sucursal del
/// reporte la decide rep.fn_sucursal_resolver (la de la sesión, otra del usuario o todas), nunca el cliente solo.
/// </summary>
public interface IReportesRepository
{
    /// <summary>La sucursal del reporte: null = todas. 51801/51802 (403) si el usuario no puede verla.</summary>
    Task<int?> ResolverSucursalAsync(int usuarioId, int? sucursalId, bool todas);
    Task<string> OpcionesAsync(int usuarioId);
    Task<string> EncabezadoAsync(int? sucursalId);
    Task<string> IngresosAsync(int? sucursalId, DateOnly? desde, DateOnly? hasta, string? tipo, string? agrupar);
    Task<string> EgresosAsync(int? sucursalId, DateOnly? desde, DateOnly? hasta, string? origen, int? categoriaGastoId,
        int? proveedorId, string? agrupar, int limite);
    Task<string> UtilidadAsync(int? sucursalId, DateOnly? desde, DateOnly? hasta);
    Task<string> ContadorAsync(int? sucursalId, int anio, int mes);
    Task<string> RecibosAsync(int? sucursalId, int anio, int mes);
    Task<string> HistorialAsync(int? sucursalId, int pacienteId, DateOnly? desde, DateOnly? hasta, int limite);
    Task<string> HistorialImprimirAsync(int? sucursalId, int pacienteId, DateOnly? desde, DateOnly? hasta, int usuarioAccionId,
        string? ip);
}

public sealed class ReportesRepository(IDb db, ISucursalSesion sesion) : IReportesRepository
{
    private static DateTime? Dia(DateOnly? d) => d?.ToDateTime(TimeOnly.MinValue);

    public Task<int?> ResolverSucursalAsync(int usuarioId, int? sucursalId, bool todas) =>
        db.QueryFirstOrDefaultAsync<int?>("SELECT rep.fn_sucursal_resolver(@usuarioId, @sesionId, @sucursalId, @todas)",
            new { usuarioId, sesionId = sesion.Requerida(), sucursalId, todas });

    public async Task<string> OpcionesAsync(int usuarioId) =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT rep.fn_opciones(@usuarioId, @sesionId)::text",
            new { usuarioId, sesionId = sesion.Requerida() }))!;

    public async Task<string> EncabezadoAsync(int? sucursalId) =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT rep.fn_encabezado(@sucursalId)::text", new { sucursalId }))!;

    public async Task<string> IngresosAsync(int? sucursalId, DateOnly? desde, DateOnly? hasta, string? tipo, string? agrupar) =>
        (await db.QueryFirstOrDefaultAsync<string>(
            "SELECT rep.fn_ingresos(@sucursalId, @desde::date, @hasta::date, @tipo, @agrupar)::text",
            new { sucursalId, desde = Dia(desde), hasta = Dia(hasta), tipo, agrupar }))!;

    public async Task<string> EgresosAsync(int? sucursalId, DateOnly? desde, DateOnly? hasta, string? origen, int? categoriaGastoId,
        int? proveedorId, string? agrupar, int limite) =>
        (await db.QueryFirstOrDefaultAsync<string>(
            """
            SELECT rep.fn_egresos(@sucursalId, @desde::date, @hasta::date, @origen, @categoriaGastoId, @proveedorId, @agrupar,
                                  @limite)::text
            """,
            new { sucursalId, desde = Dia(desde), hasta = Dia(hasta), origen, categoriaGastoId, proveedorId, agrupar, limite }))!;

    public async Task<string> UtilidadAsync(int? sucursalId, DateOnly? desde, DateOnly? hasta) =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT rep.fn_utilidad(@sucursalId, @desde::date, @hasta::date)::text",
            new { sucursalId, desde = Dia(desde), hasta = Dia(hasta) }))!;

    public async Task<string> ContadorAsync(int? sucursalId, int anio, int mes) =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT rep.fn_contador_sar(@sucursalId, @anio, @mes)::text",
            new { sucursalId, anio, mes }))!;

    public async Task<string> RecibosAsync(int? sucursalId, int anio, int mes) =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT rep.fn_recibos(@sucursalId, @anio, @mes)::text",
            new { sucursalId, anio, mes }))!;

    public async Task<string> HistorialAsync(int? sucursalId, int pacienteId, DateOnly? desde, DateOnly? hasta, int limite) =>
        (await db.QueryFirstOrDefaultAsync<string>(
            "SELECT rep.fn_historial_financiero(@sucursalId, @pacienteId, @desde::date, @hasta::date, @limite)::text",
            new { sucursalId, pacienteId, desde = Dia(desde), hasta = Dia(hasta), limite }))!;

    public async Task<string> HistorialImprimirAsync(int? sucursalId, int pacienteId, DateOnly? desde, DateOnly? hasta,
        int usuarioAccionId, string? ip) =>
        (await db.QueryFirstOrDefaultAsync<string>(
            """
            SELECT rep.fn_historial_financiero_imprimir(@sucursalId, @pacienteId, @desde::date, @hasta::date, @usuarioAccionId,
                                                        @ip)::text
            """,
            new { sucursalId, pacienteId, desde = Dia(desde), hasta = Dia(hasta), usuarioAccionId, ip }))!;
}
