using System.ComponentModel.DataAnnotations;

using RestSistem.Application.Usuarios;
using RestSistem.Domain.Entities;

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

/// <summary>CU-58: la propia contraseña. La actual se pide siempre, aunque haya sesión (un equipo compartido).</summary>
public sealed record CambiarPasswordRequest
{
    [Required]
    public required string Actual { get; init; }

    [Required, StringLength(Usuario.PasswordMaxLength, MinimumLength = Usuario.PasswordMinLength)]
    public required string Nueva { get; init; }
}

/// <summary>
/// Un local en el que el usuario puede trabajar, con su rol ahí (null para super admin).
/// DeliveryHabilitado (RN-135): el cliente sabe si ofrecer "Registrar delivery" (RN-35) sin exigir locales.gestionar. Es
/// informativo y se pone al día al renovar la sesión; quien decide sigue siendo el backend (422 al registrar).
/// ReservasHabilitadas, igual, para "Nueva reserva" (RN-56). PantallaCocina, para mostrar u ocultar Cocina (RN-162).
/// </summary>
public sealed record LocalDisponibleDto(
    Guid Id, string Nombre, string? Rol, bool DeliveryHabilitado, bool ReservasHabilitadas,
    bool PantallaCocina);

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