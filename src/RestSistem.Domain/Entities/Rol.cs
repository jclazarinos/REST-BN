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
    public const int CodigoMaxLength = 50;

    public required string Nombre { get; set; }

    public string? Descripcion { get; set; }

    /// <summary>Rol base creado por el sistema: se puede editar, pero no borrar.</summary>
    public bool EsSistema { get; set; }

    /// <summary>
    /// RN-112: identidad ESTABLE de un rol base ("cajero"), porque el nombre lo pueden cambiar los dueños. Solo la pone
    /// la semilla; la API no la edita. Null en los roles que crean los dueños.
    /// </summary>
    public string? Codigo { get; set; }

    public ICollection<RolPermiso> Permisos { get; } = new List<RolPermiso>();
}