using RestSistem.Domain.Entities;

namespace RestSistem.Application.Common.Interfaces;

/// <summary>
/// RN-117: la única forma de obtener un Pedido para MODIFICARLO. Siempre lo trae completo (platos, entrega, cuentas,
/// ítems y pagos) y con tracking, así las reglas del agregado ven todas sus partes y RN-73 (xmin) lo protege.
/// Solo para el lado de escritura de CQRS: las queries leen con ILecturaDb (RN-114). Se guarda con IUnidadDeTrabajo.
/// </summary>
public interface IPedidoRepositorio
{
    /// <summary>
    /// El pedido visible para la sesión (RN-23: de su local; RN-32: sin pedidos.ver_todos, solo los propios).
    /// Ajeno o inexistente: NoEncontradoException (404). Sin local o sin pedidos.crear ni ver_todos: AccesoDenegadoException (403).
    /// </summary>
    Task<Pedido> CargarVisibleAsync(Guid id, CancellationToken ct);

    /// <summary>Un pedido nuevo (se inserta, con sus partes, en el próximo GuardarAsync).</summary>
    void Agregar(Pedido pedido);
}
