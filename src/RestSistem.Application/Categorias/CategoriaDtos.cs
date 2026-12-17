using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;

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

    /// <summary>La misma forma que Desde, como expresión: EF la traduce a SQL (las queries proyectan en la BD).</summary>
    public static readonly Expression<Func<Categoria, CategoriaDto>> Proyeccion =
        c => new CategoriaDto(c.Id, c.Nombre, c.Descripcion, c.Orden, c.Activa, c.CreadoEn, c.ActualizadoEn);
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
