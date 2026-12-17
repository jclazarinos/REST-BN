using System.ComponentModel.DataAnnotations;

using RestSistem.Application.Usuarios;

namespace RestSistem.Application.Auth;

public sealed record LoginRequest
{
    [Required, EmailAddress]
    public required string Email { get; init; }

    [Required]
    public required string Password { get; init; }

    /// <summary>Opcional. Si trabajas en un solo local se elige solo; si son varios, puedes indicarlo aquí o después con cambiar-local.</summary>
    public Guid? LocalId { get; init; }
}

public sealed record RefreshRequest
{
    [Required]
    public required string RefreshToken { get; init; }
}

public sealed record CambiarLocalRequest
{
    [Required]
    public required string RefreshToken { get; init; }

    public required Guid LocalId { get; init; }
}

/// <summary>Un local en el que el usuario puede trabajar, con su rol ahí (null para super admin).</summary>
public sealed record LocalDisponibleDto(Guid Id, string Nombre, string? Rol);

public sealed record AuthResponse(
    string AccessToken,
    DateTime AccessTokenExpiraEn,
    string RefreshToken,
    DateTime RefreshTokenExpiraEn,
    UsuarioDto Usuario,
    bool EsSuperAdmin,
    LocalDisponibleDto? Local,
    IReadOnlyList<LocalDisponibleDto> LocalesDisponibles,
    IReadOnlyList<string> Permisos);