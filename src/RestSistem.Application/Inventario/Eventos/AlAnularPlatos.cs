using Mediator;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Pedidos.Eventos;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Inventario.Eventos;

/// <summary>
/// RN-161: lo que gastaron los platos anulados vuelve al stock o, si ya estaban preparados, pasa de venta a merma. Se lee de
/// sus propios movimientos y no de la receta, que pudo cambiar. Un plato enviado antes de tener receta no devuelve nada.
/// </summary>
internal sealed class AlAnularPlatos(ILecturaDb db, IAlmacenDeExistencias almacen) : INotificationHandler<PlatosAnulados>
{
    public async ValueTask Handle(PlatosAnulados evento, CancellationToken ct)
    {
        // Venta (negativa) + Anulacion (positiva): lo que falta deshacer. Si ya se anuló, la suma da 0 y no vuelve dos veces.
        var gastos = await db.MovimientosInventario
            .Where(m => m.PedidoDetalleId != null && evento.DetalleIds.Contains(m.PedidoDetalleId.Value)
                && (m.Tipo == TipoMovimiento.Venta || m.Tipo == TipoMovimiento.Anulacion))
            .GroupBy(m => new { DetalleId = m.PedidoDetalleId!.Value, m.InsumoId })
            .Select(g => new { g.Key.DetalleId, g.Key.InsumoId, Cantidad = -g.Sum(m => m.Cantidad), Costo = g.Max(m => m.CostoUnitario) })
            .Where(g => g.Cantidad > 0)
            .ToListAsync(ct);
        if (gastos.Count == 0)
        {
            return;
        }

        var motivo = $"Pedido #{evento.Numero} anulado: {evento.Motivo.Trim()}";
        if (motivo.Length > MovimientoInventario.MotivoMaxLength)
        {
            motivo = motivo[..MovimientoInventario.MotivoMaxLength];
        }

        await almacen.CambiarAsync(evento.LocalId, [.. gastos.Select(g => g.InsumoId)],
            existencias => gastos.SelectMany(g => existencias[g.InsumoId].AnularVenta(
                g.Cantidad, g.Costo, evento.Preparado, motivo, evento.UsuarioId, g.DetalleId)), ct);
    }
}
