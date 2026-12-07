namespace Consultorio.Api.Infrastructure;

/// <summary>
/// conexion.local.json: archivo de la raíz del repositorio backend, ignorado por Git, que crea
/// y mantiene el usuario a partir de conexion.local.example.json. Solo lo leen la API en
/// desarrollo local y las pruebas. En Render no existe: la conexión viene de las variables
/// de entorno del servicio.
/// </summary>
public static class ConexionLocal
{
    public const string Archivo = "conexion.local.json";

    /// <summary>Busca el archivo subiendo desde el directorio actual y desde el de la aplicación.</summary>
    public static string? Buscar()
    {
        foreach (var inicio in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (var dir = new DirectoryInfo(inicio); dir is not null; dir = dir.Parent)
            {
                var ruta = Path.Combine(dir.FullName, Archivo);
                if (File.Exists(ruta)) return ruta;
            }

        return null;
    }
}
