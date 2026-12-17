using Mediator;

using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Application.Pedidos.Consultas;

/// <summary>CU-19 (ver uno): el pedido con sus platos, subtotal, descuento y total. El id viene de la ruta.</summary>
public sealed record ObtenerPedidoQuery(Guid Id) : IQuery<PedidoDto>;

/// <summary>RN-114: solo lee (ILecturaDb). RN-23 y RN-32 en PedidoLectura.</summary>
internal sealed class ObtenerPedidoHandler(ILecturaDb db, IUsuarioActual actual) : IQueryHandler<ObtenerPedidoQuery, PedidoDto>
{
    public async ValueTask<PedidoDto> Handle(ObtenerPedidoQuery query, CancellationToken ct) =>
        await PedidoLectura.ObtenerAsync(db, actual, query.Id, ct);
}
