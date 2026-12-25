namespace RestSistem.Application.Common.Interfaces;

/// <summary>
/// Ordena, por local, abrir pedidos y cerrar cajas (RN-152 y RN-154). Sin él, un pedido podría ver la caja abierta justo
/// antes de que se cierre, o dos cajas cerrarse a la vez viéndose abiertas entre sí: quedarían pedidos sin caja. El xmin
/// no lo evita, porque cada uno guarda filas distintas. La acción corre dentro de UNA transacción que se confirma al
/// terminar; si lanza, se deshace todo. Nunca llames a un servicio externo dentro.
/// </summary>
public interface ICandadoCaja
{
    /// <summary>Para abrir un pedido: varios a la vez no se esperan entre sí, pero sí a un cierre de caja en curso.</summary>
    Task<T> CompartidoAsync<T>(Guid localId, Func<Task<T>> accion, CancellationToken ct);

    /// <summary>Para cerrar una caja: espera a los pedidos que se están abriendo y a otros cierres del local.</summary>
    Task<T> ExclusivoAsync<T>(Guid localId, Func<Task<T>> accion, CancellationToken ct);
}
