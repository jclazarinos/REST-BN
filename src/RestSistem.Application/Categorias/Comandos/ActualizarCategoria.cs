using Mediator;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Application.Categorias.Comandos;

/// <summary>CU-10 (editar). El id viene de la ruta y los datos del cuerpo (RN-116: el Request no cambia).</summary>
public sealed record ActualizarCategoriaCommand(Guid Id, ActualizarCategoriaRequest Datos) : ICommand<CategoriaDto>;

internal sealed class ActualizarCategoriaHandler(IAppDbContext db) : ICommandHandler<ActualizarCategoriaCommand, CategoriaDto>
{
    public async ValueTask<CategoriaDto> Handle(ActualizarCategoriaCommand command, CancellationToken ct)
    {
        // Con tracking: se va a modificar.
        var categoria = await db.Categorias.FirstOrDefaultAsync(c => c.Id == command.Id, ct)
            ?? throw new NoEncontradoException("Categoría", command.Id);

        var datos = command.Datos;
        var nombre = datos.Nombre.Trim();
        await ReglasCategoria.ExigirNombreUnicoAsync(db, nombre, idExcluido: command.Id, ct);

        categoria.Nombre = nombre;
        categoria.Descripcion = datos.Descripcion?.Trim();
        categoria.Orden = datos.Orden;
        categoria.Activa = datos.Activa;

        await db.SaveChangesAsync(ct); // RN-115
        return CategoriaDto.Desde(categoria);
    }
}
