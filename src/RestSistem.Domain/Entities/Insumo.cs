using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// Lo que se compra y se gasta: carne, papa, una gaseosa. Catálogo global, como <see cref="Producto"/>, para que una
/// receta sirva en todas las sedes. Cuánto hay en cada una está en <see cref="InsumoLocal"/>.
/// </summary>
public class Insumo : Entidad
{
    public const int NombreMaxLength = 100;

    public required string Nombre { get; set; }

    public UnidadInsumo Unidad { get; set; }

    /// <summary>Borrado lógico: un insumo con historia no se borra.</summary>
    public bool Activo { get; set; } = true;

    public ICollection<InsumoLocal> Locales { get; } = new List<InsumoLocal>();
}
