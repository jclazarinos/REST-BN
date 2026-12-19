using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Reportes;

public interface IReporteService
{
    Task<ResumenVentasDto> VentasAsync(RangoFechasQuery query, CancellationToken ct);
    Task<IReadOnlyList<VentaProductoDto>> ProductosAsync(ReporteProductosQuery query, CancellationToken ct);
    Task<IReadOnlyList<VentaMeseroDto>> MeserosAsync(RangoFechasQuery query, CancellationToken ct);
}

/// <summary>
/// Reportes de solo lectura del local de la sesión (reportes.ver). Todo se agrega en la BD con consultas PLANAS
/// (un GROUP BY por tabla): los pedidos con su descuento, los platos con su importe bruto y los pagos con su método.
/// Después se combinan por clave en memoria (una fila por día, tipo o mesero). Así EF no tiene que traducir subconsultas
/// anidadas dentro de un GROUP BY, y las cuentas son las mismas en todos los reportes (RN-98).
/// </summary>
internal sealed class ReporteService(IAppDbContext db, IUsuarioActual actual, TimeProvider reloj) : IReporteService
{
    /// <summary>CU-35.</summary>
    public async Task<ResumenVentasDto> VentasAsync(RangoFechasQuery query, CancellationToken ct)
    {
        var (localId, desde, hasta) = Rango(query);
        var pedidos = Pagados(localId, desde, hasta);
        var platos = PlatosVendidos(localId, desde, hasta);

        // Por día: pedidos y descuentos de un lado, importe bruto del otro; se combinan por fecha.
        var pedidosPorDia = await pedidos.GroupBy(p => p.Fecha)
            .Select(g => new { g.Key, Pedidos = g.Count(), Descuento = g.Sum(p => p.Descuento) })
            .ToListAsync(ct);
        var brutoPorDia = await platos.GroupBy(d => d.Pedido.Fecha)
            .Select(g => new { g.Key, Bruto = g.Sum(d => d.Cantidad * d.PrecioUnitario) })
            .ToDictionaryAsync(x => x.Key, x => x.Bruto, ct);
        var porDia = pedidosPorDia
            .Select(x => new VentaPorDiaDto(x.Key, x.Pedidos, brutoPorDia.GetValueOrDefault(x.Key) - x.Descuento))
            .OrderBy(x => x.Fecha).ToList();

        var pedidosPorTipo = await pedidos.GroupBy(p => p.Tipo)
            .Select(g => new { g.Key, Pedidos = g.Count(), Descuento = g.Sum(p => p.Descuento) })
            .ToListAsync(ct);
        var brutoPorTipo = await platos.GroupBy(d => d.Pedido.Tipo)
            .Select(g => new { g.Key, Bruto = g.Sum(d => d.Cantidad * d.PrecioUnitario) })
            .ToDictionaryAsync(x => x.Key, x => x.Bruto, ct);
        var porTipo = pedidosPorTipo
            .Select(x => new VentaPorTipoDto(x.Key, x.Pedidos, brutoPorTipo.GetValueOrDefault(x.Key) - x.Descuento))
            .OrderByDescending(x => x.Total).ToList();

        // RN-98: los pagos de los pedidos PAGADOS del rango (no los del turno, que incluyen pagos parciales).
        var porMetodo = await (
                from pago in db.Pagos
                join cuenta in db.Cuentas on pago.CuentaId equals cuenta.Id
                where pago.AnuladoEn == null // RN-125: un pago anulado no es venta
                    && cuenta.Pedido.LocalId == localId && cuenta.Pedido.Estado == EstadoPedido.Pagado
                    && cuenta.Pedido.Fecha >= desde && cuenta.Pedido.Fecha <= hasta
                group pago by pago.Metodo into g
                select new VentaPorMetodoDto(g.Key, g.Count(), g.Sum(p => p.Monto)))
            .ToListAsync(ct);

        var cancelados = await db.Pedidos.CountAsync(p => p.LocalId == localId && p.Estado == EstadoPedido.Cancelado
            && p.Fecha >= desde && p.Fecha <= hasta, ct);

        var cantidad = pedidosPorDia.Sum(x => x.Pedidos);
        var bruto = brutoPorDia.Values.Sum();
        var descuentos = pedidosPorDia.Sum(x => x.Descuento);
        var total = bruto - descuentos;

        return new ResumenVentasDto(desde, hasta, total, cantidad, Promedio(total, cantidad), bruto, descuentos, cancelados,
            porDia, porTipo, porMetodo.OrderByDescending(x => x.Total).ToList());
    }

