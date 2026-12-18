using Mediator;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Models;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Pedidos.Consultas;

/// <summary>
/// CU-19 (listar). Filtros opcionales del listado (?estado=Abierto&amp;mesaId=…&amp;fecha=2026-12-14&amp;pagina=1&amp;tamano=20).
/// Sin fecha no se asume "hoy": el cliente la manda si la quiere (así se pueden buscar pedidos de otros días).
/// Es a la vez el contrato del query string y la query de CQRS, igual que ListarCategoriasQuery.
/// </summary>
public sealed record ListarPedidosQuery : PaginacionQuery, IQuery<ResultadoPaginado<PedidoResumenDto>>
{
    public EstadoPedido? Estado { get; init; }

    public Guid? MesaId { get; init; }

    /// <summary>Fecha de Lima en que se abrió el pedido (la misma que acompaña al número del día).</summary>
    public DateOnly? Fecha { get; init; }
}

/// <summary>
/// RN-114: solo lee. Pedidos visibles para la sesión (RN-23: su local; RN-32: sin pedidos.ver_todos, solo los propios),
/// del más reciente al más antiguo. Filtra, ordena, cuenta y pagina en la BD.
/// </summary>
internal sealed class ListarPedidosHandler(ILecturaDb db, IUsuarioActual actual)
    : IQueryHandler<ListarPedidosQuery, ResultadoPaginado<PedidoResumenDto>>
{
    public async ValueTask<ResultadoPaginado<PedidoResumenDto>> Handle(ListarPedidosQuery query, CancellationToken ct)
    {
        var pedidos = db.Pedidos.Visibles(actual);

        if (query.Estado is { } estado)
        {
            pedidos = pedidos.Where(p => p.Estado == estado);
        }

        if (query.MesaId is { } mesaId)
        {
            pedidos = pedidos.Where(p => p.MesaId == mesaId);
        }

        if (query.Fecha is { } fecha)
        {
            pedidos = pedidos.Where(p => p.Fecha == fecha);
        }

        return await PedidoProyecciones.Resumir(pedidos.OrderByDescending(p => p.Fecha).ThenByDescending(p => p.Numero))
            .PaginarAsync(query, ct);
    }
}
