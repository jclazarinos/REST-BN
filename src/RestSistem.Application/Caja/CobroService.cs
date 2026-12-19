using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Pedidos;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Caja;

public interface ICobroService
{
    Task<CuentasDelPedidoDto> ObtenerCuentasAsync(Guid pedidoId, CancellationToken ct);
    Task<CuentasDelPedidoDto> DividirAsync(Guid pedidoId, DividirCuentaRequest request, CancellationToken ct);
    Task<CuentasDelPedidoDto> DeshacerDivisionAsync(Guid pedidoId, CancellationToken ct);
    Task<CuentasDelPedidoDto> RegistrarPagoAsync(Guid pedidoId, RegistrarPagoRequest request, CancellationToken ct);
}

/// <summary>
/// Dividir y cobrar. Mismo reparto que en Salón: el servicio resuelve lo que necesita la BD o la sesión (qué pedido
/// se ve, qué turno está abierto); el agregado Pedido custodia las cuentas y los pagos (RN-37 a RN-41, RN-81 a RN-85).
/// Dividir y ver siguen la visibilidad del pedido (RN-32: el mesero, solo los suyos); cobrar es de toda la caja del local.
/// </summary>
internal sealed class CobroService(IAppDbContext db, IUsuarioActual actual, TimeProvider reloj) : ICobroService
{
    /// <summary>CU-47: cómo va el cobro del pedido.</summary>
    public async Task<CuentasDelPedidoDto> ObtenerCuentasAsync(Guid pedidoId, CancellationToken ct) =>
        await Proyectar(db.Pedidos.Visibles(actual).Where(p => p.Id == pedidoId)).FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Pedido", pedidoId);

    /// <summary>CU-28: reemplaza la división (si aún no hay pagos, RN-37). Los montos los calcula y valida el pedido.</summary>
    public async Task<CuentasDelPedidoDto> DividirAsync(Guid pedidoId, DividirCuentaRequest request, CancellationToken ct)
    {
        var pedido = await CargarVisibleAsync(pedidoId, ct);
        var ahora = Ahora();

        switch (request.Modo!.Value)
        {
            case ModoDivision.Unica:
                pedido.DividirUnica(ahora);
                break;
            case ModoDivision.PartesIguales:
                pedido.DividirEnPartesIguales(request.Partes!.Value, ahora);
                break;
            case ModoDivision.Montos:
                pedido.DividirPorMontos(request.Cuentas!.Select(c => (c.Etiqueta, c.Monto!.Value)).ToList(), ahora);
                break;
            case ModoDivision.PorItems:
                pedido.DividirPorItems(request.Cuentas!
                    .Select(c => (c.Etiqueta, (IReadOnlyList<ItemDeCuenta>)c.Items!
                        .Select(i => new ItemDeCuenta(i.DetalleId!.Value, i.Cantidad)).ToList()))
                    .ToList(), ahora);
                break;
        }

        await db.SaveChangesAsync(ct);
        return await ObtenerCuentasAsync(pedidoId, ct);
    }

    /// <summary>CU-28: vuelve a "sin dividir" para poder cambiar el total (RN-85). Con pagos: 422 (RN-37).</summary>
    public async Task<CuentasDelPedidoDto> DeshacerDivisionAsync(Guid pedidoId, CancellationToken ct)
    {
        var pedido = await CargarVisibleAsync(pedidoId, ct);
        pedido.DeshacerDivision();

        await db.SaveChangesAsync(ct);
        return await ObtenerCuentasAsync(pedidoId, ct);
    }

