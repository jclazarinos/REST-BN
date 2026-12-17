using Mediator;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Application.Categorias.Comandos;

/// <summary>CU-10 (eliminar). No devuelve nada (Unit): la API responde 204.</summary>
public sealed record EliminarCategoriaCommand(Guid Id) : ICommand;

internal sealed class EliminarCategoriaHandler(IAppDbContext db) : ICommandHandler<EliminarCategoriaCommand>
{
    public async ValueTask<Unit> Handle(EliminarCategoriaCommand command, CancellationToken ct)
    {
        var categoria = await db.Categorias.FirstOrDefaultAsync(c => c.Id == command.Id, ct)
            ?? throw new NoEncontradoException("Categoría", command.Id);

        // RN-57: la FK productos.categoria_id es Restrict. Sin esta verificación, PostgreSQL rechazaría
        // el DELETE y el cliente recibiría un 500 en lugar de un mensaje útil.
        var productos = await db.Productos.CountAsync(p => p.CategoriaId == command.Id, ct);
        if (productos > 0)
        {
            throw new ConflictoException(
                $"La categoría '{categoria.Nombre}' tiene {productos} producto(s). Muévelos a otra categoría o desactívala.");
        }

        db.Categorias.Remove(categoria);
        await db.SaveChangesAsync(ct); // RN-115
        return Unit.Value;
    }
}
