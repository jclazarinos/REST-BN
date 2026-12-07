using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace RestSistem.Application.Common.Models;

/// <summary>Parámetros de paginación para listados (?pagina=1&amp;tamano=20).</summary>
public record PaginacionQuery
{
    [Range(1, int.MaxValue)]
    public int Pagina { get; init; } = 1;

    [Range(1, 100)]
    public int Tamano { get; init; } = 20;
}

/// <summary>Respuesta estándar de todos los listados paginados.</summary>
public sealed record ResultadoPaginado<T>(IReadOnlyList<T> Items, int Pagina, int Tamano, int Total)
{
    public int TotalPaginas => Tamano == 0 ? 0 : (int)Math.Ceiling(Total / (double)Tamano);
}

public static class PaginacionExtensions
{
    /// <summary>Cuenta y pagina en BD (no en memoria). La query ya debe venir ordenada.</summary>
    public static async Task<ResultadoPaginado<T>> PaginarAsync<T>(
        this IQueryable<T> query, PaginacionQuery paginacion, CancellationToken ct)
    {
        var total = await query.CountAsync(ct);
        var items = await query
            .Skip((paginacion.Pagina - 1) * paginacion.Tamano)
            .Take(paginacion.Tamano)
            .ToListAsync(ct);
        return new ResultadoPaginado<T>(items, paginacion.Pagina, paginacion.Tamano, total);
    }
}
