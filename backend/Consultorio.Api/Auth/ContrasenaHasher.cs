namespace Consultorio.Api.Auth;

public interface IContrasenaHasher
{
    string Hash(string contrasena);
    bool Verificar(string contrasena, string hash);

    /// <summary>
    /// Hace una verificación contra un hash ficticio para que el tiempo de respuesta sea similar
    /// cuando el usuario no existe (evita descubrir usuarios por tiempo de respuesta).
    /// </summary>
    void VerificarFicticio(string contrasena);
}

public sealed class BCryptContrasenaHasher : IContrasenaHasher
{
    private const int FactorTrabajo = 12;
    private static readonly Lazy<string> HashFicticio =
        new(() => BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N"), FactorTrabajo));

    public string Hash(string contrasena) => BCrypt.Net.BCrypt.HashPassword(contrasena, FactorTrabajo);

    public bool Verificar(string contrasena, string hash)
    {
        try
        {
            return BCrypt.Net.BCrypt.Verify(contrasena, hash);
        }
        catch (BCrypt.Net.SaltParseException)
        {
            return false; // hash con formato inválido en la base
        }
    }

    public void VerificarFicticio(string contrasena) => BCrypt.Net.BCrypt.Verify(contrasena, HashFicticio.Value);
}
