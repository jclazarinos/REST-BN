namespace RestSistem.Application.Common.Interfaces;

/// <summary>Hash de contraseñas (implementado con PasswordHasher de ASP.NET Core Identity).</summary>
public interface IPasswordHasher
{
    string Hash(string password);
    bool Verificar(string hash, string password);
}

/// <summary>
/// Lo que viaja dentro del access token: quién es, en qué local está trabajando y qué puede hacer ahí.
/// Los permisos se calculan al iniciar sesión o refrescar; por eso un cambio de rol llega en el próximo refresh.
/// </summary>
public sealed record SesionUsuario(
    Guid UsuarioId,
    string Email,
    string Nombre,
    bool EsSuperAdmin,
    Guid? LocalId,
    IReadOnlyCollection<string> Permisos);

/// <summary>Emisión de tokens JWT y de refresco.</summary>
public interface ITokenService
{
    TokenAcceso GenerarAccessToken(SesionUsuario sesion);

    /// <summary>Valor aleatorio criptográficamente seguro (se entrega al cliente).</summary>
    string GenerarRefreshToken();

    /// <summary>SHA-256 del refresh token (lo que se guarda en BD).</summary>
    string HashRefreshToken(string refreshToken);

    TimeSpan DuracionRefreshToken { get; }
}

public sealed record TokenAcceso(string Token, DateTime ExpiraEn);