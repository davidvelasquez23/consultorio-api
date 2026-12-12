using Consultorio.Api.Infrastructure;
using Npgsql;

namespace Consultorio.Tests.Infraestructura;

/// <summary>
/// Candado (Fase 10): las pruebas con base solo corren contra una base cuyo nombre termina en "_pruebas", y nunca
/// contra la de producción. La cadena sale solo de ConnectionStrings:Pruebas; la de la API
/// (ConnectionStrings:Consultorio) no se lee. Los motivos nunca incluyen la cadena.
/// </summary>
public static class CandadoPruebas
{
    public const string Cadena = "Pruebas";
    public const string Sufijo = "_pruebas";
    public const string BaseProduccion = "clinica_kw1m";

    /// <summary>Por qué no se puede usar esa cadena para las pruebas; null si se puede.</summary>
    public static string? Motivo(string? cadena)
    {
        if (string.IsNullOrWhiteSpace(cadena))
            return $"sin ConnectionStrings:{Cadena} en conexion.local.json";
        string? nombre;
        try
        {
            nombre = new NpgsqlConnectionStringBuilder(CadenaConexion.Normalizar(cadena)).Database;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or FormatException)
        {
            return $"ConnectionStrings:{Cadena} no tiene un formato válido";
        }
        if (string.Equals(nombre, BaseProduccion, StringComparison.OrdinalIgnoreCase))
            return $"ConnectionStrings:{Cadena} apunta a la base de producción";
        if (nombre is null || nombre.Length <= Sufijo.Length || !nombre.EndsWith(Sufijo, StringComparison.Ordinal))
            return $"la base de ConnectionStrings:{Cadena} no termina en {Sufijo}";
        return null;
    }
}
