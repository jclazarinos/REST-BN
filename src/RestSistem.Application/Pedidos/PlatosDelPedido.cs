using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Pedidos;

/// <summary>
/// Cómo entran platos a un pedido, compartido por Salón (CrearPedido y AgregarDetalles, en Pedidos/Comandos) y Delivery (DeliveryService): validar contra la
/// carta de hoy de la sede (RN-24) y agregarlos con el precio copiado de la sede (RN-28). Son dos pasos separados a
/// propósito: al crear un pedido se valida ANTES de pedir el número del día, para no gastarlo en un pedido inválido.
/// </summary>
internal sealed class PlatosDelPedido(IAppDbContext db, TimeProvider reloj)
{
    internal sealed record Oferta(Guid ProductoId, decimal Precio, bool RequiereCocina);

    /// <summary>
    /// RN-24: cada producto pedido debe estar en la carta de HOY de esta sede: publicado y visible, producto y categoría
    /// activos, y no agotado hoy. Es la misma regla que GET /api/carta. Si alguno falla, se rechaza todo y se nombran.
    /// </summary>
    internal async Task<Dictionary<Guid, Oferta>> OfertasDisponiblesAsync(
        Guid localId, IReadOnlyCollection<DetallePedidoRequest> lineas, DateOnly hoy, CancellationToken ct)
    {
        var ids = lineas.Select(l => l.ProductoId!.Value).Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var ofertas = await db.ProductoLocales.AsNoTracking()
            .Where(pl => pl.LocalId == localId && ids.Contains(pl.ProductoId)
                && pl.Visible && pl.Producto.Activo && pl.Producto.Categoria.Activa
                && pl.AgotadoEl != hoy) // EF traduce el != con nulos: "agotado_el <> hoy OR agotado_el IS NULL"
            .Select(pl => new Oferta(pl.ProductoId, pl.Precio, pl.Producto.RequiereCocina))
            .ToDictionaryAsync(o => o.ProductoId, ct);

        var faltan = ids.Where(id => !ofertas.ContainsKey(id)).ToList();
        if (faltan.Count > 0)
        {
            var nombres = await db.Productos.AsNoTracking()
                .Where(p => faltan.Contains(p.Id)).OrderBy(p => p.Nombre).Select(p => p.Nombre).ToListAsync(ct);
            var desconocidos = faltan.Count - nombres.Count;
            if (desconocidos > 0)
            {
                nombres.Add($"{desconocidos} producto(s) inexistente(s)");
            }

            throw new ReglaNegocioException($"No están disponibles hoy en este local: {string.Join(", ", nombres)}.");
        }

        return ofertas;
    }

    /// <summary>
    /// RN-28: el precio se copia de la sede en este momento; RN-66: la entidad decide si nace Listo; RN-162: sin pantalla de
    /// cocina, todos nacen Listo. Llámalo dentro de ICandadoCaja.CompartidoAsync: si no, un plato podría entrar a la cola
    /// justo cuando el local apaga su pantalla, y nadie lo sacaría de ahí. Devuelve los platos nuevos, para avisar que se
    /// enviaron (RN-160).
    /// </summary>
    internal async Task<IReadOnlyList<PedidoDetalle>> AgregarAsync(
        Pedido pedido, IEnumerable<DetallePedidoRequest> lineas, Dictionary<Guid, Oferta> ofertas, CancellationToken ct)
    {
        var hayPantalla = await db.Locales.AsNoTracking()
            .Where(l => l.Id == pedido.LocalId).Select(l => l.PantallaCocina).SingleAsync(ct);
        var ahora = reloj.GetUtcNow().UtcDateTime;

        List<PedidoDetalle> nuevos = [];
        foreach (var linea in lineas)
        {
            var oferta = ofertas[linea.ProductoId!.Value];
            nuevos.Add(pedido.AgregarDetalle(oferta.ProductoId, linea.Cantidad, oferta.Precio, linea.Nota,
                requiereCocina: hayPantalla && oferta.RequiereCocina, ahora));
        }

        return nuevos;
    }
}
