using Mediator;

using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Application.Inventario.Consultas;

/// <summary>CU-72 (ver).</summary>
public sealed record ObtenerRecetaQuery(Guid ProductoId) : IQuery<RecetaDto>;

internal sealed class ObtenerRecetaHandler(ILecturaDb db) : IQueryHandler<ObtenerRecetaQuery, RecetaDto>
{
    public async ValueTask<RecetaDto> Handle(ObtenerRecetaQuery query, CancellationToken ct) =>
        await InventarioLectura.RecetaAsync(db, query.ProductoId, ct);
}
