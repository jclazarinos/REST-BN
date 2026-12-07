using RestSistem.Domain.Entities;

namespace RestSistem.UnitTests.Dominio;

public sealed class RefreshTokenTests
{
    private static readonly DateTime Ahora = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Activo_si_no_expiro_ni_fue_revocado()
    {
        var token = new RefreshToken { TokenHash = "h", ExpiraEn = Ahora.AddMinutes(1) };
        Assert.True(token.EstaActivo(Ahora));
    }

    [Fact]
    public void Inactivo_si_expiro()
    {
        var token = new RefreshToken { TokenHash = "h", ExpiraEn = Ahora };
        Assert.False(token.EstaActivo(Ahora));
    }

    [Fact]
    public void Inactivo_si_fue_revocado()
    {
        var token = new RefreshToken { TokenHash = "h", ExpiraEn = Ahora.AddDays(1), RevocadoEn = Ahora };
        Assert.False(token.EstaActivo(Ahora));
    }
}
