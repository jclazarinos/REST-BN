using Mediator;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Pedidos.Consultas;

namespace RestSistem.Application.Pedidos.Comandos;

/// <summary>CU-60: PorCobrar → Abierto. RN-123 (sin cuentas) lo exige la entidad.</summary>
public sealed record ReabrirPedidoCommand(Guid PedidoId) : ICommand<PedidoDto>;

internal sealed class ReabrirPedidoHandler(
    IPedidoRepositorio pedidos,
    IUnidadDeTrabajo unidad,
    ILecturaDb lectura,
    IUsuarioActual actual) : ICommandHandler<ReabrirPedidoCommand, PedidoDto>
{
    public async ValueTask<PedidoDto> Handle(ReabrirPedidoCommand command, CancellationToken ct)
    {
        var pedido = await pedidos.CargarVisibleAsync(command.PedidoId, ct); // RN-117: agregado completo (cuentas incluidas)
        pedido.Reabrir();

        await unidad.GuardarAsync(ct); // RN-118 (RN-73: si otro lo modificó a la vez, 409)
        return await PedidoLectura.ObtenerAsync(lectura, actual, pedido.Id, ct);
    }
}
