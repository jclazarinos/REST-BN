using Mediator;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Categorias.Comandos;

/// <summary>
/// CU-10 (crear). RN-116: el Request sigue siendo el contrato HTTP (sus DataAnnotations dan el 400); el command es interno
/// y solo lo envuelve, así el Swagger no cambia.
/// </summary>
public sealed record CrearCategoriaCommand(CrearCategoriaRequest Datos) : ICommand<CategoriaDto>;

internal sealed class CrearCategoriaHandler(IAppDbContext db) : ICommandHandler<CrearCategoriaCommand, CategoriaDto>
{
    public async ValueTask<CategoriaDto> Handle(CrearCategoriaCommand command, CancellationToken ct)
    {
        var datos = command.Datos;
        var nombre = datos.Nombre.Trim();
        await ReglasCategoria.ExigirNombreUnicoAsync(db, nombre, idExcluido: null, ct);

        var categoria = new Categoria
        {
            Nombre = nombre,
            Descripcion = datos.Descripcion?.Trim(),
            Orden = datos.Orden,
        };

        db.Categorias.Add(categoria);
        await db.SaveChangesAsync(ct); // RN-115: el command guarda por su cuenta
        return CategoriaDto.Desde(categoria);
    }
}
