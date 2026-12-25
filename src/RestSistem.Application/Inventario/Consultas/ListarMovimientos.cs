using System.ComponentModel.DataAnnotations;

using Mediator;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Models;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Inventario.Consultas;

/// <summary>CU-76: del más reciente al más antiguo. Las fechas son de Lima, ambas inclusive.</summary>
public sealed record ListarMovimientosQuery : PaginacionQuery, IQuery<ResultadoPaginado<MovimientoInventarioDto>>, IValidatableObject
{
    public Guid? InsumoId { get; init; }

    [EnumDataType(typeof(TipoMovimiento))]
    public TipoMovimiento? Tipo { get; init; }

    public DateOnly? Desde { get; init; }

    public DateOnly? Hasta { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Desde > Hasta)
        {
            yield return new ValidationResult("desde no puede ser posterior a hasta.", [nameof(Desde), nameof(Hasta)]);
        }
    }
}

internal sealed class ListarMovimientosHandler(ILecturaDb db, IUsuarioActual actual)
    : IQueryHandler<ListarMovimientosQuery, ResultadoPaginado<MovimientoInventarioDto>>
{
    public async ValueTask<ResultadoPaginado<MovimientoInventarioDto>> Handle(ListarMovimientosQuery query, CancellationToken ct)
    {
        var localId = actual.LocalDeLaSesion();
        var q = db.MovimientosInventario.Where(m => m.LocalId == localId);

        if (query.InsumoId is { } insumoId)
        {
            q = q.Where(m => m.InsumoId == insumoId);
        }

        if (query.Tipo is { } tipo)
        {
            q = q.Where(m => m.Tipo == tipo);
        }

        if (query.Desde is { } desde)
        {
            var inicio = HoraLocal.InicioDelDiaUtc(desde);
            q = q.Where(m => m.CreadoEn >= inicio);
        }

        if (query.Hasta is { } hasta)
        {
            var fin = HoraLocal.InicioDelDiaUtc(hasta.AddDays(1));
            q = q.Where(m => m.CreadoEn < fin);
        }

        return await q.OrderByDescending(m => m.CreadoEn).ThenByDescending(m => m.Id)
            .Select(InventarioLectura.Movimiento).PaginarAsync(query, ct);
    }
}
