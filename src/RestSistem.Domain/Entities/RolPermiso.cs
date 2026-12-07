using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>Qué permisos lleva cada rol. Tabla puente con clave compuesta (RolId, PermisoId).</summary>
public class RolPermiso : IAuditable
{
    public Guid RolId { get; set; }
    public Rol Rol { get; set; } = null!;

    public Guid PermisoId { get; set; }
    public Permiso Permiso { get; set; } = null!;

    public DateTime CreadoEn { get; set; }
    public DateTime? ActualizadoEn { get; set; }
}