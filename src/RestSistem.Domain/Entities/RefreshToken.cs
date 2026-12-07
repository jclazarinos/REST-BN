using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// Token de refresco. Solo se guarda el HASH (SHA-256), nunca el valor en claro:
/// si la BD se filtra, los tokens no sirven.
/// </summary>
public class RefreshToken : Entidad
{
    public Guid UsuarioId { get; set; }
    public Usuario Usuario { get; set; } = null!;

    /// <summary>Local elegido al iniciar sesión: el refresh lo conserva. Null si aún no eligió.</summary>
    public Guid? LocalId { get; set; }
    public Local? Local { get; set; }

    public required string TokenHash { get; set; }

    public DateTime ExpiraEn { get; set; }

    public DateTime? RevocadoEn { get; set; }

    public bool EstaActivo(DateTime ahoraUtc) => RevocadoEn is null && ahoraUtc < ExpiraEn;
}