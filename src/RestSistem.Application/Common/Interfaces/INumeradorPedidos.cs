namespace RestSistem.Application.Common.Interfaces;

/// <summary>
/// Entrega el siguiente número de pedido de un local en un día (RN-70: cada sede empieza en #1 cada día).
/// Es una interfaz porque la forma atómica de hacerlo es SQL propio de PostgreSQL: lo implementa Infrastructure.
/// </summary>
public interface INumeradorPedidos
{
    /// <summary>
    /// Atómico: dos llamadas simultáneas nunca reciben el mismo número. Se llama dentro de la transacción que abre el
    /// pedido (ICandadoCaja, RN-152): si el pedido falla después, el número se deshace con ella.
    /// </summary>
    Task<int> SiguienteAsync(Guid localId, DateOnly fecha, CancellationToken ct);
}
