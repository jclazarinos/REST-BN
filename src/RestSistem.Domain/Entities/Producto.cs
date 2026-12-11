using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// Plato o bebida del catálogo maestro (global). Que se ofrezca en una sede, a qué precio
/// y si está agotado se decide en <see cref="ProductoLocal"/>.
/// </summary>
public class Producto : Entidad
{
    public const int NombreMaxLength = 100;
    public const int DescripcionMaxLength = 500;

    public Guid CategoriaId { get; set; }
    public Categoria Categoria { get; set; } = null!;

    public required string Nombre { get; set; }

    public string? Descripcion { get; set; }

    /// <summary>Precio sugerido (IGV incluido): lo toma una sede al publicarlo sin precio propio.</summary>
    public decimal PrecioBase { get; set; }

    /// <summary>false para lo que no se prepara (bebidas embotelladas): no entra a la cola de cocina.</summary>
    public bool RequiereCocina { get; set; } = true;

    /// <summary>Borrado lógico: false lo retira de todas las sedes.</summary>
    public bool Activo { get; set; } = true;

    /// <summary>Sedes en las que se ofrece.</summary>
    public ICollection<ProductoLocal> Locales { get; } = new List<ProductoLocal>();
}
