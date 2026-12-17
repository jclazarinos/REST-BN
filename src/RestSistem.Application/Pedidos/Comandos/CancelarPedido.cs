using Mediator;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Pedidos.Consultas;

namespace RestSistem.Application.Pedidos.Comandos;

/// <summary>CU-21: cancela el pedido y sus platos no entregados; la mesa queda libre (RN-69, en la entidad).</summary>
public sealed record CancelarPedidoCommand(Guid PedidoId, CancelarPedidoRequest Datos) : ICommand<PedidoDto>;

internal sealed class CancelarPedidoHandler(
    IPedidoRepositorio pedidos,
    IUnidadDeTrabajo unidad,
    ILecturaDb lectura,
    IUsuarioActual actual,
    TimeProvider reloj) : ICommandHandler<CancelarPedidoCommand, PedidoDto>
{
    public async ValueTask<PedidoDto> Handle(CancelarPedidoCommand command, CancellationToken ct)
    {
        var pedido = await pedidos.CargarVisibleAsync(command.PedidoId, ct);
        pedido.Cancelar(command.Datos.Motivo, reloj.GetUtcNow().UtcDateTime);

        await unidad.GuardarAsync(ct);
        return await PedidoLectura.ObtenerAsync(lectura, actual, pedido.Id, ct);
    }
}
