using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Application.Caja;

/// <summary>
/// RN-152 y RN-153, compartidas por los tres sitios donde nace un pedido (CrearPedido, Delivery y la llegada de una
/// reserva). Se llama dentro de ICandadoCaja.CompartidoAsync y antes de pedir el número del día, para no gastarlo.
/// </summary>
internal sealed class CajaAbierta(IAppDbContext db, IUsuarioActual actual)
{
    /// <summary>
    /// La caja de referencia del pedido nuevo: la propia si está abierta en este local; si no, la abierta más
    /// recientemente. Sin ninguna: 422. La de otro local no cuenta.
    /// </summary>
    public async Task<Guid> ExigirAsync(Guid localId, CancellationToken ct) =>
        await db.TurnosCaja.AsNoTracking()
            .Where(t => t.LocalId == localId && t.CerradoEn == null)
            .OrderByDescending(t => t.CajeroId == actual.Id).ThenByDescending(t => t.CreadoEn).ThenByDescending(t => t.Id)
            .Select(t => (Guid?)t.Id)
            .FirstOrDefaultAsync(ct)
        ?? throw new ReglaNegocioException(
            "No hay ninguna caja abierta en este local. Pide que abran caja para tomar pedidos.");
}
