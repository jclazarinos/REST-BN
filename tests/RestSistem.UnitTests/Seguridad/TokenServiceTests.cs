using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using RestSistem.Domain.Entities;
using RestSistem.Domain.Enums;
using RestSistem.Infrastructure.Seguridad;

namespace RestSistem.UnitTests.Seguridad;

public sealed class TokenServiceTests
{
    private static readonly JwtOptions Opciones = new()
    {
        Issuer = "test-issuer",
        Audience = "test-audience",
        Key = "clave-de-tests-con-al-menos-32-caracteres!!",
        AccessTokenMinutos = 15,
        RefreshTokenDias = 7,
    };

    private readonly TokenService _sut = new(Options.Create(Opciones), TimeProvider.System);

    [Fact]
    public void AccessToken_incluye_id_email_y_rol()
    {
        var usuario = new Usuario { Nombre = "Ana", Email = "ana@test.local", Rol = RolLegacy.Cajero };

        var acceso = _sut.GenerarAccessToken(usuario);
        var jwt = new JsonWebToken(acceso.Token);

        Assert.Equal(usuario.Id.ToString(), jwt.Subject);
        Assert.Equal("ana@test.local", jwt.GetClaim(ClaimsApp.Email).Value);
        Assert.Equal("Cajero", jwt.GetClaim(ClaimsApp.Rol).Value);
        Assert.Equal("test-issuer", jwt.Issuer);
    }

    [Fact]
    public void AccessToken_expira_segun_configuracion()
    {
        var usuario = new Usuario { Nombre = "Ana", Email = "ana@test.local", Rol = RolLegacy.Mesero };

        var acceso = _sut.GenerarAccessToken(usuario);

        var minutos = (acceso.ExpiraEn - DateTime.UtcNow).TotalMinutes;
        Assert.InRange(minutos, 14, 15.1);
    }

    [Fact]
    public void RefreshToken_es_aleatorio()
    {
        Assert.NotEqual(_sut.GenerarRefreshToken(), _sut.GenerarRefreshToken());
    }

    [Fact]
    public void HashRefreshToken_es_determinista_y_no_revela_el_token()
    {
        var token = _sut.GenerarRefreshToken();

        var hash1 = _sut.HashRefreshToken(token);
        var hash2 = _sut.HashRefreshToken(token);

        Assert.Equal(hash1, hash2);
        Assert.Equal(64, hash1.Length);
        Assert.DoesNotContain(token, hash1);
    }
}
