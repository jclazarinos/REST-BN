using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

using RestSistem.Application.Common.Interfaces;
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

    private static SesionUsuario Sesion(bool superAdmin = false, Guid? local = null, params string[] permisos) =>
        new(Guid.CreateVersion7(), "ana@test.local", "Ana", superAdmin, local, permisos);

    private JsonWebToken Emitir(SesionUsuario sesion) => new(_sut.GenerarAccessToken(sesion).Token);

    [Fact]
    public void Token_de_personal_lleva_local_y_un_claim_por_permiso()
    {
        var local = Guid.CreateVersion7();
        var sesion = Sesion(local: local, permisos: ["cocina.ver", "pedidos.crear"]);

        var jwt = Emitir(sesion);

        Assert.Equal(sesion.UsuarioId.ToString(), jwt.Subject);
        Assert.Equal("ana@test.local", jwt.GetClaim(ClaimsApp.Email).Value);
        Assert.Equal(local.ToString(), jwt.GetClaim(ClaimsApp.Local).Value);
        Assert.Equal(["cocina.ver", "pedidos.crear"], jwt.Claims.Where(c => c.Type == ClaimsApp.Permiso).Select(c => c.Value).Order());
        Assert.False(jwt.TryGetClaim(ClaimsApp.SuperAdmin, out _));
    }

    [Fact]
    public void Token_ya_no_lleva_el_claim_role()
    {
        var jwt = Emitir(Sesion(local: Guid.CreateVersion7(), permisos: ["pedidos.crear"]));
        Assert.False(jwt.TryGetClaim("role", out _));
    }

    [Fact]
    public void Token_de_super_admin_lleva_sa_y_ningun_permiso()
    {
        var jwt = Emitir(Sesion(superAdmin: true));

        Assert.Equal("true", jwt.GetClaim(ClaimsApp.SuperAdmin).Value);
        Assert.DoesNotContain(jwt.Claims, c => c.Type == ClaimsApp.Permiso);
    }

    [Fact]
    public void Token_sin_local_no_lleva_claim_local()
    {
        var jwt = Emitir(Sesion());
        Assert.False(jwt.TryGetClaim(ClaimsApp.Local, out _));
    }

    [Fact]
    public void AccessToken_expira_segun_configuracion()
    {
        var acceso = _sut.GenerarAccessToken(Sesion());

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