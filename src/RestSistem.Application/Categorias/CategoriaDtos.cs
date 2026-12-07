using System.ComponentModel.DataAnnotations;
using RestSistem.Application.Common.Models;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Categorias;

/// <summary>Lo que la API devuelve. Nunca exponer entidades directamente.</summary>
public sealed record CategoriaDto(
    Guid Id,
    string Nombre,
    string? Descripcion,
    int Orden,
    bool Activa,
    DateTime CreadoEn,
    DateTime? ActualizadoEn)
{
    public static CategoriaDto Desde(Categoria c) =>
        new(c.Id, c.Nombre, c.Descripcion, c.Orden, c.Activa, c.CreadoEn, c.ActualizadoEn);
}

public sealed record CrearCategoriaRequest
{
    [Required, StringLength(Categoria.NombreMaxLength, MinimumLength = 2)]
    public required string Nombre { get; init; }

    [StringLength(Categoria.DescripcionMaxLength)]
    public string? Descripcion { get; init; }

    [Range(0, 1000)]
    public int Orden { get; init; }
}

public sealed record ActualizarCategoriaRequest
{
    [Required, StringLength(Categoria.NombreMaxLength, MinimumLength = 2)]
    public required string Nombre { get; init; }

    [StringLength(Categoria.DescripcionMaxLength)]
    public string? Descripcion { get; init; }

    [Range(0, 1000)]
    public int Orden { get; init; }

    public bool Activa { get; init; } = true;
}

/// <summary>Filtros del listado: ?buscar=beb&amp;soloActivas=true&amp;pagina=1&amp;tamano=20</summary>
public sealed record ListarCategoriasQuery : PaginacionQuery
{
    [StringLength(80)]
    public string? Buscar { get; init; }

    public bool? SoloActivas { get; init; }
}
