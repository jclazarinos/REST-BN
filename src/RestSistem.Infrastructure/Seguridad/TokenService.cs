using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Seguridad;

/// <summary>Nombres de claims del JWT (cortos, estándar JWT).</summary>
public static class ClaimsApp
{
    public const string Id = JwtRegisteredClaimNames.Sub;
    public const string Email = JwtRegisteredClaimNames.Email;
    public const string Nombre = JwtRegisteredClaimNames.Name;
    public const string Rol = "role";
}

internal sealed class TokenService(IOptions<JwtOptions> opciones, TimeProvider reloj) : ITokenService
{
    private readonly JwtOptions _jwt = opciones.Value;
    private readonly JsonWebTokenHandler _handler = new();

    public TimeSpan DuracionRefreshToken => TimeSpan.FromDays(_jwt.RefreshTokenDias);

    public TokenAcceso GenerarAccessToken(Usuario usuario)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var expira = ahora.AddMinutes(_jwt.AccessTokenMinutos);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _jwt.Issuer,
            Audience = _jwt.Audience,
            IssuedAt = ahora,
            NotBefore = ahora,
            Expires = expira,
            Subject = new ClaimsIdentity(
            [
                new Claim(ClaimsApp.Id, usuario.Id.ToString()),
                new Claim(ClaimsApp.Email, usuario.Email),
                new Claim(ClaimsApp.Nombre, usuario.Nombre),
                new Claim(ClaimsApp.Rol, usuario.Rol.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            ]),
            SigningCredentials = new SigningCredentials(ClaveDeFirma(_jwt.Key), SecurityAlgorithms.HmacSha256),
        };

        return new TokenAcceso(_handler.CreateToken(descriptor), expira);
    }

    public string GenerarRefreshToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));

    public string HashRefreshToken(string refreshToken) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken)));

    internal static SymmetricSecurityKey ClaveDeFirma(string key) => new(Encoding.UTF8.GetBytes(key));
}
