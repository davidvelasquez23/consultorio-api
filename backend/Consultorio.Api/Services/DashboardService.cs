using System.Text.Json;
using System.Text.Json.Nodes;
using Consultorio.Api.Auth;
using Consultorio.Api.Repositories;

namespace Consultorio.Api.Services;

/// <summary>
/// DSH-01 (Fase 8B): bloques de la sucursal de la sesión, cada uno según su permiso (decisión del usuario):
/// ingresos con REP-01 · VER, citas del día con PAC-02 · VER, existencias bajo mínimo con INV-05 · VER y CAI con
/// FAC-01 · VER o CFG-02 · VER. Los bloques sin permiso llegan en null. El estado del CAI se calcula con
/// <see cref="EstadoCai"/>, la misma regla de CFG-02 y FAC-01.
/// </summary>
public interface IDashboardService
{
    Task<JsonElement> ObtenerAsync(int usuarioId, int rolId, bool soloMisCitas);
}

public sealed class DashboardService(IReportesRepository repositorio, IPermisoService permisos) : IDashboardService
{
    public const int LimiteCitas = 100;
    public const int LimiteExistencias = 10;

    public async Task<JsonElement> ObtenerAsync(int usuarioId, int rolId, bool soloMisCitas)
    {
        var bloques = new BloquesDashboard(
            Ingresos: await permisos.TieneAsync(rolId, "REP-01", Acciones.Ver),
            Citas: await permisos.TieneAsync(rolId, "PAC-02", Acciones.Ver),
            Existencias: await permisos.TieneAsync(rolId, "INV-05", Acciones.Ver),
            Cai: await permisos.TieneAsync(rolId, "FAC-01", Acciones.Ver) || await permisos.TieneAsync(rolId, "CFG-02", Acciones.Ver));

        var json = JsonNode.Parse(await repositorio.DashboardAsync(usuarioId, bloques, soloMisCitas, LimiteCitas,
            LimiteExistencias))!.AsObject();
        json["cai"] = Cai(json["cai"], DateOnly.Parse(json["hoy"]!.GetValue<string>()));

        using var doc = JsonDocument.Parse(json.ToJsonString());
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
