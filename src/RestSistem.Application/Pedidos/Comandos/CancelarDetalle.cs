using Mediator;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Pedidos.Consultas;
using RestSistem.Application.Pedidos.Eventos;

namespace RestSistem.Application.Pedidos.Comandos;

/// <summary>CU-42 y RN-161: anula un plato enviado. El permiso (pedidos.anular_plato) lo exige el controller.</summary>
public sealed record CancelarDetalleCommand(Guid PedidoId, Guid DetalleId, CancelarDetalleRequest Datos) : ICommand<PedidoDto>;

/// <summary>
/// Todo plato de un pedido ya se envió: lo que el mozo aún no envía vive solo en su pantalla. Por eso no hay un caso
/// "todavía se puede quitar sin permiso" (cambia RN-71). Entregado, ya cancelado o con descuento de más: lo dice la entidad (422).
/// </summary>
internal sealed class CancelarDetalleHandler(
    IPedidoRepositorio pedidos,
    IUnidadDeTrabajo unidad,
    ILecturaDb lectura,
    IUsuarioActual actual,
    IPublisher eventos) : ICommandHandler<CancelarDetalleCommand, PedidoDto>
{
    public async ValueTask<PedidoDto> Handle(CancelarDetalleCommand command, CancellationToken ct)
    {
        var pedido = await pedidos.CargarVisibleAsync(command.PedidoId, ct);
        if (pedido.Detalles.All(d => d.Id != command.DetalleId))
        {
            throw new NoEncontradoException("Plato del pedido", command.DetalleId);
        }

        var (motivo, preparado) = (command.Datos.Motivo, command.Datos.Preparado!.Value);
        pedido.CancelarDetalle(command.DetalleId, motivo);

        // Primero el pedido: si otra persona anuló el mismo plato a la vez, su xmin responde 409 y el stock no se toca.
        await unidad.EnTransaccionAsync(async () =>
        {
            await unidad.GuardarAsync(ct);
            await eventos.Publish(
                new PlatosAnulados(pedido.LocalId, pedido.Numero, actual.Id, motivo, preparado, [command.DetalleId]), ct);
        }, ct);
        return await PedidoLectura.ObtenerAsync(lectura, actual, pedido.Id, ct);
    }
}
