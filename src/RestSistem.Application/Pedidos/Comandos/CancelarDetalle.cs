using Mediator;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Pedidos.Consultas;
using RestSistem.Domain.Entities;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Application.Pedidos.Comandos;

/// <summary>CU-42: quita o cancela un plato del pedido.</summary>
public sealed record CancelarDetalleCommand(Guid PedidoId, Guid DetalleId, CancelarDetalleRequest Datos) : ICommand<PedidoDto>;

/// <summary>
/// CU-42 y RN-71. El permiso depende del estado del plato, así que no cabe en una policy del controller:
/// Pendiente → basta pedidos.crear (el mesero corrige su pedido); EnPreparacion o Listo → pedidos.cancelar (403).
/// Lo demás (motivo si cocina ya empezó, entregado, ya cancelado, descuento) lo exige la entidad (422).
/// </summary>
internal sealed class CancelarDetalleHandler(
    IPedidoRepositorio pedidos,
    IUnidadDeTrabajo unidad,
    ILecturaDb lectura,
    IUsuarioActual actual) : ICommandHandler<CancelarDetalleCommand, PedidoDto>
{
    public async ValueTask<PedidoDto> Handle(CancelarDetalleCommand command, CancellationToken ct)
    {
        var pedido = await pedidos.CargarVisibleAsync(command.PedidoId, ct);
        var detalle = pedido.Detalles.FirstOrDefault(d => d.Id == command.DetalleId)
            ?? throw new NoEncontradoException("Plato del pedido", command.DetalleId);

        var permisoNecesario = detalle.EstadoCocina is EstadoCocina.EnPreparacion or EstadoCocina.Listo
            ? Permisos.PedidosCancelar
            : Permisos.PedidosCrear;

        // Quien puede cancelar platos en cocina también puede quitar uno pendiente.
        if (!actual.TienePermiso(permisoNecesario) && !actual.TienePermiso(Permisos.PedidosCancelar))
        {
            throw new AccesoDenegadoException(
                $"Para cancelar un plato {detalle.EstadoCocina} necesitas el permiso {permisoNecesario}.");
        }

        pedido.CancelarDetalle(command.DetalleId, command.Datos.Motivo);

        await unidad.GuardarAsync(ct);
        return await PedidoLectura.ObtenerAsync(lectura, actual, pedido.Id, ct);
    }
}
