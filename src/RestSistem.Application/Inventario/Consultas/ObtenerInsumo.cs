using Mediator;

using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Application.Inventario.Consultas;

public sealed record ObtenerInsumoQuery(Guid Id) : IQuery<InsumoDto>;

internal sealed class ObtenerInsumoHandler(ILecturaDb db, IUsuarioActual actual) : IQueryHandler<ObtenerInsumoQuery, InsumoDto>
{
    public async ValueTask<InsumoDto> Handle(ObtenerInsumoQuery query, CancellationToken ct) =>
        await InventarioLectura.InsumoAsync(db, query.Id, actual.LocalDeLaSesion(), ct);
}
