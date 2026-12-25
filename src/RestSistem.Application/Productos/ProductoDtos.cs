using System.ComponentModel.DataAnnotations;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Common.Validacion;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Productos;

/// <summary>Fila del listado del catálogo maestro. Sedes = en cuántos locales está publicado.</summary>
public sealed record ProductoDto(
    Guid Id,
    Guid CategoriaId,
    string Categoria,
    string Nombre,
    string? Descripcion,
    decimal PrecioBase,
    bool RequiereCocina,
    bool Activo,
    int Sedes,
    DateTime CreadoEn,
    DateTime? ActualizadoEn);

/// <summary>Oferta del producto en una sede (precio y visibilidad de ese local).</summary>
public sealed record ProductoSedeDto(Guid LocalId, string Local, decimal Precio, bool Visible);

/// <summary>Detalle: el producto con todas las sedes donde se ofrece. Version: se devuelve tal cual al guardar (RN-150).</summary>
public sealed record ProductoDetalleDto(
    Guid Id,
    Guid CategoriaId,
    string Categoria,
    string Nombre,
    string? Descripcion,
    decimal PrecioBase,
    bool RequiereCocina,
    bool Activo,
    IReadOnlyList<ProductoSedeDto> Sedes,
    DateTime CreadoEn,
    DateTime? ActualizadoEn,
    uint Version);

/// <summary>Sirve para crear y para actualizar (se editan todos los campos a la vez, como en locales).</summary>
public record GuardarProductoRequest
{
    [Required]
    public required Guid? CategoriaId { get; init; }

    [Required, StringLength(Producto.NombreMaxLength, MinimumLength = 2)]
    public required string Nombre { get; init; }

    [StringLength(Producto.DescripcionMaxLength)]
    public string? Descripcion { get; init; }

    /// <summary>Precio sugerido con IGV incluido. Lo toma una sede al publicarlo sin precio propio.</summary>
    [Monto, MaximoDecimales(2)]
    public decimal PrecioBase { get; init; }

    /// <summary>false para lo que no se prepara (bebidas embotelladas).</summary>
    public bool RequiereCocina { get; init; } = true;

    /// <summary>false lo retira de todas las sedes (borrado lógico).</summary>
    public bool Activo { get; init; } = true;
}

public sealed record ActualizarProductoRequest : GuardarProductoRequest
{
    /// <summary>La versión que devolvió el producto al abrirlo (RN-150). Si alguien lo cambió después, 409.</summary>
    [Required]
    public uint? Version { get; init; }
}

/// <summary>
/// Ofrecer un producto en una sede (PUT: crea o reemplaza la oferta).
/// Sin precio, la sede toma el precio base del producto (RN-59). "Agotado hoy" no se toca aquí: lo controla el local.
/// Anterior (RN-151): lo que mostraba la pantalla. Si ya no es lo guardado, 409.
/// </summary>
public sealed record PublicarProductoRequest
{
    [Monto, MaximoDecimales(2)]
    public decimal? Precio { get; init; }

    /// <summary>Si se muestra en la carta de esa sede.</summary>
    public bool Visible { get; init; } = true;

    /// <summary>La oferta que mostraba la pantalla; null si no estaba publicado. Hay que enviarla siempre.</summary>
    public required OfertaVistaRequest? Anterior { get; init; }
}

/// <summary>
/// RN-151: el precio y la visibilidad que alguien tenía delante al decidir. Va por valores y no por versión (xmin) porque
/// "agotado hoy" está en la misma fila: cada vez que la cocina lo marcara, el cambio de precio daría un conflicto falso.
/// </summary>
public sealed record OfertaVistaRequest
{
    [Required]
    public decimal? Precio { get; init; }

    [Required]
    public bool? Visible { get; init; }
}

/// <summary>CU-65: qué completar en la carta de una sede. Sin categoría, todas.</summary>
public sealed record CompletarCartaRequest
{
    public Guid? CategoriaId { get; init; }
}

/// <summary>Cuántos productos se publicaron (0: a la sede no le faltaba ninguno).</summary>
public sealed record CartaCompletadaDto(int Publicados);

/// <summary>Filtros: ?buscar=lomo&amp;categoriaId=…&amp;soloActivos=true&amp;pagina=1&amp;tamano=20</summary>
public sealed record ListarProductosQuery : PaginacionQuery
{
    [StringLength(Producto.NombreMaxLength)]
    public string? Buscar { get; init; }

    public Guid? CategoriaId { get; init; }

    public bool? SoloActivos { get; init; }
}
