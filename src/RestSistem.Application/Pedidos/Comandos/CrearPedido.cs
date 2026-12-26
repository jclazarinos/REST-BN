using Mediator;

using RestSistem.Application.Caja;
using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Application.Pedidos.Consultas;
using RestSistem.Application.Pedidos.Eventos;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Pedidos.Comandos;

/// <summary>CU-17: abre un pedido de salón o para llevar, con o sin platos. RN-116: el Request sigue siendo el contrato.</summary>
public sealed record CrearPedidoCommand(CrearPedidoRequest Datos) : ICommand<PedidoDto>;

/// <summary>
/// Reparto del trabajo: el handler resuelve lo que necesita la BD o la sesión (local, mesa, carta, número del día);
/// la entidad Pedido custodia su propio ciclo (salón con mesa, solo Abierto admite platos, etc.).
/// </summary>
internal sealed class CrearPedidoHandler(
    IPedidoRepositorio pedidos,
    IUnidadDeTrabajo unidad,
    ILecturaDb lectura,
    IUsuarioActual actual,
    INumeradorPedidos numerador,
    ICandadoCaja candado,
    CajaAbierta caja,
    PlatosDelPedido platos,
    IPublisher eventos,
    TimeProvider reloj) : ICommandHandler<CrearPedidoCommand, PedidoDto>
{
    public async ValueTask<PedidoDto> Handle(CrearPedidoCommand command, CancellationToken ct)
    {
        var datos = command.Datos;
        var localId = PedidoConsultas.LocalDeLaSesion(actual);
        var tipo = datos.Tipo!.Value;

        // RN-72: un delivery nace junto con su entrega (dirección, contacto): tiene su propio caso de uso.
        if (tipo == TipoPedido.Delivery)
        {
            throw new ReglaNegocioException("Los pedidos de delivery se registran con su entrega (módulo Delivery).");
        }

        if (tipo == TipoPedido.Salon)
        {
            await ValidarMesaAsync(localId, datos.MesaId, ct);
        }

        var hoy = reloj.HoyEnLima();
        var ofertas = await platos.OfertasDisponiblesAsync(localId, datos.Detalles, hoy, ct);

        // RN-152: con el candado, la caja que se ve abierta sigue abierta cuando el pedido se confirma.
        var pedidoId = await candado.CompartidoAsync(localId, async () =>
        {
            var turnoId = await caja.ExigirAsync(localId, ct);

            // El número se pide al final, cuando todo lo validable ya se validó: así casi nunca se desperdicia uno.
            var numero = await numerador.SiguienteAsync(localId, hoy, ct);
            var pedido = Pedido.Abrir(localId, hoy, numero, tipo, datos.MesaId, actual.Id, datos.Observaciones, turnoId);
            var enviados = await platos.AgregarAsync(pedido, datos.Detalles, ofertas, ct);

            pedidos.Agregar(pedido); // RN-117
            await unidad.GuardarAsync(ct); // RN-118. Si otro mesero ganó la mesa en este instante: 409 (lo traduce AppDbContext)
            await eventos.Publish(PlatosEnviados.De(pedido, enviados, actual.Id), ct); // RN-160: misma transacción
            return pedido.Id;
        }, ct);
        return await PedidoLectura.ObtenerAsync(lectura, actual, pedidoId, ct);
    }

    /// <summary>RN-27 (salón con mesa); RN-65 y RN-64 en ReglasMesa (compartidas con CambiarMesa). Solo lee: ILecturaDb.</summary>
    private async Task ValidarMesaAsync(Guid localId, Guid? mesaId, CancellationToken ct)
    {
        if (mesaId is null)
        {
            throw new ReglaNegocioException("Un pedido de salón necesita una mesa.");
        }

        await ReglasMesa.ValidarDisponibleAsync(lectura, localId, mesaId.Value, ct);
    }
}
