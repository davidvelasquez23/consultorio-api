using Consultorio.Api.Dtos;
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

    // Fase 8B
    Task<IReadOnlyList<OpcionFacDto>> CategoriasArticuloAsync();
    Task<IReadOnlyList<ArticuloRepFila>> BuscarArticulosAsync(string? texto, int limite);
    Task<string> ExistenciasAsync(int? sucursalId, int? categoriaArticuloId, string? texto, int limite);
    Task<string> MovimientosAsync(int? sucursalId, DateOnly? desde, DateOnly? hasta, string? tipo, int? articuloId, int limite);
    Task<string> ConsumoAsync(int? sucursalId, DateOnly? desde, DateOnly? hasta, string? agrupar, int limite);
    Task<string> ArticulosAsync(int? sucursalId, DateOnly? desde, DateOnly? hasta, int top);
    /// <summary>DSH-01 de la sucursal de la sesión; cada bloque sin permiso llega en null.</summary>
    Task<string> DashboardAsync(int usuarioId, BloquesDashboard bloques, bool soloMisCitas, int limiteCitas,
        int limiteExistencias);
    /// <summary>Día, semana y mes contra el mismo tramo del período anterior; cada indicador sin permiso llega en null.</summary>
    Task<string> IndicadoresAsync(int? sucursalId, IndicadoresDashboard indicadores);
    /// <summary>periodo: DIA, SEMANA o MES (51812).</summary>
    Task<string> GraficaPacientesAsync(int? sucursalId, string? periodo);
    /// <summary>Con <paramref name="gastos"/>, también los gastos y la utilidad (REP-03).</summary>
    Task<string> GraficaIngresosAsync(int? sucursalId, string? periodo, bool gastos);
}

/// <summary>Bloques de DSH-01 que el rol puede ver.</summary>
public sealed record BloquesDashboard(bool Citas, bool Existencias, bool Cai);

/// <summary>Indicadores del dashboard que el rol puede ver. Utilidad incluye los gastos.</summary>
public sealed record IndicadoresDashboard(bool Pacientes, bool Ingresos, bool Utilidad);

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

    // ---------- Fase 8B ----------

    public Task<IReadOnlyList<OpcionFacDto>> CategoriasArticuloAsync() =>
        db.QueryAsync<OpcionFacDto>(
            "SELECT categoria_articulo_id AS id, nombre FROM cat.categoria_articulo ORDER BY cfg.fn_texto_clave(nombre)");

    /// <summary>Artículos con control de inventario (activos o no), para el filtro de REP-08.</summary>
    public Task<IReadOnlyList<ArticuloRepFila>> BuscarArticulosAsync(string? texto, int limite) =>
        db.QueryAsync<ArticuloRepFila>(
            """
            SELECT a.articulo_id, a.codigo, a.nombre, a.presentacion, a.activo, count(*) OVER () AS total_filas
            FROM cat.articulo a
            WHERE a.controla_inventario
              AND cfg.fn_texto_contiene(coalesce(a.codigo, '') || ' ' || a.nombre || ' ' || coalesce(a.presentacion, ''), @texto)
            ORDER BY cfg.fn_texto_clave(a.nombre), a.articulo_id
            LIMIT @limite
            """, new { texto, limite });

    public async Task<string> ExistenciasAsync(int? sucursalId, int? categoriaArticuloId, string? texto, int limite) =>
        (await db.QueryFirstOrDefaultAsync<string>(
            "SELECT rep.fn_existencias_valorizadas(@sucursalId, @categoriaArticuloId, @texto, @limite)::text",
            new { sucursalId, categoriaArticuloId, texto, limite }))!;

    public async Task<string> MovimientosAsync(int? sucursalId, DateOnly? desde, DateOnly? hasta, string? tipo, int? articuloId,
        int limite) =>
        (await db.QueryFirstOrDefaultAsync<string>(
            "SELECT rep.fn_movimientos_inventario(@sucursalId, @desde::date, @hasta::date, @tipo, @articuloId, @limite)::text",
            new { sucursalId, desde = Dia(desde), hasta = Dia(hasta), tipo, articuloId, limite }))!;

    public async Task<string> ConsumoAsync(int? sucursalId, DateOnly? desde, DateOnly? hasta, string? agrupar, int limite) =>
        (await db.QueryFirstOrDefaultAsync<string>(
            "SELECT rep.fn_consumo_interno(@sucursalId, @desde::date, @hasta::date, @agrupar, @limite)::text",
            new { sucursalId, desde = Dia(desde), hasta = Dia(hasta), agrupar, limite }))!;

    public async Task<string> ArticulosAsync(int? sucursalId, DateOnly? desde, DateOnly? hasta, int top) =>
        (await db.QueryFirstOrDefaultAsync<string>(
            "SELECT rep.fn_articulos_mas_movidos(@sucursalId, @desde::date, @hasta::date, @top)::text",
            new { sucursalId, desde = Dia(desde), hasta = Dia(hasta), top }))!;

    public async Task<string> DashboardAsync(int usuarioId, BloquesDashboard bloques, bool soloMisCitas, int limiteCitas,
        int limiteExistencias) =>
        (await db.QueryFirstOrDefaultAsync<string>(
            """
            SELECT rep.fn_dashboard(@sucursalId, @usuarioId, false, @citas, @existencias, @cai, @soloMisCitas,
                                    @limiteCitas, @limiteExistencias)::text
            """,
            new
            {
                sucursalId = sesion.Requerida(), usuarioId, citas = bloques.Citas,
                existencias = bloques.Existencias, cai = bloques.Cai, soloMisCitas, limiteCitas, limiteExistencias
            }))!;

    public async Task<string> IndicadoresAsync(int? sucursalId, IndicadoresDashboard indicadores) =>
        (await db.QueryFirstOrDefaultAsync<string>(
            "SELECT rep.fn_dashboard_indicadores(@sucursalId, @pacientes, @ingresos, @utilidad)::text",
            new
            {
                sucursalId, pacientes = indicadores.Pacientes, ingresos = indicadores.Ingresos, utilidad = indicadores.Utilidad
            }))!;

    public async Task<string> GraficaPacientesAsync(int? sucursalId, string? periodo) =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT rep.fn_dashboard_pacientes(@sucursalId, @periodo)::text",
            new { sucursalId, periodo }))!;

    public async Task<string> GraficaIngresosAsync(int? sucursalId, string? periodo, bool gastos) =>
        (await db.QueryFirstOrDefaultAsync<string>("SELECT rep.fn_dashboard_ingresos(@sucursalId, @periodo, @gastos)::text",
            new { sucursalId, periodo, gastos }))!;
}

public sealed class ArticuloRepFila
{
    public int ArticuloId { get; init; }
    public string? Codigo { get; init; }
    public string Nombre { get; init; } = "";
    public string? Presentacion { get; init; }
    public bool Activo { get; init; }
    public long TotalFilas { get; init; }
}
