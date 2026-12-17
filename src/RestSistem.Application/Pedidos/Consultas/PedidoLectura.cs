using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Application.Pedidos.Consultas;

/// <summary>
/// Cómo se lee UN pedido para devolverlo (RN-114). La usan ObtenerPedidoHandler y los commands de Pedidos, que responden
/// con el pedido ya guardado: así todos devuelven exactamente el mismo PedidoDto sin que un handler envíe otra query por
/// el mediator (anidar envíos esconde el flujo).
/// </summary>
internal static class PedidoLectura
{
    /// <summary>RN-23 y RN-32 (Visibles): ajeno o inexistente responde 404, sin confirmar que exista.</summary>
    internal static async Task<PedidoDto> ObtenerAsync(ILecturaDb db, IUsuarioActual actual, Guid id, CancellationToken ct) =>
        await PedidoProyecciones.Proyectar(db.Pedidos.Visibles(actual).Where(p => p.Id == id)).FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Pedido", id);
}
