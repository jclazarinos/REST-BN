using Mediator;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Pedidos.Consultas;

namespace RestSistem.Application.Pedidos.Comandos;

/// <summary>CU-20: Abierto → PorCobrar. RN-68 (con platos) lo exige la entidad.</summary>
public sealed record PedirCuentaCommand(Guid PedidoId) : ICommand<PedidoDto>;

internal sealed class PedirCuentaHandler(
    IPedidoRepositorio pedidos,
    IUnidadDeTrabajo unidad,
    ILecturaDb lectura,
    IUsuarioActual actual) : ICommandHandler<PedirCuentaCommand, PedidoDto>
{
    public async ValueTask<PedidoDto> Handle(PedirCuentaCommand command, CancellationToken ct)
    {
        var pedido = await pedidos.CargarVisibleAsync(command.PedidoId, ct);
        pedido.PedirCuenta();

        await unidad.GuardarAsync(ct);
        return await PedidoLectura.ObtenerAsync(lectura, actual, pedido.Id, ct);
    }
}
