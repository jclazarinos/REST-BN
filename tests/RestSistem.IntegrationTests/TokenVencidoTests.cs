using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using RestSistem.Domain.Entities;
using RestSistem.Infrastructure.Seguridad;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// Vencimiento del access token: la API lo acepta hasta 30 s después de su exp (ClockSkew, por relojes desfasados) y
/// después responde 401. Surgió de una prueba en navegador real (2026-12-18) en la que un token pareció aceptarse 51 s
/// después de vencido. El token se arma aquí con la MISMA clave, emisor y audiencia que la API: lo único malo es la hora.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class TokenVencidoTests(ApiFactory api)
{
    private const string Ruta = "/api/auth/me";

    /// <summary>Access token del admin de desarrollo que venció hace <paramref name="vencidoHace"/>.</summary>
    private async Task<string> TokenDelAdminAsync(TimeSpan vencidoHace)
    {
        var jwt = api.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        var email = Usuario.NormalizarEmail(ApiFactory.AdminEmail);
        var admin = await api.ConDbAsync(db => db.Usuarios.Where(u => u.Email == email)
            .Select(u => new { u.Id, u.Email, u.Nombre }).SingleAsync());

        var expira = DateTime.UtcNow - vencidoHace;
        var emitido = expira.AddMinutes(-jwt.AccessTokenMinutos);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = emitido,
            NotBefore = emitido,
            Expires = expira,
            Subject = new ClaimsIdentity(
            [
                new Claim(ClaimsApp.Id, admin.Id.ToString()),
                new Claim(ClaimsApp.Email, admin.Email),
                new Claim(ClaimsApp.Nombre, admin.Nombre),
                new Claim(ClaimsApp.SuperAdmin, "true"),
            ]),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)), SecurityAlgorithms.HmacSha256),
        });
    }

    private async Task<HttpStatusCode> PedirConAsync(string token)
    {
        var cliente = api.CreateClient();
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (await cliente.GetAsync(Ruta)).StatusCode;
    }

    [Theory]
    [InlineData(31)]
    [InlineData(51)]   // el caso visto en el navegador
    [InlineData(300)]
    public async Task Token_vencido_hace_mas_de_30_s_responde_401(int segundos)
    {
        var token = await TokenDelAdminAsync(TimeSpan.FromSeconds(segundos));

        Assert.Equal(HttpStatusCode.Unauthorized, await PedirConAsync(token));
    }

    [Fact]
    public async Task Token_vencido_dentro_de_la_tolerancia_de_30_s_aun_vale()
    {
        // Control: el mismo token, vencido hace 10 s, todavía pasa. Si este fallara, el 401 de arriba no probaría
        // el vencimiento sino un token mal armado.
        var token = await TokenDelAdminAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(HttpStatusCode.OK, await PedirConAsync(token));
    }
}
