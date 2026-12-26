using System.ComponentModel.DataAnnotations;

using RestSistem.Application.Common.Validacion;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Inventario;

/// <summary>
/// Un insumo con las existencias de la sede de la sesión. Costo es por unidad de medida (por gramo, mililitro o unidad).
/// Version se devuelve tal cual al guardar la ficha (RN-150).
/// </summary>
public sealed record InsumoDto(
    Guid Id,
    string Nombre,
    UnidadInsumo Unidad,
    bool Activo,
    decimal Stock,
    decimal StockMinimo,
    decimal Costo,
    bool BajoMinimo,
    uint Version);

public record GuardarInsumoRequest
{
    [Required, StringLength(Insumo.NombreMaxLength, MinimumLength = 2)]
    public required string Nombre { get; init; }

    [Required, EnumDataType(typeof(UnidadInsumo))]
    public UnidadInsumo? Unidad { get; init; }

    public bool Activo { get; init; } = true;
}

public sealed record ActualizarInsumoRequest : GuardarInsumoRequest
{
    /// <summary>La versión que devolvió el insumo al abrirlo (RN-150). Si alguien lo cambió después, 409.</summary>
    [Required]
    public uint? Version { get; init; }
}

/// <summary>Lo que cada sede decide de un insumo. El stock no está: solo cambia con un movimiento (RN-155).</summary>
public sealed record ConfigurarInsumoRequest
{
    [Required, CantidadOCero, MaximoDecimales(3)]
    public decimal? StockMinimo { get; init; }

    /// <summary>Costo por unidad de medida. Sin enviarlo, se conserva el promedio de las compras (RN-158).</summary>
    [CantidadOCero, MaximoDecimales(6)]
    public decimal? Costo { get; init; }
}

public sealed record RecetaItemDto(Guid InsumoId, string Insumo, UnidadInsumo Unidad, decimal Cantidad);

/// <summary>Lo que lleva una unidad del producto. Version es la del producto: la receta es parte de su ficha.</summary>
public sealed record RecetaDto(Guid ProductoId, string Producto, IReadOnlyList<RecetaItemDto> Items, uint Version);

public sealed record RecetaItemRequest
{
    [Required]
    public Guid? InsumoId { get; init; }

    /// <summary>En la unidad del insumo: 200 (g de carne), 0.5 (cebolla).</summary>
    [Required, Cantidad, MaximoDecimales(3)]
    public decimal? Cantidad { get; init; }
}

public sealed record GuardarRecetaRequest : IValidatableObject
{
    /// <summary>La receta completa: reemplaza a la anterior. Vacía = el producto no descuenta nada.</summary>
    [Required, MaxLength(50)]
    public required IReadOnlyList<RecetaItemRequest> Items { get; init; }

    [Required]
    public uint? Version { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        Repetidos.Validar(Items, i => i.InsumoId, nameof(Items));
}

public sealed record LineaCompraRequest
{
    [Required]
    public Guid? InsumoId { get; init; }

    [Required, Cantidad, MaximoDecimales(3)]
    public decimal? Cantidad { get; init; }

    /// <summary>Lo que se pagó por toda la línea, en soles.</summary>
    [Required, CantidadOCero, MaximoDecimales(2)]
    public decimal? CostoTotal { get; init; }
}

public sealed record RegistrarCompraRequest : IValidatableObject
{
    /// <summary>De dónde vino: "Mercado, boleta 001-234".</summary>
    [Required, StringLength(MovimientoInventario.MotivoMaxLength, MinimumLength = 3)]
    public required string Motivo { get; init; }

    [Required, MinLength(1), MaxLength(100)]
    public required IReadOnlyList<LineaCompraRequest> Lineas { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        Repetidos.Validar(Lineas, l => l.InsumoId, nameof(Lineas));
}

public sealed record RegistrarMermaRequest
{
    [Required]
    public Guid? InsumoId { get; init; }

    [Required, Cantidad, MaximoDecimales(3)]
    public decimal? Cantidad { get; init; }

    [Required, StringLength(MovimientoInventario.MotivoMaxLength, MinimumLength = 3)]
    public required string Motivo { get; init; }
}

public sealed record LineaConteoRequest
{
    [Required]
    public Guid? InsumoId { get; init; }

    [Required, CantidadOCero, MaximoDecimales(3)]
    public decimal? Contado { get; init; }

    /// <summary>El stock que mostraba la pantalla al contar (RN-159). Si cambió, 409.</summary>
    [Required]
    public decimal? StockVisto { get; init; }
}

public sealed record RegistrarConteoRequest : IValidatableObject
{
    [Required, StringLength(MovimientoInventario.MotivoMaxLength, MinimumLength = 3)]
    public required string Motivo { get; init; }

    [Required, MinLength(1), MaxLength(200)]
    public required IReadOnlyList<LineaConteoRequest> Lineas { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) =>
        Repetidos.Validar(Lineas, l => l.InsumoId, nameof(Lineas));
}

/// <summary>Cantidad con signo: positiva entra, negativa sale.</summary>
public sealed record MovimientoInventarioDto(
    Guid Id,
    Guid InsumoId,
    string Insumo,
    UnidadInsumo Unidad,
    TipoMovimiento Tipo,
    decimal Cantidad,
    decimal StockResultante,
    decimal CostoUnitario,
    string Motivo,
    string Usuario,
    DateTime CreadoEn);

internal static class Repetidos
{
    internal static IEnumerable<ValidationResult> Validar<T>(IReadOnlyList<T?> lineas, Func<T, Guid?> insumo, string campo)
        where T : class
    {
        if (lineas.Any(l => l is null))
        {
            yield return new ValidationResult("Hay una línea vacía.", [campo]);
        }
        else if (lineas.GroupBy(l => insumo(l!)).Any(g => g.Key is not null && g.Count() > 1))
        {
            yield return new ValidationResult("Un insumo aparece más de una vez.", [campo]);
        }
    }
}
