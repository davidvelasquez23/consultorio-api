using Consultorio.Api.Auth;

namespace Consultorio.Tests.Unitarias;

/// <summary>Regla: las contraseñas se guardan con BCrypt.</summary>
public sealed class ContrasenaHasherTests
{
    private readonly BCryptContrasenaHasher _hasher = new();

    [Fact]
    public void Hash_es_BCrypt_factor_12_y_verifica_solo_la_contrasena_correcta()
    {
        var hash = _hasher.Hash("Secreta123");

        Assert.Matches(@"^\$2[aby]\$12\$.{53}$", hash);
        Assert.DoesNotContain("Secreta123", hash);
        Assert.True(_hasher.Verificar("Secreta123", hash));
        Assert.False(_hasher.Verificar("secreta123", hash));
    }

    [Fact]
    public void Dos_hashes_de_la_misma_contrasena_son_distintos()
    {
        Assert.NotEqual(_hasher.Hash("Secreta123"), _hasher.Hash("Secreta123"));
    }

    [Fact]
    public void Hash_con_formato_invalido_no_verifica_ni_lanza()
    {
        Assert.False(_hasher.Verificar("Secreta123", "no-es-un-hash"));
    }
}
