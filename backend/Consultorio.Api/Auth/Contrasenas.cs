using System.Security.Cryptography;

namespace Consultorio.Api.Auth;

/// <summary>
/// Política de contraseñas (especificación §4.1): 8 o más caracteres, con mayúscula, minúscula
/// y número. "Distinta de la actual" se verifica contra el hash en el servicio.
/// </summary>
public static class PoliticaContrasena
{
    public const int LongitudMinima = 8;
    public const int LongitudMaxima = 200;

    public static IReadOnlyList<string> Validar(string? contrasena)
    {
        var c = contrasena ?? "";
        var errores = new List<string>();
        if (c.Length < LongitudMinima) errores.Add($"Debe tener al menos {LongitudMinima} caracteres.");
        if (c.Length > LongitudMaxima) errores.Add($"No puede tener más de {LongitudMaxima} caracteres.");
        if (!c.Any(char.IsUpper)) errores.Add("Debe tener al menos una letra mayúscula.");
        if (!c.Any(char.IsLower)) errores.Add("Debe tener al menos una letra minúscula.");
        if (!c.Any(char.IsDigit)) errores.Add("Debe tener al menos un número.");
        return errores;
    }
}

/// <summary>Contraseña temporal del reseteo (F2-3): aleatoria y conforme a la política.</summary>
public static class GeneradorContrasena
{
    // Sin caracteres que se confunden al dictarla (0/O, 1/l/I).
    private const string Mayusculas = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Minusculas = "abcdefghijkmnopqrstuvwxyz";
    private const string Numeros = "23456789";

    public static string Generar(int longitud = 12)
    {
        const string todos = Mayusculas + Minusculas + Numeros;
        var c = new List<char>
        {
            Mayusculas[RandomNumberGenerator.GetInt32(Mayusculas.Length)],
            Minusculas[RandomNumberGenerator.GetInt32(Minusculas.Length)],
            Numeros[RandomNumberGenerator.GetInt32(Numeros.Length)]
        };
        while (c.Count < longitud) c.Add(todos[RandomNumberGenerator.GetInt32(todos.Length)]);

        // Mezcla (Fisher–Yates) para que los obligatorios no queden siempre al inicio
        for (var i = c.Count - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (c[i], c[j]) = (c[j], c[i]);
        }
        return new string(c.ToArray());
    }
}
