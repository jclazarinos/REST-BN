using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// Una "llave" para una funcionalidad concreta. La tabla es un espejo de
/// <see cref="Seguridad.Permisos.Catalogo"/>: se sincroniza desde el código al arrancar,
/// porque cada permiso corresponde a una comprobación real en el código.
/// </summary>
public class Permiso : Entidad
{
    public const int CodigoMaxLength = 60;
    public const int ModuloMaxLength = 40;
    public const int DescripcionMaxLength = 200;

    public required string Codigo { get; set; }

    public required string Modulo { get; set; }

    public required string Descripcion { get; set; }
}