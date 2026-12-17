using System.ComponentModel.DataAnnotations;

using Mediator;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Models;

namespace RestSistem.Application.Categorias.Consultas;

/// <summary>
/// CU-10 (listar). Es a la vez el contrato del query string (?buscar=beb&amp;soloActivas=true&amp;pagina=1&amp;tamano=20)
/// y la query de CQRS: una query no lleva datos de la ruta, así que no hace falta un objeto aparte.
/// </summary>
public sealed record ListarCategoriasQuery : PaginacionQuery, IQuery<ResultadoPaginado<CategoriaDto>>
{
    [StringLength(80)]
    public string? Buscar { get; init; }

    public bool? SoloActivas { get; init; }
}

/// <summary>RN-114: solo lee (ILecturaDb ya viene con AsNoTracking). Filtra, proyecta y pagina en la BD, no en memoria.</summary>
internal sealed class ListarCategoriasHandler(ILecturaDb db)
    : IQueryHandler<ListarCategoriasQuery, ResultadoPaginado<CategoriaDto>>
{
    public async ValueTask<ResultadoPaginado<CategoriaDto>> Handle(ListarCategoriasQuery query, CancellationToken ct)
    {
        var q = db.Categorias;

        if (!string.IsNullOrWhiteSpace(query.Buscar))
        {
            var texto = query.Buscar.Trim().ToLower();
            q = q.Where(c => c.Nombre.ToLower().Contains(texto));
        }

        if (query.SoloActivas is true)
        {
            q = q.Where(c => c.Activa);
        }

        return await q
            .OrderBy(c => c.Orden).ThenBy(c => c.Nombre)
            .Select(CategoriaDto.Proyeccion)
            .PaginarAsync(query, ct);
    }
}
