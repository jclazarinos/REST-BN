using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Infrastructure.Seguridad;

/// <summary>Nombres de claims del JWT (cortos: el token viaja en cada petición).</summary>
public static class ClaimsApp
{
    public const string Id = JwtRegisteredClaimNames.Sub;
    public const string Email = JwtRegisteredClaimNames.Email;
    public const string Nombre = JwtRegisteredClaimNames.Name;

    /// <summary>Id del local en el que trabaja esta sesión. Ausente si aún no eligió.</summary>
    public const string Local = "local";

    /// <summary>Un claim por permiso (en el JSON: un arreglo "perm": [...]).</summary>
    public const string Permiso = "perm";

    /// <summary>"true" solo para super admin: pasa cualquier política de permiso.</summary>
    public const string SuperAdmin = "sa";
}

internal sealed class TokenService(IOptions<JwtOptions> opciones, TimeProvider reloj) : ITokenService
{
    private readonly JwtOptions _jwt = opciones.Value;
    private readonly JsonWebTokenHandler _handler = new();

    public TimeSpan DuracionRefreshToken => TimeSpan.FromDays(_jwt.RefreshTokenDias);

    public TokenAcceso GenerarAccessToken(SesionUsuario sesion)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var expira = ahora.AddMinutes(_jwt.AccessTokenMinutos);

        List<Claim> claims =
        [
            new(ClaimsApp.Id, sesion.UsuarioId.ToString()),
            new(ClaimsApp.Email, sesion.Email),
            new(ClaimsApp.Nombre, sesion.Nombre),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
        ];

        if (sesion.EsSuperAdmin)
        {
            claims.Add(new Claim(ClaimsApp.SuperAdmin, "true"));
        }

        if (sesion.LocalId is { } localId)
        {
            claims.Add(new Claim(ClaimsApp.Local, localId.ToString()));
        }

        claims.AddRange(sesion.Permisos.Select(p => new Claim(ClaimsApp.Permiso, p)));

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _jwt.Issuer,
            Audience = _jwt.Audience,
            IssuedAt = ahora,
            NotBefore = ahora,
            Expires = expira,
            Subject = new ClaimsIdentity(claims),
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