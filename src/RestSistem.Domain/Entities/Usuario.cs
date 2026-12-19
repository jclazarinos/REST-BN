using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>Persona del personal que inicia sesión en el sistema.</summary>
public class Usuario : Entidad
{
    public const int NombreMaxLength = 100;
    public const int EmailMaxLength = 150;

    /// <summary>RN-121: la misma regla al crear personal, cambiar la propia contraseña y restablecer la de otro.</summary>
    public const int PasswordMinLength = 8;

    public const int PasswordMaxLength = 100;

    public required string Nombre { get; set; }

    /// <summary>Siempre en minúsculas (ver <see cref="NormalizarEmail"/>). Único.</summary>
    public required string Email { get; set; }

    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>Dueños del negocio: acceso total a todos los locales, sin pasar por permisos.</summary>
    public bool EsSuperAdmin { get; set; }

    public bool Activo { get; set; } = true;

    /// <summary>En qué locales trabaja y con qué rol en cada uno.</summary>
    public ICollection<UsuarioLocal> Locales { get; } = new List<UsuarioLocal>();

    public ICollection<RefreshToken> RefreshTokens { get; } = new List<RefreshToken>();

    public static string NormalizarEmail(string email) => email.Trim().ToLowerInvariant();
}