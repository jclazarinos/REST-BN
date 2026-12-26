using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Delivery;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Pedidos;

/// <summary>
/// Lecturas de pedidos como IQueryable (se traducen a SQL): las usan las queries de Pedidos (PedidoLectura, ListarPedidos),
/// DeliveryService y PedidoPromocionService para devolver exactamente el mismo PedidoDto. El subtotal sigue RN-31 (solo
/// platos no cancelados), igual que Pedido.Subtotal().
/// </summary>
internal static class PedidoProyecciones
{
    /// <summary>
    /// Una consulta con los platos anidados. El subtotal se suma aquí con la misma regla que Pedido.Subtotal() (RN-31):
    /// solo platos no cancelados.
    /// </summary>
    internal static IQueryable<PedidoDto> Proyectar(IQueryable<Pedido> pedidos) =>
        pedidos.AsNoTracking().Select(p => new PedidoDto(
            p.Id,
            p.Fecha,
            p.Numero,
            p.Tipo,
            p.Estado,
            p.MesaId,
            p.Mesa != null ? p.Mesa.Numero : null,
            p.MeseroId,
            p.Mesero.Nombre,
            p.Observaciones,
            p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad * d.PrecioUnitario),
            p.Descuento,
            p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad * d.PrecioUnitario) - p.Descuento,
            p.CreadoEn,
            p.Detalles
                .OrderBy(d => d.CreadoEn).ThenBy(d => d.Id)
                .Select(d => new PedidoDetalleDto(d.Id, d.ProductoId, d.Producto.Nombre, d.Cantidad, d.PrecioUnitario,
                    d.Cantidad * d.PrecioUnitario, d.Nota, d.EstadoCocina, d.MotivoCancelacion,
                    d.Producto.RequiereCocina, d.CreadoEn))
                .ToList(),
            p.Entrega == null
                ? null
                : new EntregaDto(p.Entrega.Id, p.Entrega.Estado, p.Entrega.Direccion, p.Entrega.Referencia,
                    p.Entrega.NombreContacto, p.Entrega.TelefonoContacto, p.Entrega.Proveedor, p.Entrega.CostoEnvio,
                    p.Entrega.MotivoFallo, p.Entrega.DespachadoEn, p.Entrega.EntregadoEn),
            p.Cliente == null ? null : new ClientePedidoDto(p.Cliente.Id, p.Cliente.Nombres, p.Cliente.Tipo),
            p.Promocion == null
                ? null
                : new PromocionPedidoDto(p.Promocion.Id, p.Promocion.Nombre, p.PromocionTipo!.Value, p.PromocionValor!.Value,
                    p.PromocionPublico!.Value)));

    /// <summary>Fila del listado: sin los platos, pero con el mismo subtotal y total que Proyectar (RN-31).</summary>
    internal static IQueryable<PedidoResumenDto> Resumir(IQueryable<Pedido> pedidos) =>
        pedidos.AsNoTracking().Select(p => new PedidoResumenDto(
            p.Id,
            p.Fecha,
            p.Numero,
            p.Tipo,
            p.Estado,
            p.MesaId,
            p.Mesa != null ? p.Mesa.Numero : null,
            p.MeseroId,
            p.Mesero.Nombre,
            p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad),
            p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad * d.PrecioUnitario),
            p.Descuento,
            p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad * d.PrecioUnitario) - p.Descuento,
            p.CreadoEn));
}
