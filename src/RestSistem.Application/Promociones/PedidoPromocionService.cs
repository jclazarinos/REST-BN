using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Application.Pedidos;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Promociones;

public interface IPedidoPromocionService
{
    Task<PedidoDto> AsignarClienteAsync(Guid pedidoId, AsignarClienteRequest request, CancellationToken ct);
    Task<IReadOnlyList<PromocionAplicableDto>> ListarAplicablesAsync(Guid pedidoId, CancellationToken ct);
    Task<PedidoDto> AplicarAsync(Guid pedidoId, AplicarPromocionRequest request, CancellationToken ct);
    Task<PedidoDto> QuitarAsync(Guid pedidoId, CancellationToken ct);
}

/// <summary>
/// CU-53 y CU-54: el cliente y la promoción de un pedido. Como cobrar, es trabajo de la caja de todo el local (no solo
/// de los pedidos propios): RN-23 filtra por el local de la sesión; lo de otro local responde 404. Las reglas (RN-55,
/// RN-85, RN-104 a RN-106) las aplica Pedido; aquí, lo que necesita la BD: el cliente, su tipo y la promoción.
/// </summary>
internal sealed class PedidoPromocionService(IAppDbContext db, IUsuarioActual actual, TimeProvider reloj) : IPedidoPromocionService
{
    public async Task<PedidoDto> AsignarClienteAsync(Guid pedidoId, AsignarClienteRequest request, CancellationToken ct)
    {
        var pedido = await CargarAsync(pedidoId, ct);

        if (request.ClienteId is { } clienteId)
        {
            var cliente = await db.Clientes.AsNoTracking()
                .Where(c => c.Id == clienteId)
                .Select(c => new { c.Tipo, c.AnonimizadoEn })
                .FirstOrDefaultAsync(ct)
                ?? throw new NoEncontradoException("Cliente", clienteId);

            if (cliente.AnonimizadoEn is not null)
            {
                throw new ReglaNegocioException("El cliente fue anonimizado: no se puede asociar a un pedido.");
            }

            pedido.AsignarCliente(clienteId, cliente.Tipo);
        }
        else
        {
            pedido.AsignarCliente(null, null);
        }

        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(pedido.Id, ct);
    }

    /// <summary>
    /// Las promociones que hoy (Lima) se pueden aplicar al pedido, de mayor a menor descuento. La BD filtra lo grueso
    /// (activas, vigentes y de esta sede); el público lo decide la misma regla que al aplicar (RN-55).
    /// </summary>
    public async Task<IReadOnlyList<PromocionAplicableDto>> ListarAplicablesAsync(Guid pedidoId, CancellationToken ct)
    {
        var pedido = await DelLocal().AsNoTracking()
            .Where(p => p.Id == pedidoId)
            .Select(p => new
            {
                p.LocalId,
                TipoCliente = p.Cliente != null ? (TipoCliente?)p.Cliente.Tipo : null,
                Subtotal = p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad * d.PrecioUnitario),
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Pedido", pedidoId);

        var hoy = reloj.HoyEnLima();
        var candidatas = await db.Promociones.AsNoTracking()
            .Include(p => p.Locales)
            .Where(p => p.Activa && p.VigenteDesde <= hoy && (p.VigenteHasta == null || p.VigenteHasta >= hoy)
                && p.Locales.Any(l => l.LocalId == pedido.LocalId))
            .ToListAsync(ct);

        return candidatas
            .Where(p => p.MotivoNoAplicable(pedido.LocalId, hoy, pedido.TipoCliente) is null)
            .Select(p => new PromocionAplicableDto(p.Id, p.Nombre, p.Descripcion, p.TipoDescuento, p.Valor, p.DirigidaA,
                p.VigenteHasta, Promocion.Calcular(p.TipoDescuento, p.Valor, pedido.Subtotal)))
            .OrderByDescending(p => p.Descuento)
            .ThenBy(p => p.Nombre)
            .ToList();
    }

    public async Task<PedidoDto> AplicarAsync(Guid pedidoId, AplicarPromocionRequest request, CancellationToken ct)
    {
        var pedido = await CargarAsync(pedidoId, ct);
        var promocionId = request.PromocionId!.Value;
        var promocion = await db.Promociones.AsNoTracking().Include(p => p.Locales)
            .FirstOrDefaultAsync(p => p.Id == promocionId, ct)
            ?? throw new NoEncontradoException("Promoción", promocionId);

        var tipoCliente = pedido.ClienteId is { } clienteId
            ? await db.Clientes.Where(c => c.Id == clienteId).Select(c => (TipoCliente?)c.Tipo).FirstAsync(ct)
            : null;

        pedido.AplicarPromocion(promocion, tipoCliente, reloj.HoyEnLima());
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(pedido.Id, ct);
    }

    public async Task<PedidoDto> QuitarAsync(Guid pedidoId, CancellationToken ct)
    {
        var pedido = await CargarAsync(pedidoId, ct);
        pedido.QuitarPromocion();
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(pedido.Id, ct);
    }

    /// <summary>RN-23: el pedido del local de la sesión con su agregado (las cuentas importan: RN-85). Si no: 404.</summary>
    private async Task<Pedido> CargarAsync(Guid pedidoId, CancellationToken ct) =>
        await DelLocal().ConAgregado().FirstOrDefaultAsync(p => p.Id == pedidoId, ct)
            ?? throw new NoEncontradoException("Pedido", pedidoId);

    private Task<PedidoDto> ObtenerAsync(Guid pedidoId, CancellationToken ct) =>
        PedidoProyecciones.Proyectar(DelLocal().Where(p => p.Id == pedidoId)).FirstAsync(ct);

    private IQueryable<Pedido> DelLocal()
    {
        var localId = PedidoConsultas.LocalDeLaSesion(actual);
        return db.Pedidos.Where(p => p.LocalId == localId);
    }
}
