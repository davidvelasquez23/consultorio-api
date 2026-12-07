namespace Consultorio.Api.Services;

/// <summary>
/// Estado de un CAI para CFG-02 (y luego FAC-01 y el dashboard): vencido, agotado o con alerta
/// según CAI_ALERTA_DIAS y CAI_ALERTA_NUMEROS (F3-3). Función pura: "hoy" viene de la base.
/// </summary>
public static class EstadoCai
{
    public const string Activo = "ACTIVO";
    public const string PorVencer = "POR_VENCER";
    public const string PorAgotarse = "POR_AGOTARSE";
    public const string Vencido = "VENCIDO";
    public const string Agotado = "AGOTADO";
    public const string Inactivo = "INACTIVO";

    public sealed record Resultado(string Estado, int NumerosRestantes, int DiasRestantes, IReadOnlyList<string> Alertas);

    public static Resultado Calcular(bool activo, int numeroSiguiente, int rangoFinal, DateOnly fechaLimite,
        DateOnly hoy, int alertaDias, int alertaNumeros)
    {
        var restantes = Math.Max(0, rangoFinal - numeroSiguiente + 1);
        var dias = fechaLimite.DayNumber - hoy.DayNumber;

        if (!activo) return new(Inactivo, restantes, dias, []);
        if (restantes == 0) return new(Agotado, 0, dias, ["El rango del CAI está agotado: registre un CAI nuevo."]);
        if (dias < 0) return new(Vencido, restantes, dias, ["El CAI venció el " + fechaLimite.ToString("dd/MM/yyyy") + ": registre un CAI nuevo."]);

        var alertas = new List<string>();
        if (dias <= alertaDias)
            alertas.Add(dias == 0 ? "El CAI vence hoy." : $"El CAI vence en {dias} {(dias == 1 ? "día" : "días")}.");
        if (restantes <= alertaNumeros)
            alertas.Add($"Quedan {restantes} {(restantes == 1 ? "número" : "números")} en el rango del CAI.");

        var estado = restantes <= alertaNumeros ? PorAgotarse : dias <= alertaDias ? PorVencer : Activo;
        return new(estado, restantes, dias, alertas);
    }
}
