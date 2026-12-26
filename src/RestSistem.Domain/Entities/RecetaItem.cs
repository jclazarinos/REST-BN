using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// Cuánto de un insumo lleva UNA unidad de un producto (200 g de carne en un lomo saltado). Lo que se vende tal como se
/// compra, como una gaseosa, es una receta de 1 unidad: así hay una sola forma de descontar (RN-156).
/// </summary>
public class RecetaItem : IAuditable
{
    public Guid ProductoId { get; set; }
    public Producto Producto { get; set; } = null!;

    public Guid InsumoId { get; set; }
    public Insumo Insumo { get; set; } = null!;

    public decimal Cantidad { get; set; }

    public DateTime CreadoEn { get; set; }

    public DateTime? ActualizadoEn { get; set; }
}
