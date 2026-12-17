using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// Un producto ofrecido en una sede. Clave compuesta (ProductoId, LocalId): si no hay fila,
/// el producto no existe en esa sede.
/// </summary>
public class ProductoLocal : IAuditable
{
    public Guid ProductoId { get; set; }
    public Producto Producto { get; set; } = null!;

    public Guid LocalId { get; set; }
    public Local Local { get; set; } = null!;

    /// <summary>Precio en esta sede (IGV incluido). Puede diferir entre sedes.</summary>
    public decimal Precio { get; set; }

    /// <summary>Si se muestra en la carta de la sede. Lo deciden los dueños.</summary>
    public bool Visible { get; set; } = true;

    /// <summary>
    /// Día en que se marcó "agotado". Solo vale ese día: al siguiente vuelve a estar disponible
    /// sin que nadie lo reponga. Es la fecha local del restaurante (America/Lima), no UTC.
    /// </summary>
    public DateOnly? AgotadoEl { get; private set; }

    public DateTime CreadoEn { get; set; }
    public DateTime? ActualizadoEn { get; set; }

    public bool EstaAgotado(DateOnly hoy) => AgotadoEl == hoy;

    public void MarcarAgotado(DateOnly hoy) => AgotadoEl = hoy;

    public void Reponer() => AgotadoEl = null;
}
