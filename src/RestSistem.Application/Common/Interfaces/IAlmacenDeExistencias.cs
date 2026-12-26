using RestSistem.Domain.Entities;

namespace RestSistem.Application.Common.Interfaces;

/// <summary>
/// RN-157: única puerta para cambiar stock. Entrega las existencias con su fila bloqueada, así dos comandas a la vez se
/// ordenan y restan las dos. No se usa la versión (xmin) de las fichas: respondería 409 al mozo en plena hora punta.
/// </summary>
public interface IAlmacenDeExistencias
{
    /// <summary>
    /// Bloquea (y crea en 0 si faltan) las existencias de esos insumos en el local, ejecuta la acción y guarda con sus
    /// movimientos, todo o nada. Si ya hay una transacción abierta se une a ella y no la confirma.
    /// </summary>
    Task<IReadOnlyList<MovimientoInventario>> CambiarAsync(
        Guid localId,
        IReadOnlyCollection<Guid> insumoIds,
        Func<IReadOnlyDictionary<Guid, InsumoLocal>, IEnumerable<MovimientoInventario?>> accion,
        CancellationToken ct);
}
