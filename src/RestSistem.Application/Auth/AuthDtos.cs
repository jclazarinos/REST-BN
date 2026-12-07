using System.ComponentModel.DataAnnotations;
using RestSistem.Application.Usuarios;

namespace RestSistem.Application.Auth;

public sealed record LoginRequest
{
    [Required, EmailAddress]
    public required string Email { get; init; }

    [Required]
    public required string Password { get; init; }
}

public sealed record RefreshRequest
{
    [Required]
    public required string RefreshToken { get; init; }
}

public sealed record AuthResponse(
    string AccessToken,
    DateTime AccessTokenExpiraEn,
    string RefreshToken,
    DateTime RefreshTokenExpiraEn,
    UsuarioDto Usuario);
