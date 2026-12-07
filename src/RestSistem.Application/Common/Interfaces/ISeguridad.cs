using RestSistem.Domain.Entities;

namespace RestSistem.Application.Common.Interfaces;

/// <summary>Hash de contraseñas (implementado con PasswordHasher de ASP.NET Core Identity).</summary>
public interface IPasswordHasher
{
    string Hash(string password);
    bool Verificar(string hash, string password);
}

/// <summary>Emisión de tokens JWT y de refresco.</summary>
public interface ITokenService
{
    TokenAcceso GenerarAccessToken(Usuario usuario);

    /// <summary>Valor aleatorio criptográficamente seguro (se entrega al cliente).</summary>
    string GenerarRefreshToken();

    /// <summary>SHA-256 del refresh token (lo que se guarda en BD).</summary>
    string HashRefreshToken(string refreshToken);

    TimeSpan DuracionRefreshToken { get; }
}

public sealed record TokenAcceso(string Token, DateTime ExpiraEn);
