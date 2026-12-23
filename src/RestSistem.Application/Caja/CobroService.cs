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
    Task<CuentasDelPedidoDto> AnularPagoAsync(Guid pedidoId, Guid pagoId, AnularPagoRequest request, CancellationToken ct);
    Task<CuentasDelPedidoDto> AjustarPagoAsync(Guid pedidoId, Guid pagoId, AjustarPagoRequest request, CancellationToken ct);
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

    /// <summary>
    /// CU-62. El pedido es del local de la sesión (como cobrar, RN-23); el pago, de ese pedido (si no: 404). El turno DEL
    /// PAGO (no el de quien anula) se carga con tracking: AppDbContext lo toca al guardar, así un cierre simultáneo choca
    /// (RN-86). El turno y los comprobantes son otros agregados: aquí se consultan y el pedido decide (RN-124, RN-125).
    /// </summary>
    public async Task<CuentasDelPedidoDto> AnularPagoAsync(
        Guid pedidoId, Guid pagoId, AnularPagoRequest request, CancellationToken ct)
    {
        var localId = PedidoConsultas.LocalDeLaSesion(actual);
        var pedido = await DelLocal(localId).ConAgregado().FirstOrDefaultAsync(p => p.Id == pedidoId, ct)
            ?? throw new NoEncontradoException("Pedido", pedidoId);

        var pago = pedido.Cuentas.SelectMany(c => c.Pagos).FirstOrDefault(p => p.Id == pagoId)
            ?? throw new NoEncontradoException($"Pago del pedido {pedidoId}", pagoId);

        var turno = await db.TurnosCaja.FirstAsync(t => t.Id == pago.TurnoCajaId, ct);
        var conComprobante = await db.Comprobantes.AnyAsync(
            c => c.CuentaId == pago.CuentaId && c.Estado == EstadoComprobante.Emitido, ct);

        var estabaPagado = pedido.Estado == EstadoPedido.Pagado;
        pedido.AnularPago(pagoId, actual.Id, request.Motivo, turno.CerradoEn is null, conComprobante, Ahora());

        // RN-64: al volver a PorCobrar, el pedido ocupa otra vez su mesa. El caso normal da este mensaje claro;
        // si otro la ocupa justo a la vez, el índice ux_pedidos_mesa_activa responde el mismo 409 al guardar.
        if (estabaPagado && pedido.Estado == EstadoPedido.PorCobrar && pedido.MesaId is { } mesaId
            && await db.Pedidos.AnyAsync(p => p.MesaId == mesaId && p.Id != pedidoId
                && (p.Estado == EstadoPedido.Abierto || p.Estado == EstadoPedido.PorCobrar), ct))
        {
            throw new ConflictoException(
                "La mesa ya tiene otro pedido activo: al anular el pago este pedido volvería a ocuparla. Cierra o mueve ese pedido primero.");
        }

        await db.SaveChangesAsync(ct);
        return await Proyectar(DelLocal(localId).Where(p => p.Id == pedidoId)).FirstAsync(ct);
    }

    /// <summary>
    /// CU-64. El pedido es del local de la sesión y el pago, de ese pedido (si no: 404). El pedido NO cambia (RN-131:
    /// solo el método): el pago se lee sin tracking. Cambia el agregado del turno donde se anota, cargado con tracking:
    /// AppDbContext lo toca al guardar el ajuste, así anotarlo y cerrar ese turno a la vez choca (RN-132, RN-86).
    /// </summary>
    public async Task<CuentasDelPedidoDto> AjustarPagoAsync(
        Guid pedidoId, Guid pagoId, AjustarPagoRequest request, CancellationToken ct)
    {
        var localId = PedidoConsultas.LocalDeLaSesion(actual);
        var pago = await (
                from p in db.Pagos.AsNoTracking()
                join c in db.Cuentas on p.CuentaId equals c.Id
                where p.Id == pagoId && c.PedidoId == pedidoId && c.Pedido.LocalId == localId
                select p)
            .FirstOrDefaultAsync(ct);
        if (pago is null)
        {
            // Mismo 404 para "el pedido no existe en este local" y "ese pago no es de ese pedido".
            throw await DelLocal(localId).AnyAsync(p => p.Id == pedidoId, ct)
                ? new NoEncontradoException($"Pago del pedido {pedidoId}", pagoId)
                : new NoEncontradoException("Pedido", pedidoId);
        }

        // RN-130: uno por pago (el índice ux_ajustes_caja_pago lo garantiza ante dos a la vez).
        if (await db.AjustesCaja.AnyAsync(a => a.PagoId == pagoId, ct))
        {
            throw new ConflictoException("Ese pago ya tiene un ajuste: un pago se ajusta una sola vez.");
        }

        var turnoDelPagoCerrado = await db.TurnosCaja.Where(t => t.Id == pago.TurnoCajaId).Select(t => t.CerradoEn != null).FirstAsync(ct);
        var turno = await TurnoDondeAnotarAsync(request.TurnoCajaId, localId, ct);

        turno.RegistrarAjuste(pago, turnoDelPagoCerrado, request.Metodo!.Value, request.Monto!.Value, request.Motivo, actual.Id);

        await db.SaveChangesAsync(ct);
        return await Proyectar(DelLocal(localId).Where(p => p.Id == pedidoId)).FirstAsync(ct);
    }

    /// <summary>
    /// RN-132: el turno indicado debe ser del local (si no: 404; abierto o no lo decide el turno al anotar: 422). Sin
    /// indicarlo, el turno abierto de quien ajusta, que también debe ser de este local.
    /// </summary>
    private async Task<TurnoCaja> TurnoDondeAnotarAsync(Guid? turnoCajaId, Guid localId, CancellationToken ct)
    {
        if (turnoCajaId is { } id)
        {
            return await db.TurnosCaja.FirstOrDefaultAsync(t => t.Id == id && t.LocalId == localId, ct)
                ?? throw new NoEncontradoException("Turno de caja", id);
        }

        var propio = await db.TurnosCaja.FirstOrDefaultAsync(t => t.CajeroId == actual.Id && t.CerradoEn == null, ct)
            ?? throw new ReglaNegocioException("No tienes un turno abierto: indica en qué turno abierto del local se anota el ajuste.");
        return propio.LocalId == localId
            ? propio
            : throw new ReglaNegocioException("Tu turno de caja abierto es de otro local: indica un turno abierto de este local.");
    }

    // ---------- Consultas ----------

    private async Task<Pedido> CargarVisibleAsync(Guid pedidoId, CancellationToken ct) =>
        await db.Pedidos.Visibles(actual).ConAgregado().FirstOrDefaultAsync(p => p.Id == pedidoId, ct)
            ?? throw new NoEncontradoException("Pedido", pedidoId);

    /// <summary>RN-23: cobrar no filtra por mesero (la caja cobra los pedidos de todos), solo por el local.</summary>
    private IQueryable<Pedido> DelLocal(Guid localId) => db.Pedidos.Where(p => p.LocalId == localId);

    /// <summary>
    /// Total con la misma fórmula que PedidoProyecciones (RN-31); pagado y saldos sumados en la BD, solo con pagos
    /// vigentes (RN-125: un anulado aparece en la lista, pero no suma). Los comprobantes vigentes de cada cuenta salen
    /// en la misma consulta (CU-47): el comprobante referencia la cuenta por id (RN-48). Si el turno de cada pago sigue
    /// abierto (RN-133) también: una subconsulta por pago dentro del mismo SQL, sin ida y vuelta extra.
    /// </summary>
    private IQueryable<CuentasDelPedidoDto> Proyectar(IQueryable<Pedido> pedidos) =>
        pedidos.AsNoTracking().Select(p => new CuentasDelPedidoDto(
            p.Id,
            p.Estado,
            p.ModoDivision,
            p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad * d.PrecioUnitario) - p.Descuento,
            p.Cuentas.SelectMany(c => c.Pagos).Where(x => x.AnuladoEn == null).Sum(x => x.Monto),
            p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad * d.PrecioUnitario) - p.Descuento
                - p.Cuentas.SelectMany(c => c.Pagos).Where(x => x.AnuladoEn == null).Sum(x => x.Monto),
            p.Cuentas
                .OrderBy(c => c.Numero)
                .Select(c => new CuentaDto(
                    c.Numero,
                    c.Etiqueta,
                    c.Monto,
                    c.Pagos.Where(x => x.AnuladoEn == null).Sum(x => x.Monto),
                    c.Monto - c.Pagos.Where(x => x.AnuladoEn == null).Sum(x => x.Monto),
                    c.Estado,
                    c.Items.Select(i => new CuentaItemDto(i.PedidoDetalleId, i.PedidoDetalle.Producto.Nombre, i.Cantidad)).ToList(),
                    c.Pagos.OrderBy(x => x.CreadoEn)
                        .Select(x => new PagoDto(x.Id, x.Metodo, x.Monto, x.Referencia, x.TurnoCajaId,
                            // RN-133: CerradoEn y no EstaAbierto, que es C# y EF no lo traduce a SQL.
                            db.TurnosCaja.Any(t => t.Id == x.TurnoCajaId && t.CerradoEn == null),
                            x.CreadoEn,
                            x.AnuladoEn, x.MotivoAnulacion,
                            db.AjustesCaja.Where(a => a.PagoId == x.Id)
                                .Select(a => new AjusteDto(a.Id, a.PagoId, a.TurnoCajaId, a.MetodoOrigen, a.MetodoDestino, a.Monto,
                                    a.Motivo, a.RegistradoPorId,
                                    db.Usuarios.Where(u => u.Id == a.RegistradoPorId).Select(u => u.Nombre).First(), a.CreadoEn))
                                .FirstOrDefault())).ToList(),
                    db.Comprobantes
                        .Where(x => x.CuentaId == c.Id && x.Estado == EstadoComprobante.Emitido)
                        .OrderBy(x => x.CreadoEn).ThenBy(x => x.Correlativo)
                        .Select(x => new ComprobanteDeCuentaDto(x.Id, x.Tipo, x.Serie + "-" + x.Correlativo.ToString(), x.EstadoSunat))
                        .ToList()))
                .ToList()));

    private DateTime Ahora() => reloj.GetUtcNow().UtcDateTime;
}