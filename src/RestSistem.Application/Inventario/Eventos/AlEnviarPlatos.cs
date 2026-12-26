using Mediator;

using RestSistem.Application.Pedidos.Eventos;

namespace RestSistem.Application.Inventario.Eventos;

/// <summary>RN-160: el stock baja al enviar la comanda. Que falte stock no la frena (RN-157).</summary>
internal sealed class AlEnviarPlatos(DescontadorDeRecetas descontador) : INotificationHandler<PlatosEnviados>
{
    public async ValueTask Handle(PlatosEnviados evento, CancellationToken ct) =>
        await descontador.DescontarAsync(
            evento.LocalId,
            [.. evento.Platos.Select(p => new ProductoVendido(p.ProductoId, p.Cantidad, p.DetalleId))],
            $"Pedido #{evento.Numero}",
            evento.UsuarioId,
            ct);
}