    /// <summary>CU-50 y RN-97: importe bruto por producto, del mayor al menor.</summary>
    public async Task<IReadOnlyList<VentaProductoDto>> ProductosAsync(ReporteProductosQuery query, CancellationToken ct)
    {
        var (localId, desde, hasta) = Rango(query);

        // Se ordena sobre un tipo anónimo y el DTO se arma al final: EF no traduce un ORDER BY sobre una propiedad
        // que solo existe como parámetro del constructor de un record.
        var filas = await PlatosVendidos(localId, desde, hasta)
            .GroupBy(d => new { d.ProductoId, d.Producto.Nombre })
            .Select(g => new
            {
                g.Key.ProductoId,
                g.Key.Nombre,
                Cantidad = g.Sum(d => d.Cantidad),
                Importe = g.Sum(d => d.Cantidad * d.PrecioUnitario),
            })
            .OrderByDescending(x => x.Importe).ThenBy(x => x.Nombre)
            .Take(query.Top)
            .ToListAsync(ct);

        return filas.Select(x => new VentaProductoDto(x.ProductoId, x.Nombre, x.Cantidad, x.Importe)).ToList();
    }

    /// <summary>CU-51: por quien abrió el pedido, de mayor a menor venta.</summary>
    public async Task<IReadOnlyList<VentaMeseroDto>> MeserosAsync(RangoFechasQuery query, CancellationToken ct)
    {
        var (localId, desde, hasta) = Rango(query);

        var pedidosPorMesero = await Pagados(localId, desde, hasta)
            .GroupBy(p => new { p.MeseroId, p.Mesero.Nombre })
            .Select(g => new { g.Key.MeseroId, g.Key.Nombre, Pedidos = g.Count(), Descuento = g.Sum(p => p.Descuento) })
            .ToListAsync(ct);
        var brutoPorMesero = await PlatosVendidos(localId, desde, hasta)
            .GroupBy(d => d.Pedido.MeseroId)
            .Select(g => new { g.Key, Bruto = g.Sum(d => d.Cantidad * d.PrecioUnitario) })
            .ToDictionaryAsync(x => x.Key, x => x.Bruto, ct);

        return pedidosPorMesero
            .Select(x =>
            {
                var total = brutoPorMesero.GetValueOrDefault(x.MeseroId) - x.Descuento;
                return new VentaMeseroDto(x.MeseroId, x.Nombre, x.Pedidos, total, Promedio(total, x.Pedidos));
            })
            .OrderByDescending(x => x.Total).ThenBy(x => x.Mesero)
            .ToList();
    }

    // ---------- Consultas base ----------

    /// <summary>RN-95: una venta es un pedido Pagado, por la fecha del pedido (el día de operación, RN-70).</summary>
    private IQueryable<Pedido> Pagados(Guid localId, DateOnly desde, DateOnly hasta) =>
        db.Pedidos.AsNoTracking().Where(p => p.LocalId == localId && p.Estado == EstadoPedido.Pagado
            && p.Fecha >= desde && p.Fecha <= hasta);

    /// <summary>RN-97: los platos no cancelados de esos pedidos (su importe es el bruto).</summary>
    private IQueryable<PedidoDetalle> PlatosVendidos(Guid localId, DateOnly desde, DateOnly hasta) =>
        db.PedidoDetalles.AsNoTracking().Where(d => d.EstadoCocina != EstadoCocina.Cancelado
            && d.Pedido.LocalId == localId && d.Pedido.Estado == EstadoPedido.Pagado
            && d.Pedido.Fecha >= desde && d.Pedido.Fecha <= hasta);

    /// <summary>RN-23 (local de la sesión) y RN-96 (sin fechas, hoy; con una sola, ese día).</summary>
    private (Guid LocalId, DateOnly Desde, DateOnly Hasta) Rango(RangoFechasQuery query)
    {
        var localId = actual.LocalId ?? throw new AccesoDenegadoException("Elige un local para ver sus reportes.");
        var hoy = reloj.HoyEnLima();
        var desde = query.Desde ?? query.Hasta ?? hoy;
        var hasta = query.Hasta ?? query.Desde ?? hoy;
        return (localId, desde, hasta);
    }

    private static decimal Promedio(decimal total, int pedidos) =>
        pedidos == 0 ? 0 : decimal.Round(total / pedidos, 2, MidpointRounding.AwayFromZero);
}
