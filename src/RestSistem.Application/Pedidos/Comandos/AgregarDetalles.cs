using Mediator;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Application.Pedidos.Consultas;
using RestSistem.Application.Pedidos.Eventos;

namespace RestSistem.Application.Pedidos.Comandos;

/// <summary>CU-18: agrega platos a un pedido que sigue Abierto (RN-29, lo exige la entidad).</summary>
public sealed record AgregarDetallesCommand(Guid PedidoId, AgregarDetallesRequest Datos) : ICommand<PedidoDto>;

internal sealed class AgregarDetallesHandler(
    IPedidoRepositorio pedidos,
    IUnidadDeTrabajo unidad,
    ILecturaDb lectura,
    IUsuarioActual actual,
    ICandadoCaja candado,
    PlatosDelPedido platos,
    IPublisher eventos,
    TimeProvider reloj) : ICommandHandler<AgregarDetallesCommand, PedidoDto>
{
    public async ValueTask<PedidoDto> Handle(AgregarDetallesCommand command, CancellationToken ct)
    {
        var pedido = await pedidos.CargarVisibleAsync(command.PedidoId, ct); // RN-117: agregado completo

        var ofertas = await platos.OfertasDisponiblesAsync(pedido.LocalId, command.Datos.Detalles, reloj.HoyEnLima(), ct);

        // El candado del local abre la transacción (RN-160) y ordena el envío con apagar la pantalla de cocina (RN-162).
        await candado.CompartidoAsync(pedido.LocalId, async () =>
        {
            var enviados = await platos.AgregarAsync(pedido, command.Datos.Detalles, ofertas, ct);
            await unidad.GuardarAsync(ct); // RN-118 (RN-73: si otro lo modificó a la vez, 409)
            await eventos.Publish(PlatosEnviados.De(pedido, enviados, actual.Id), ct);
            return pedido.Id;
        }, ct);
        return await PedidoLectura.ObtenerAsync(lectura, actual, pedido.Id, ct);
    }
}
