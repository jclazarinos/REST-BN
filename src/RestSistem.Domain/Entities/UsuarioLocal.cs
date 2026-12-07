using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// En qué local trabaja un usuario y con qué rol. Clave compuesta (UsuarioId, LocalId):
/// un rol por local, pero roles distintos en locales distintos.
/// </summary>
public class UsuarioLocal : IAuditable
{
    public Guid UsuarioId { get; set; }
    public Usuario Usuario { get; set; } = null!;

    public Guid LocalId { get; set; }
    public Local Local { get; set; } = null!;

    public Guid RolId { get; set; }
    public Rol Rol { get; set; } = null!;

    public bool Activo { get; set; } = true;

    public DateTime CreadoEn { get; set; }
    public DateTime? ActualizadoEn { get; set; }
}