using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Inventario;

/// <summary>Cuántas unidades de un producto se vendieron.</summary>
public readonly record struct ProductoVendido(Guid ProductoId, int Cantidad);

/// <summary>
/// RN-156: la ÚNICA función que convierte platos vendidos en salidas de insumos. La usarán el envío a cocina (RN-160) y la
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
            .Select(r => new { r.ProductoId, r.InsumoId, r.Cantidad }).ToListAsync(ct);

        // Dos platos con papa son una sola salida de papa.
        var gasto = vendidos
            .Join(receta, v => v.ProductoId, r => r.ProductoId, (v, r) => (r.InsumoId, Cantidad: v.Cantidad * r.Cantidad))
            .GroupBy(x => x.InsumoId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Cantidad));

        return gasto.Count == 0
            ? []
            : await almacen.CambiarAsync(localId, gasto.Keys,
                existencias => gasto.Select(g => existencias[g.Key].Vender(g.Value, motivo, usuarioId)), ct);
    }
}
