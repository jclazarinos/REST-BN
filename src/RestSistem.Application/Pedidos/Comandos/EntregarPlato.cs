using Mediator;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Pedidos.Consultas;

namespace RestSistem.Application.Pedidos.Comandos;

/// <summary>CU-43 y RN-33: el mesero entrega un plato Listo de un pedido que puede ver (RN-32).</summary>
public sealed record EntregarPlatoCommand(Guid PedidoId, Guid DetalleId) : ICommand<PedidoDto>;

internal sealed class EntregarPlatoHandler(
    IPedidoRepositorio pedidos,
    IUnidadDeTrabajo unidad,
    ILecturaDb lectura,
    IUsuarioActual actual,
    TimeProvider reloj) : ICommandHandler<EntregarPlatoCommand, PedidoDto>
{
    public async ValueTask<PedidoDto> Handle(EntregarPlatoCommand command, CancellationToken ct)
    {
        var pedido = await pedidos.CargarVisibleAsync(command.PedidoId, ct);
        if (pedido.Detalles.All(d => d.Id != command.DetalleId))
        {
            throw new NoEncontradoException("Plato del pedido", command.DetalleId);
        }

        pedido.EntregarPlato(command.DetalleId, reloj.GetUtcNow().UtcDateTime);

        await unidad.GuardarAsync(ct);
        return await PedidoLectura.ObtenerAsync(lectura, actual, pedido.Id, ct);
    }
}
