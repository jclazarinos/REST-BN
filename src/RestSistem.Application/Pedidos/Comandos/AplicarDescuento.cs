using Mediator;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Pedidos.Consultas;

namespace RestSistem.Application.Pedidos.Comandos;

/// <summary>CU-22: monto fijo en soles (0 lo quita). RN-67 (entre 0 y el subtotal) lo exige la entidad.</summary>
public sealed record AplicarDescuentoCommand(Guid PedidoId, AplicarDescuentoRequest Datos) : ICommand<PedidoDto>;

internal sealed class AplicarDescuentoHandler(
    IPedidoRepositorio pedidos,
    IUnidadDeTrabajo unidad,
    ILecturaDb lectura,
    IUsuarioActual actual) : ICommandHandler<AplicarDescuentoCommand, PedidoDto>
{
    public async ValueTask<PedidoDto> Handle(AplicarDescuentoCommand command, CancellationToken ct)
    {
        var pedido = await pedidos.CargarVisibleAsync(command.PedidoId, ct);
        pedido.AplicarDescuento(command.Datos.Monto!.Value);

        await unidad.GuardarAsync(ct);
        return await PedidoLectura.ObtenerAsync(lectura, actual, pedido.Id, ct);
    }
}
