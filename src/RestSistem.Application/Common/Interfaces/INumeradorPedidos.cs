namespace RestSistem.Application.Common.Interfaces;

/// <summary>
/// Entrega el siguiente número de pedido de un local en un día (RN-70: cada sede empieza en #1 cada día).
/// Es una interfaz porque la forma atómica de hacerlo es SQL propio de PostgreSQL: lo implementa Infrastructure.
/// </summary>
public interface INumeradorPedidos
{
    /// <summary>
    /// Atómico: dos llamadas simultáneas nunca reciben el mismo número. Se ejecuta en su propia sentencia,
    /// así que si el pedido falla después, ese número queda sin usar (un hueco). Es aceptable: es el número
    /// del pedido en el día, no un correlativo fiscal (los de comprobantes sí van en la misma transacción).
    /// </summary>
    Task<int> SiguienteAsync(Guid localId, DateOnly fecha, CancellationToken ct);
}
