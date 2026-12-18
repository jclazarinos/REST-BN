using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Pedidos;
using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence;

/// <summary>
/// RN-117. Reutiliza las reglas de PedidoConsultas (visibilidad RN-23/RN-32 y agregado completo) para que haya una sola
/// definición mientras Caja, Delivery y Promociones sigan usándolas directamente. Mismo AppDbContext de la petición.
/// </summary>
internal sealed class PedidoRepositorio(AppDbContext db, IUsuarioActual actual) : IPedidoRepositorio
{
    public async Task<Pedido> CargarVisibleAsync(Guid id, CancellationToken ct) =>
        await db.Pedidos.Visibles(actual).ConAgregado().FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new NoEncontradoException("Pedido", id);

    public void Agregar(Pedido pedido) => db.Pedidos.Add(pedido);
}
