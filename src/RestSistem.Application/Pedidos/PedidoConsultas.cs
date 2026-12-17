using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Application.Pedidos;

/// <summary>
/// Consultas de pedidos compartidas por Salón, Delivery y Caja, y por PedidoRepositorio (Infrastructure, RN-117): por eso
/// es pública. Así la regla de visibilidad y la carga del agregado se escriben una sola vez.
/// </summary>
public static class PedidoConsultas
{
    /// <summary>
    /// El agregado completo para MODIFICARLO (con tracking): platos, entrega, cuentas, sus ítems y sus pagos. Las reglas
    /// del pedido miran todo eso (RN-77, RN-84, RN-85); si una parte no viniera, la verían vacía y decidirían mal.
    /// Una sola consulta: multiplica filas (platos × cuentas × ítems × pagos), pero un pedido tiene pocas, y así no hace
    /// falta referenciar EF Relational (AsSplitQuery) desde Application.
    /// </summary>
    public static IQueryable<Pedido> ConAgregado(this IQueryable<Pedido> pedidos) =>
        pedidos
            .Include(p => p.Detalles)
            .Include(p => p.Entrega)
            .Include(p => p.Cuentas).ThenInclude(c => c.Items)
            .Include(p => p.Cuentas).ThenInclude(c => c.Pagos);

    /// <summary>
    /// RN-23 (solo el local de la sesión) y RN-32 (sin pedidos.ver_todos, solo los propios). Lo ajeno responde 404:
    /// ni siquiera se confirma que exista. "pedidos.crear O pedidos.ver_todos": una policy exige un solo permiso,
    /// así que la O se resuelve aquí.
    /// </summary>
    public static IQueryable<Pedido> Visibles(this IQueryable<Pedido> pedidos, IUsuarioActual actual)
    {
        var localId = LocalDeLaSesion(actual);

        var verTodos = actual.TienePermiso(Permisos.PedidosVerTodos);
        if (!verTodos && !actual.TienePermiso(Permisos.PedidosCrear))
        {
            throw new AccesoDenegadoException("Necesitas el permiso pedidos.crear o pedidos.ver_todos.");
        }

        pedidos = pedidos.Where(p => p.LocalId == localId);
        if (!verTodos)
        {
            var yo = actual.Id;
            pedidos = pedidos.Where(p => p.MeseroId == yo);
        }

        return pedidos;
    }

    public static Guid LocalDeLaSesion(IUsuarioActual actual) =>
        actual.LocalId ?? throw new AccesoDenegadoException("Elige un local para trabajar con sus pedidos.");
}
