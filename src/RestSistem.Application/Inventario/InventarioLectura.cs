using System.Linq.Expressions;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Inventario;

/// <summary>Lecturas que comparten las queries y los commands del inventario (RN-114).</summary>
internal static class InventarioLectura
{
    internal const string PropiedadVersion = "Version";

    internal static Guid LocalDeLaSesion(this IUsuarioActual actual) =>
        actual.LocalId ?? throw new AccesoDenegadoException("Elige un local para trabajar con su inventario.");

    /// <summary>CU-71: un insumo que la sede aún no usó tiene stock, mínimo y costo 0. Se avisa solo por DEBAJO del mínimo.</summary>
    internal static Expression<Func<Insumo, InsumoDto>> Insumo(Guid localId) => i => new InsumoDto(
        i.Id,
        i.Nombre,
        i.Unidad,
        i.Activo,
        i.Locales.Where(l => l.LocalId == localId).Select(l => l.Stock).FirstOrDefault(),
        i.Locales.Where(l => l.LocalId == localId).Select(l => l.StockMinimo).FirstOrDefault(),
        i.Locales.Where(l => l.LocalId == localId).Select(l => l.Costo).FirstOrDefault(),
        i.Locales.Any(l => l.LocalId == localId && l.Stock < l.StockMinimo),
        EF.Property<uint>(i, PropiedadVersion));

    internal static readonly Expression<Func<MovimientoInventario, MovimientoInventarioDto>> Movimiento = m =>
        new MovimientoInventarioDto(m.Id, m.InsumoId, m.Insumo.Nombre, m.Insumo.Unidad, m.Tipo, m.Cantidad, m.StockResultante,
            m.CostoUnitario, m.Motivo, m.Usuario.Nombre, m.CreadoEn);

    internal static async Task<InsumoDto> InsumoAsync(ILecturaDb db, Guid id, Guid localId, CancellationToken ct) =>
        await db.Insumos.Where(i => i.Id == id).Select(Insumo(localId)).FirstOrDefaultAsync(ct)
        ?? throw new NoEncontradoException("Insumo", id);

    internal static async Task<IReadOnlyList<MovimientoInventarioDto>> MovimientosAsync(
        ILecturaDb db, IEnumerable<MovimientoInventario> movimientos, CancellationToken ct)
    {
        var ids = movimientos.Select(m => m.Id).ToList();
        return await db.MovimientosInventario.Where(m => ids.Contains(m.Id))
            .OrderBy(m => m.Insumo.Nombre).Select(Movimiento).ToListAsync(ct);
    }

    internal static async Task<RecetaDto> RecetaAsync(ILecturaDb db, Guid productoId, CancellationToken ct)
    {
        var producto = await db.Productos.Where(p => p.Id == productoId)
            .Select(p => new { p.Nombre, Version = EF.Property<uint>(p, PropiedadVersion) })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Producto", productoId);
        var items = await db.RecetaItems.Where(r => r.ProductoId == productoId).OrderBy(r => r.Insumo.Nombre)
            .Select(r => new RecetaItemDto(r.InsumoId, r.Insumo.Nombre, r.Insumo.Unidad, r.Cantidad))
            .ToListAsync(ct);
        return new RecetaDto(productoId, producto.Nombre, items, producto.Version);
    }

    /// <summary>Todos existen (404) y, si se pide, están activos (422). Antes de bloquear nada.</summary>
    internal static async Task ExigirInsumosAsync(ILecturaDb db, IReadOnlyCollection<Guid> ids, bool activos, CancellationToken ct)
    {
        var encontrados = await db.Insumos.Where(i => ids.Contains(i.Id))
            .Select(i => new { i.Id, i.Nombre, i.Activo }).ToListAsync(ct);
        foreach (var id in ids.Where(id => encontrados.All(e => e.Id != id)))
        {
            throw new NoEncontradoException("Insumo", id);
        }

        if (activos && encontrados.FirstOrDefault(e => !e.Activo) is { } inactivo)
        {
            throw new ReglaNegocioException($"El insumo '{inactivo.Nombre}' está inactivo: actívalo antes de usarlo.");
        }
    }
}
