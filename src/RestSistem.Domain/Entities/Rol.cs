using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// El "uniforme" del personal (Mesero, Cajero…). Es un DATO: los dueños crean roles
/// y eligen qué permisos lleva cada uno, sin tocar el código.
/// </summary>
public class Rol : Entidad
{
    public const int NombreMaxLength = 50;
    public const int DescripcionMaxLength = 200;

    public required string Nombre { get; set; }

    public string? Descripcion { get; set; }

    /// <summary>Rol base creado por el sistema: se puede editar, pero no borrar.</summary>
    public bool EsSistema { get; set; }

    public ICollection<RolPermiso> Permisos { get; } = new List<RolPermiso>();
}