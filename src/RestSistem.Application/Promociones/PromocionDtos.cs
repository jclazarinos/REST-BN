using System.ComponentModel.DataAnnotations;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Common.Validacion;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Promociones;

public sealed record SedePromocionDto(Guid LocalId, string Nombre);

/// <summary>
/// Situacion: RN-141, a la fecha de Lima. Usada: algún pedido la tiene, así que no se puede borrar (RN-107).
/// Version: se devuelve tal cual al guardar (RN-150); cambiar solo sus sedes también la cambia.
/// </summary>
public sealed record PromocionDto(
    Guid Id,
    string Nombre,
    string? Descripcion,
    TipoDescuento TipoDescuento,
    decimal Valor,
    DateOnly VigenteDesde,
    DateOnly? VigenteHasta,
    PublicoPromocion DirigidaA,
    bool Activa,
    SituacionPromocion Situacion,
    bool Usada,
    IReadOnlyList<SedePromocionDto> Sedes,
    DateTime CreadoEn,
    uint Version);

/// <summary>
/// POST y PUT (el PUT reemplaza todo, sedes incluidas). RN-103 de forma (400): valor &gt; 0 con 2 decimales, porcentaje
/// hasta 100, fin no anterior al inicio y al menos una sede. Fechas del calendario de Lima, ambas incluidas.
/// </summary>
public record GuardarPromocionRequest : IValidatableObject
{
    [Required, StringLength(Promocion.NombreMaxLength)]
    public string? Nombre { get; init; }

    [StringLength(Promocion.DescripcionMaxLength)]
    public string? Descripcion { get; init; }

    [Required]
    public TipoDescuento? TipoDescuento { get; init; }

    /// <summary>Porcentaje (hasta 100) o soles.</summary>
    [Required, Monto, MaximoDecimales(2)]
    public decimal? Valor { get; init; }

    [Required]
    public DateOnly? VigenteDesde { get; init; }

    /// <summary>Incluida. Sin fecha: no vence.</summary>
    public DateOnly? VigenteHasta { get; init; }

    public PublicoPromocion DirigidaA { get; init; } = PublicoPromocion.Todos;

    public bool Activa { get; init; } = true;

    /// <summary>Sedes donde aplica (al menos una).</summary>
    [Required, MinLength(1)]
    public IReadOnlyList<Guid>? Locales { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (TipoDescuento == Domain.Entities.TipoDescuento.Porcentaje && Valor > 100)
        {
            yield return new ValidationResult("Un porcentaje no puede pasar de 100.", [nameof(Valor)]);
        }

        if (VigenteHasta < VigenteDesde)
        {
            yield return new ValidationResult("La fecha de fin no puede ser anterior a la de inicio.", [nameof(VigenteHasta)]);
        }
    }

    internal DatosPromocion Datos() => new(Nombre!, Descripcion, TipoDescuento!.Value, Valor!.Value, VigenteDesde!.Value,
        VigenteHasta, DirigidaA, Activa);
}

public sealed record ActualizarPromocionRequest : GuardarPromocionRequest
{
    /// <summary>La versión que devolvió la promoción al abrirla (RN-150). Si alguien la cambió después, 409.</summary>
    [Required]
    public uint? Version { get; init; }
}

public sealed record ListarPromocionesQuery : PaginacionQuery
{
    [StringLength(100)]
    public string? Buscar { get; init; }

    /// <summary>Solo las que aplican en esta sede.</summary>
    public Guid? LocalId { get; init; }

    public bool? Activa { get; init; }

    /// <summary>Solo las activas y vigentes hoy (fecha de Lima).</summary>
    public bool VigentesHoy { get; init; }

    /// <summary>RN-141: vigentes, programadas, vencidas o inactivas (fecha de Lima).</summary>
    public SituacionPromocion? Situacion { get; init; }
}

// ---------- En el pedido (CU-53, CU-54) ----------

/// <summary>CU-53: null quita el cliente.</summary>
public sealed record AsignarClienteRequest
{
    public Guid? ClienteId { get; init; }
}

public sealed record AplicarPromocionRequest
{
    [Required]
    public Guid? PromocionId { get; init; }
}

/// <summary>Una promoción que cumple RN-55 para el pedido, con el descuento que le daría hoy.</summary>
public sealed record PromocionAplicableDto(
    Guid Id,
    string Nombre,
    string? Descripcion,
    TipoDescuento TipoDescuento,
    decimal Valor,
    PublicoPromocion DirigidaA,
    DateOnly? VigenteHasta,
    decimal Descuento);
