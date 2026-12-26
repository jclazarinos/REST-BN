using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Inventario;

/// <summary>Cuántas unidades de un producto se vendieron. PedidoDetalleId, si la venta es un plato de un pedido (RN-160).</summary>
public readonly record struct ProductoVendido(Guid ProductoId, int Cantidad, Guid? PedidoDetalleId = null);

/// <summary>
/// RN-156: la ÚNICA función que convierte platos vendidos en salidas de insumos. La usan el envío a cocina (RN-160) y, más adelante, la
/// importación de ventas de otro sistema. Un producto sin receta no descuenta nada.
/// </summary>
public sealed class DescontadorDeRecetas(ILecturaDb db, IAlmacenDeExistencias almacen)
{
    /// <summary>Si ya hay una transacción abierta, el descuento va en ella: se guarda con la venta o no se guarda.</summary>
    public async Task<IReadOnlyList<MovimientoInventario>> DescontarAsync(
        Guid localId, IReadOnlyCollection<ProductoVendido> vendidos, string motivo, Guid usuarioId, CancellationToken ct)
    {
        var productoIds = vendidos.Select(v => v.ProductoId).Distinct().ToList();
        var receta = await db.RecetaItems.Where(r => productoIds.Contains(r.ProductoId))
            .Select(r => new { r.ProductoId, Producto = r.Producto.Nombre, r.InsumoId, r.Cantidad }).ToListAsync(ct);

        // Dos platos con papa son una sola salida de papa. Los de un pedido van aparte y con su nombre: cada uno se puede
        // anular por su cuenta (RN-161).
        var gastos = vendidos
            .Join(receta, v => v.ProductoId, r => r.ProductoId, (v, r) => (
                r.InsumoId,
                v.PedidoDetalleId,
                Motivo: v.PedidoDetalleId is null ? motivo : $"{motivo}: {v.Cantidad} × {r.Producto}",
                Cantidad: v.Cantidad * r.Cantidad))
            .GroupBy(x => (x.InsumoId, x.PedidoDetalleId, x.Motivo))
            .Select(g => (g.Key.InsumoId, g.Key.PedidoDetalleId, g.Key.Motivo, Cantidad: g.Sum(x => x.Cantidad)))
            .ToList();

        return gastos.Count == 0
            ? []
            : await almacen.CambiarAsync(localId, [.. gastos.Select(g => g.InsumoId)],
                existencias => gastos.Select(g => existencias[g.InsumoId].Vender(g.Cantidad, g.Motivo, usuarioId, g.PedidoDetalleId)), ct);
    }
}