    /// <summary>
    /// CU-32. RN-43: el pago va al turno abierto de quien cobra, que debe ser del local de la sesión. El turno se carga
    /// con tracking: AppDbContext lo toca al guardar el pago, así un cierre simultáneo choca (RN-86).
    /// </summary>
    public async Task<CuentasDelPedidoDto> RegistrarPagoAsync(Guid pedidoId, RegistrarPagoRequest request, CancellationToken ct)
    {
        var localId = PedidoConsultas.LocalDeLaSesion(actual);
        var pedido = await DelLocal(localId).ConAgregado().FirstOrDefaultAsync(p => p.Id == pedidoId, ct)
            ?? throw new NoEncontradoException("Pedido", pedidoId);

        // Una cuenta que no existe es un 404 (el recurso), no una regla rota. Sin dividir solo existe (implícita) la 1.
        if (request.Cuenta is { } numero
            && (pedido.Cuentas.Count > 0 ? pedido.Cuentas.All(c => c.Numero != numero) : numero != 1))
        {
            throw new NoEncontradoException($"Cuenta del pedido {pedidoId}", numero);
        }

        var turno = await db.TurnosCaja.FirstOrDefaultAsync(t => t.CajeroId == actual.Id && t.CerradoEn == null, ct)
            ?? throw new ReglaNegocioException("Abre tu turno de caja para cobrar.");
        if (turno.LocalId != localId)
        {
            throw new ReglaNegocioException("Tu turno de caja abierto es de otro local: ciérralo o cambia de local.");
        }

        pedido.RegistrarPago(request.Cuenta, request.Metodo!.Value, request.Monto!.Value, request.Referencia, turno.Id, Ahora());

        await db.SaveChangesAsync(ct);
        return await Proyectar(DelLocal(localId).Where(p => p.Id == pedidoId)).FirstAsync(ct);
    }

    // ---------- Consultas ----------

    private async Task<Pedido> CargarVisibleAsync(Guid pedidoId, CancellationToken ct) =>
        await db.Pedidos.Visibles(actual).ConAgregado().FirstOrDefaultAsync(p => p.Id == pedidoId, ct)
            ?? throw new NoEncontradoException("Pedido", pedidoId);

    /// <summary>RN-23: cobrar no filtra por mesero (la caja cobra los pedidos de todos), solo por el local.</summary>
    private IQueryable<Pedido> DelLocal(Guid localId) => db.Pedidos.Where(p => p.LocalId == localId);

    /// <summary>
    /// Total con la misma fórmula que PedidoProyecciones (RN-31); pagado y saldos sumados en la BD. Los comprobantes
    /// vigentes de cada cuenta salen en la misma consulta (CU-47): el comprobante referencia la cuenta por id (RN-48).
    /// </summary>
    private IQueryable<CuentasDelPedidoDto> Proyectar(IQueryable<Pedido> pedidos) =>
        pedidos.AsNoTracking().Select(p => new CuentasDelPedidoDto(
            p.Id,
            p.Estado,
            p.ModoDivision,
            p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad * d.PrecioUnitario) - p.Descuento,
            p.Cuentas.SelectMany(c => c.Pagos).Sum(x => x.Monto),
            p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad * d.PrecioUnitario) - p.Descuento
                - p.Cuentas.SelectMany(c => c.Pagos).Sum(x => x.Monto),
            p.Cuentas
                .OrderBy(c => c.Numero)
                .Select(c => new CuentaDto(
                    c.Numero,
                    c.Etiqueta,
                    c.Monto,
                    c.Pagos.Sum(x => x.Monto),
                    c.Monto - c.Pagos.Sum(x => x.Monto),
                    c.Estado,
                    c.Items.Select(i => new CuentaItemDto(i.PedidoDetalleId, i.PedidoDetalle.Producto.Nombre, i.Cantidad)).ToList(),
                    c.Pagos.OrderBy(x => x.CreadoEn)
                        .Select(x => new PagoDto(x.Id, x.Metodo, x.Monto, x.Referencia, x.TurnoCajaId, x.CreadoEn)).ToList(),
                    db.Comprobantes
                        .Where(x => x.CuentaId == c.Id && x.Estado == EstadoComprobante.Emitido)
                        .OrderBy(x => x.CreadoEn).ThenBy(x => x.Correlativo)
                        .Select(x => new ComprobanteDeCuentaDto(x.Id, x.Tipo, x.Serie + "-" + x.Correlativo.ToString(), x.EstadoSunat))
                        .ToList()))
                .ToList()));

    private DateTime Ahora() => reloj.GetUtcNow().UtcDateTime;
}
