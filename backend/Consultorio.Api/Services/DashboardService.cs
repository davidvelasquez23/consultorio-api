using System.Text.Json;
using System.Text.Json.Nodes;
using Consultorio.Api.Auth;
using Consultorio.Api.Repositories;

namespace Consultorio.Api.Services;

/// <summary>
/// DSH-01 (Fase 8B): bloques de la sucursal de la sesión, cada uno según su permiso (decisión del usuario): citas del día con PAC-02 · VER, existencias bajo mínimo con INV-05 · VER y CAI con
/// FAC-01 · VER o CFG-02 · VER. Los bloques sin permiso llegan en null. El estado del CAI se calcula con
/// <see cref="EstadoCai"/>, la misma regla de CFG-02 y FAC-01.
/// Los indicadores (pacientes con PAC-01 o CLI-05, ingresos con REP-01, gastos y utilidad con REP-03) y las gráficas
/// llevan el filtro de sucursal de los reportes; el permiso de cada gráfica lo exige su endpoint.
/// </summary>
public interface IDashboardService
{
    Task<JsonElement> ObtenerAsync(int usuarioId, int rolId, bool soloMisCitas);
    Task<JsonElement> IndicadoresAsync(int usuarioId, int rolId, FiltroSucursal f);
    Task<JsonElement> GraficaPacientesAsync(int usuarioId, FiltroSucursal f, string? periodo);
    Task<JsonElement> GraficaIngresosAsync(int usuarioId, FiltroSucursal f, string? periodo, bool gastos);
}

public sealed class DashboardService(IReportesRepository repositorio, IPermisoService permisos) : IDashboardService
{
    public const int LimiteCitas = 100;
    public const int LimiteExistencias = 10;

    public async Task<JsonElement> ObtenerAsync(int usuarioId, int rolId, bool soloMisCitas)
    {
        var bloques = new BloquesDashboard(
            Citas: await permisos.TieneAsync(rolId, "PAC-02", Acciones.Ver),
            Existencias: await permisos.TieneAsync(rolId, "INV-05", Acciones.Ver),
            Cai: await permisos.TieneAsync(rolId, "FAC-01", Acciones.Ver) || await permisos.TieneAsync(rolId, "CFG-02", Acciones.Ver));

        var json = JsonNode.Parse(await repositorio.DashboardAsync(usuarioId, bloques, soloMisCitas, LimiteCitas,
            LimiteExistencias))!.AsObject();
        json["cai"] = Cai(json["cai"], DateOnly.Parse(json["hoy"]!.GetValue<string>()));

        return Json(json.ToJsonString());
    }

    public async Task<JsonElement> IndicadoresAsync(int usuarioId, int rolId, FiltroSucursal f)
    {
        var indicadores = new IndicadoresDashboard(
            Pacientes: await permisos.TieneAsync(rolId, "PAC-01", Acciones.Ver) || await permisos.TieneAsync(rolId, "CLI-05", Acciones.Ver),
            Ingresos: await permisos.TieneAsync(rolId, "REP-01", Acciones.Ver),
            Utilidad: await permisos.TieneAsync(rolId, "REP-03", Acciones.Ver));
        var sucursal = await repositorio.ResolverSucursalAsync(usuarioId, f.SucursalId, f.Todas);
        return Json(await repositorio.IndicadoresAsync(sucursal, indicadores));
    }

    public async Task<JsonElement> GraficaPacientesAsync(int usuarioId, FiltroSucursal f, string? periodo)
    {
        var sucursal = await repositorio.ResolverSucursalAsync(usuarioId, f.SucursalId, f.Todas);
        return Json(await repositorio.GraficaPacientesAsync(sucursal, Codigo(periodo)));
    }

    public async Task<JsonElement> GraficaIngresosAsync(int usuarioId, FiltroSucursal f, string? periodo, bool gastos)
    {
        var sucursal = await repositorio.ResolverSucursalAsync(usuarioId, f.SucursalId, f.Todas);
        return Json(await repositorio.GraficaIngresosAsync(sucursal, Codigo(periodo), gastos));
    }

    private static string? Codigo(string? texto) => texto?.Trim().ToUpperInvariant();

    private static JsonElement Json(string texto)
    {
        using var doc = JsonDocument.Parse(texto);
        return doc.RootElement.Clone();
    }

    /// <summary>Estado y alertas del CAI de factura activo de la sucursal, o el aviso de que no hay.</summary>
    public static JsonNode? Cai(JsonNode? datos, DateOnly hoy)
    {
        if (datos is null) return null;
        var activo = datos["activo"];
        if (activo is null)
            return new JsonObject
            {
                ["tieneCai"] = false,
                ["estado"] = null,
                ["alertas"] = new JsonArray("La sucursal no tiene un CAI activo: no se pueden emitir facturas SAR.")
            };

        var fechaLimite = DateOnly.Parse(activo["fechaLimite"]!.GetValue<string>());
        var e = EstadoCai.Calcular(true, activo["numeroSiguiente"]!.GetValue<int>(), activo["rangoFinal"]!.GetValue<int>(),
            fechaLimite, hoy, datos["alertaDias"]!.GetValue<int>(), datos["alertaNumeros"]!.GetValue<int>());
        return new JsonObject
        {
            ["tieneCai"] = true,
            ["estado"] = e.Estado,
            ["proximoNumero"] = activo["proximoNumero"]!.GetValue<string>(),
            ["fechaLimite"] = fechaLimite.ToString("yyyy-MM-dd"),
            ["numerosRestantes"] = e.NumerosRestantes,
            ["diasRestantes"] = e.DiasRestantes,
            ["alertas"] = new JsonArray(e.Alertas.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray())
        };
    }
}
