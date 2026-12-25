using System.ComponentModel.DataAnnotations;

using Mediator;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Models;

namespace RestSistem.Application.Inventario.Consultas;

/// <summary>CU-71: el stock de la sede. soloBajoMinimo es la alerta de lo que hay que comprar.</summary>
public sealed record ListarInsumosQuery : PaginacionQuery, IQuery<ResultadoPaginado<InsumoDto>>
{
    [StringLength(100)]
    public string? Buscar { get; init; }

    public bool? SoloActivos { get; init; }

    public bool? SoloBajoMinimo { get; init; }
}

internal sealed class ListarInsumosHandler(ILecturaDb db, IUsuarioActual actual)
    : IQueryHandler<ListarInsumosQuery, ResultadoPaginado<InsumoDto>>
{
    public async ValueTask<ResultadoPaginado<InsumoDto>> Handle(ListarInsumosQuery query, CancellationToken ct)
    {
        var localId = actual.LocalDeLaSesion();
        var q = db.Insumos;

        if (!string.IsNullOrWhiteSpace(query.Buscar))
        {
            var texto = query.Buscar.Trim().ToLower();
            q = q.Where(i => i.Nombre.ToLower().Contains(texto));
        }

        if (query.SoloActivos is true)
        {
            q = q.Where(i => i.Activo);
        }

        if (query.SoloBajoMinimo is true)
        {
            q = q.Where(i => i.Locales.Any(l => l.LocalId == localId && l.Stock < l.StockMinimo));
        }

        return await q.OrderBy(i => i.Nombre).Select(InventarioLectura.Insumo(localId)).PaginarAsync(query, ct);
    }
}
