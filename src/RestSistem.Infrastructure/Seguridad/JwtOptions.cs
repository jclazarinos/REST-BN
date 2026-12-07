using System.ComponentModel.DataAnnotations;

namespace RestSistem.Infrastructure.Seguridad;

/// <summary>Sección "Jwt" de la configuración. La app NO arranca si es inválida.</summary>
public sealed class JwtOptions
{
    public const string Seccion = "Jwt";

    [Required]
    public string Issuer { get; set; } = string.Empty;

    [Required]
    public string Audience { get; set; } = string.Empty;

    /// <summary>Clave HMAC-SHA256. Mínimo 32 caracteres. En producción: variable de entorno Jwt__Key.</summary>
    [Required, MinLength(32)]
    public string Key { get; set; } = string.Empty;

    [Range(1, 1440)]
    public int AccessTokenMinutos { get; set; } = 15;

    [Range(1, 90)]
    public int RefreshTokenDias { get; set; } = 7;
}
