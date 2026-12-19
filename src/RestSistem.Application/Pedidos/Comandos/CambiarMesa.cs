using Mediator;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Pedidos.Consultas;

namespace RestSistem.Application.Pedidos.Comandos;

/// <summary>CU-61: lleva el pedido de Salón a otra mesa. RN-116: el Request sigue siendo el contrato.</summary>
public sealed record CambiarMesaCommand(Guid PedidoId, CambiarMesaRequest Datos) : ICommand<PedidoDto>;

/// <summary>
/// Primero la entidad (solo Salón, Abierto o PorCobrar: 422), después la mesa destino con la BD (ReglasMesa: RN-65 y
/// RN-64). La misma mesa no cambia nada ni se valida: el pedido ya la ocupa. Si dos pedidos van a la misma mesa a la
/// vez, el índice ux_pedidos_mesa_activa rechaza al segundo y AppDbContext lo traduce a 409.
/// </summary>
internal sealed class CambiarMesaHandler(
    IPedidoRepositorio pedidos,
    IUnidadDeTrabajo unidad,
    ILecturaDb lectura,
    IUsuarioActual actual) : ICommandHandler<CambiarMesaCommand, PedidoDto>
{
    public async ValueTask<PedidoDto> Handle(CambiarMesaCommand command, CancellationToken ct)
    {
        var mesaId = command.Datos.MesaId!.Value;
        var pedido = await pedidos.CargarVisibleAsync(command.PedidoId, ct); // RN-117 (RN-23/RN-32: 404)

        if (pedido.CambiarMesa(mesaId))
        {
            // Se valida antes de guardar: si falla, el cambio en memoria se descarta con el contexto de la petición.
            await ReglasMesa.ValidarDisponibleAsync(lectura, pedido.LocalId, mesaId, ct);
            await unidad.GuardarAsync(ct); // RN-118 (RN-73: 409)
        }

        return await PedidoLectura.ObtenerAsync(lectura, actual, pedido.Id, ct);
    }
}
