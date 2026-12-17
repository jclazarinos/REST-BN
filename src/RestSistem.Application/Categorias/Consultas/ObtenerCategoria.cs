using Mediator;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Application.Categorias.Consultas;

/// <summary>CU-10 (ver una). El id viene de la ruta.</summary>
public sealed record ObtenerCategoriaQuery(Guid Id) : IQuery<CategoriaDto>;

/// <summary>RN-114: solo lee. Proyecta a DTO en la BD; inexistente: 404.</summary>
internal sealed class ObtenerCategoriaHandler(ILecturaDb db) : IQueryHandler<ObtenerCategoriaQuery, CategoriaDto>
{
    public async ValueTask<CategoriaDto> Handle(ObtenerCategoriaQuery query, CancellationToken ct) =>
        await db.Categorias
            .Where(c => c.Id == query.Id)
            .Select(CategoriaDto.Proyeccion)
            .FirstOrDefaultAsync(ct)
        ?? throw new NoEncontradoException("Categoría", query.Id);
}
