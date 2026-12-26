using Mediator;

using RestSistem.Domain.Entities;

namespace RestSistem.Application.Pedidos.Eventos;

public readonly record struct PlatoEnviado(Guid DetalleId, Guid ProductoId, int Cantidad);

/// <summary>
/// RN-160: se enviaron platos a cocina. Pedidos solo avisa y no sabe quién escucha (hoy, el inventario). Se publica DESPUÉS
/// de guardar el pedido y DENTRO de su transacción: si quien escucha falla, el pedido tampoco queda.
/// </summary>
public sealed record PlatosEnviados(Guid LocalId, int Numero, Guid UsuarioId, IReadOnlyList<PlatoEnviado> Platos) : INotification
{
    internal static PlatosEnviados De(Pedido pedido, IEnumerable<PedidoDetalle> platos, Guid usuarioId) =>
        new(pedido.LocalId, pedido.Numero, usuarioId, [.. platos.Select(d => new PlatoEnviado(d.Id, d.ProductoId, d.Cantidad))]);
}
