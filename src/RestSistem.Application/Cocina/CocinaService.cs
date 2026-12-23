using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Cocina;

public interface ICocinaService
{
    Task<IReadOnlyList<PlatoCocinaDto>> ListarAsync(ListarPlatosQuery query, CancellationToken ct);
    Task<PlatoCocinaDto> CambiarEstadoAsync(Guid detalleId, CambiarEstadoPlatoRequest request, CancellationToken ct);
}

/// <summary>
/// La cocina del local de la sesión (RN-23). No hay tabla propia: la cola es pedido_detalles filtrado por estado.
/// Leer va directo a los platos; cambiar un estado carga el pedido entero, porque el plato es parte de su agregado (RN-73).
/// </summary>
internal sealed class CocinaService(IAppDbContext db, IUsuarioActual actual, TimeProvider reloj) : ICocinaService
{
    /// <summary>CU-23: la cola o el pase, por orden de llegada. Sin paginar: son los platos vivos de un local.</summary>
    public async Task<IReadOnlyList<PlatoCocinaDto>> ListarAsync(ListarPlatosQuery query, CancellationToken ct)
    {
        var localId = LocalDeLaSesion();
        var platos = PorEstado(db.PedidoDetalles.AsNoTracking(), query.Estado)
            .Where(d => d.Pedido.LocalId == localId);

        return await Proyectar(platos.OrderBy(d => d.CreadoEn).ThenBy(d => d.Id)).ToListAsync(ct);
    }

    /// <summary>CU-24 y RN-33: la cocina empieza o termina un plato de su local.</summary>
    public async Task<PlatoCocinaDto> CambiarEstadoAsync(Guid detalleId, CambiarEstadoPlatoRequest request, CancellationToken ct)
    {
        var localId = LocalDeLaSesion();

        // Un plato de otro local "no existe" para esta cocina (404, como en pedidos).
        var pedidoId = await db.PedidoDetalles
            .Where(d => d.Id == detalleId && d.Pedido.LocalId == localId)
            .Select(d => (Guid?)d.PedidoId)
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Plato", detalleId);

        // RN-73: el cambio entra por la raíz, así choca con cualquier edición simultánea del mismo pedido (409).
        var pedido = await db.Pedidos.Include(p => p.Detalles).FirstAsync(p => p.Id == pedidoId, ct);
        pedido.CambiarEstadoPlato(detalleId, request.Estado!.Value, reloj.GetUtcNow().UtcDateTime);

        await db.SaveChangesAsync(ct);
        return await Proyectar(db.PedidoDetalles.AsNoTracking().Where(d => d.Id == detalleId)).FirstAsync(ct);
    }

    private Guid LocalDeLaSesion() =>
        actual.LocalId ?? throw new AccesoDenegadoException("Elige un local para trabajar con su cocina.");

    /// <summary>
    /// Cada rama compara con una CONSTANTE, no con un parámetro: así el SQL lleva el literal ('Pendiente', …)
    /// y PostgreSQL puede usar el índice parcial ix_pedido_detalles_en_curso, cuyo filtro también es de literales.
    /// Con "estados.Contains(d.EstadoCocina)" iría como parámetro (= ANY(@p)) y el planificador no siempre
    /// puede probar que la consulta cae dentro del índice.
    /// </summary>
    private static IQueryable<PedidoDetalle> PorEstado(IQueryable<PedidoDetalle> platos, EstadoCocina? estado) => estado switch
    {
        null => platos.Where(d => d.EstadoCocina == EstadoCocina.Pendiente || d.EstadoCocina == EstadoCocina.EnPreparacion),
        EstadoCocina.Pendiente => platos.Where(d => d.EstadoCocina == EstadoCocina.Pendiente),
        EstadoCocina.EnPreparacion => platos.Where(d => d.EstadoCocina == EstadoCocina.EnPreparacion),
        EstadoCocina.Listo => platos.Where(d => d.EstadoCocina == EstadoCocina.Listo),
        _ => throw new ArgumentOutOfRangeException(nameof(estado), estado, "La cocina solo lista platos en curso."),
    };

    private static IQueryable<PlatoCocinaDto> Proyectar(IQueryable<PedidoDetalle> platos) =>
        platos.Select(d => new PlatoCocinaDto(
            d.Id,
            d.PedidoId,
            d.Pedido.Numero,
            d.Pedido.Tipo,
            d.Pedido.Mesa != null ? d.Pedido.Mesa.Numero : null,
            d.Pedido.MeseroId,
            d.Pedido.Mesero.Nombre,
            d.ProductoId,
            d.Producto.Nombre,
            d.Cantidad,
            d.Nota,
            d.EstadoCocina,
            d.CreadoEn,
            d.IniciadoEn,
            d.ListoEn));
}
