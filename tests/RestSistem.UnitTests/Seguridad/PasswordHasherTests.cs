using RestSistem.Infrastructure.Seguridad;

namespace RestSistem.UnitTests.Seguridad;

public sealed class PasswordHasherTests
{
    private readonly PasswordHasher _sut = new();

    [Fact]
    public void Verificar_password_correcta_devuelve_true()
    {
        var hash = _sut.Hash("Secreta123!");
        Assert.True(_sut.Verificar(hash, "Secreta123!"));
    }

    [Fact]
    public void Verificar_password_incorrecta_devuelve_false()
    {
        var hash = _sut.Hash("Secreta123!");
        Assert.False(_sut.Verificar(hash, "otra"));
    }

    [Fact]
    public void Hash_usa_salt_distinto_cada_vez()
    {
        Assert.NotEqual(_sut.Hash("Secreta123!"), _sut.Hash("Secreta123!"));
    }
}
