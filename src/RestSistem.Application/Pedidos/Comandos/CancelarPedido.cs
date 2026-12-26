using Mediator;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Pedidos.Consultas;
using RestSistem.Application.Pedidos.Eventos;

namespace RestSistem.Application.Pedidos.Comandos;

/// <summary>CU-21: cancela el pedido y sus platos no entregados; la mesa queda libre (RN-69, en la entidad). Su comida es merma (RN-161).</summary>
public sealed record CancelarPedidoCommand(Guid PedidoId, CancelarPedidoRequest Datos) : ICommand<PedidoDto>;

internal sealed class CancelarPedidoHandler(
    IPedidoRepositorio pedidos,
    IUnidadDeTrabajo unidad,
    ILecturaDb lectura,
    IUsuarioActual actual,
    IPublisher eventos,
    TimeProvider reloj) : ICommandHandler<CancelarPedidoCommand, PedidoDto>
{
    public async ValueTask<PedidoDto> Handle(CancelarPedidoCommand command, CancellationToken ct)
    {
        var pedido = await pedidos.CargarVisibleAsync(command.PedidoId, ct);

        // Se miran antes de cancelar. También los entregados: se comieron, pero nadie los pagó, así que no son una venta.
        var servidos = pedido.Detalles.Where(d => !d.EstaCancelado).Select(d => d.Id).ToList();
        pedido.Cancelar(command.Datos.Motivo, reloj.GetUtcNow().UtcDateTime);

        await unidad.EnTransaccionAsync(async () =>
        {
            await unidad.GuardarAsync(ct);
            await eventos.Publish(
                new PlatosAnulados(pedido.LocalId, pedido.Numero, actual.Id, command.Datos.Motivo, Preparado: true, servidos), ct);
        }, ct);
        return await PedidoLectura.ObtenerAsync(lectura, actual, pedido.Id, ct);
    }
}
