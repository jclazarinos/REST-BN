using RestSistem.Domain.Common;
using RestSistem.Domain.Enums;

namespace RestSistem.Domain.Entities;

/// <summary>Persona del personal que inicia sesión en el sistema.</summary>
public class Usuario : Entidad
{
    public const int NombreMaxLength = 100;
    public const int EmailMaxLength = 150;

    public required string Nombre { get; set; }

    /// <summary>Siempre en minúsculas (ver <see cref="NormalizarEmail"/>). Único.</summary>
    public required string Email { get; set; }

    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>TEMPORAL: rol global antiguo. Se elimina en el bloque 3 (ver <see cref="RolLegacy"/>).</summary>
    public RolLegacy Rol { get; set; }

    /// <summary>Dueños del negocio: acceso total a todos los locales, sin pasar por permisos.</summary>
    public bool EsSuperAdmin { get; set; }

    public bool Activo { get; set; } = true;

    /// <summary>En qué locales trabaja y con qué rol en cada uno.</summary>
    public ICollection<UsuarioLocal> Locales { get; } = new List<UsuarioLocal>();

    public ICollection<RefreshToken> RefreshTokens { get; } = new List<RefreshToken>();

    public static string NormalizarEmail(string email) => email.Trim().ToLowerInvariant();
}