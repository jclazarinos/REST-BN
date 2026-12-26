namespace RestSistem.Application.Common.Interfaces;

/// <summary>
/// RN-118: confirma en UNA transacción todo lo que cambió en la petición. Los commands que cargan con un repositorio
/// guardan aquí, de forma explícita (RN-115): el handler decide cuándo, porque hay flujos con dos guardados
/// (correlativo y SUNAT, RN-47 y RN-90). La implementa AppDbContext: toca la raíz del agregado, compara xmin y traduce
/// el choque a 409 (RN-73).
/// </summary>
public interface IUnidadDeTrabajo
{
    Task GuardarAsync(CancellationToken ct);

    /// <summary>
    /// RN-161: varios guardados que valen todos o ninguno (el pedido y el inventario que lo escucha). Si la acción lanza, se
    /// deshace todo. Nunca llames a un servicio externo dentro.
    /// </summary>
    Task EnTransaccionAsync(Func<Task> accion, CancellationToken ct);
}
