namespace Consultorio.Api.Infrastructure;

/// <summary>
/// Carga el .env de la raíz del repositorio como variables de entorno, para que la API use
/// la misma configuración local que el MCP de Postgres (DATABASE_URL) sin duplicarla.
/// Busca el archivo subiendo desde el directorio actual y desde el de la aplicación.
/// No sobrescribe variables que ya existan en el entorno.
/// </summary>
public static class EnvLocal
{
    public static void Cargar()
    {
        var archivo = Buscar(Directory.GetCurrentDirectory()) ?? Buscar(AppContext.BaseDirectory);
        if (archivo is null) return;

        foreach (var linea in File.ReadAllLines(archivo))
        {
            var texto = linea.Trim();
            if (texto.Length == 0 || texto.StartsWith('#')) continue;

            var i = texto.IndexOf('=');
            if (i <= 0) continue;

            var clave = texto[..i].Trim();
            var valor = texto[(i + 1)..].Trim().Trim('"', '\'');
            if (Environment.GetEnvironmentVariable(clave) is null)
                Environment.SetEnvironmentVariable(clave, valor);
        }
    }

    private static string? Buscar(string desde)
    {
        for (var dir = new DirectoryInfo(desde); dir is not null; dir = dir.Parent)
        {
            var ruta = Path.Combine(dir.FullName, ".env");
            if (File.Exists(ruta)) return ruta;
        }
        return null;
    }
}
