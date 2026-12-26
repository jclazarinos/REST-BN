using System.ComponentModel.DataAnnotations;

using RestSistem.Domain.Entities;

namespace RestSistem.Application.Reportes;

/// <summary>
/// RN-96: fechas de Lima, ambas inclusive. Sin ninguna, hoy; con una sola, ese día. desde &lt;= hasta y como máximo
/// 92 días (un trimestre): 400. Así un reporte nunca recorre años de pedidos en una consulta.
/// </summary>
public record RangoFechasQuery : IValidatableObject
{
    public const int MaximoDias = 92;

    public DateOnly? Desde { get; init; }

    public DateOnly? Hasta { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Desde is not { } desde || Hasta is not { } hasta)
        {
            yield break;
        }

        if (desde > hasta)
        {
            yield return new ValidationResult("desde no puede ser posterior a hasta.", [nameof(Desde), nameof(Hasta)]);
        }
        else if (hasta.DayNumber - desde.DayNumber + 1 > MaximoDias)
        {
            yield return new ValidationResult($"El rango es de {MaximoDias} días como máximo.", [nameof(Desde), nameof(Hasta)]);
        }
    }
}

/// <summary>CU-50: los Top productos por importe (1 a 100; 20 por defecto).</summary>
public sealed record ReporteProductosQuery : RangoFechasQuery
{
    [Range(1, 100)]
    public int Top { get; init; } = 20;
}

public sealed record VentaPorDiaDto(DateOnly Fecha, int Pedidos, decimal Total);

public sealed record VentaPorTipoDto(TipoPedido Tipo, int Pedidos, decimal Total);

public sealed record VentaPorMetodoDto(MetodoPago Metodo, int Pagos, decimal Total);

/// <summary>
/// CU-35. Solo pedidos Pagado (RN-95), por la fecha del pedido. Total = Bruto − Descuentos, y cuadra con la suma de
/// PorDia, PorTipo y PorMetodo (RN-98). PorDia solo trae los días con ventas. Cancelados: cuántos se cancelaron.
/// </summary>
public sealed record ResumenVentasDto(
    DateOnly Desde,
    DateOnly Hasta,
    decimal Total,
    int Pedidos,
    decimal TicketPromedio,
    decimal Bruto,
    decimal Descuentos,
    int Cancelados,
    IReadOnlyList<VentaPorDiaDto> PorDia,
    IReadOnlyList<VentaPorTipoDto> PorTipo,
    IReadOnlyList<VentaPorMetodoDto> PorMetodo);

/// <summary>CU-50 y RN-97: importe bruto (Σ cantidad × precio congelado), sin el descuento del pedido.</summary>
public sealed record VentaProductoDto(Guid ProductoId, string Producto, int Cantidad, decimal Importe);

/// <summary>CU-51: por quien abrió el pedido (en delivery, quien lo registró).</summary>
public sealed record VentaMeseroDto(Guid MeseroId, string Mesero, int Pedidos, decimal Total, decimal TicketPromedio);

/// <summary>
/// CU-69 y RN-153: un turno de caja en las ventas del rango. Atendido: total de los pedidos que nacieron con él abierto;
/// Cobrado: lo que entró en él, de cualquier pedido vendido. TurnoId, Cajero y AbiertoEn van null en la fila de los
/// pedidos sin caja registrada (anteriores a RN-153).
/// </summary>
public sealed record VentaCajaDto(
    Guid? TurnoId, string? Cajero, DateTime? AbiertoEn, int Pedidos, decimal Atendido, decimal Cobrado);
