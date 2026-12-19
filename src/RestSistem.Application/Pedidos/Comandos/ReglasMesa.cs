using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Pedidos.Comandos;

/// <summary>
/// La mesa a la que llega un pedido de Salón, compartida por CrearPedido (CU-17) y CambiarMesa (CU-61).
/// Solo lee (ILecturaDb): la escritura la protege el índice ux_pedidos_mesa_activa.
/// </summary>
internal static class ReglasMesa
{
    /// <summary>RN-65 (del local: si no, 404; activa: si no, 422) y RN-64 (libre: si no, 409).</summary>
    internal static async Task ValidarDisponibleAsync(ILecturaDb lectura, Guid localId, Guid mesaId, CancellationToken ct)
    {
        // RN-64: una mesa está ocupada si tiene un pedido activo (Abierto o PorCobrar), como el índice ux_pedidos_mesa_activa.
        // De cualquier local: el filtro por local ya lo aplica la mesa. EF la traduce como subconsulta (EXISTS).
        var pedidosActivos = lectura.Pedidos
            .Where(p => p.Estado == EstadoPedido.Abierto || p.Estado == EstadoPedido.PorCobrar);
        var mesa = await lectura.Mesas
            .Where(m => m.Id == mesaId && m.LocalId == localId)
            .Select(m => new
            {
                m.Numero,
                m.Activa,
                Ocupada = pedidosActivos.Any(p => p.MesaId == m.Id),
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Mesa", mesaId);

        if (!mesa.Activa)
        {
            throw new ReglaNegocioException($"La mesa {mesa.Numero} está desactivada.");
        }

        // El caso normal da este mensaje; el caso simultáneo lo atrapa el índice ux_pedidos_mesa_activa.
        if (mesa.Ocupada)
        {
            throw new ConflictoException($"La mesa {mesa.Numero} ya tiene un pedido abierto.");
        }
    }
}
