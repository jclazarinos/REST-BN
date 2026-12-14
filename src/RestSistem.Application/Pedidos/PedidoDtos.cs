using System.ComponentModel.DataAnnotations;

using RestSistem.Application.Common.Models;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Pedidos;

public sealed record PedidoDetalleDto(
    Guid Id,
    Guid ProductoId,
    string Producto,
    int Cantidad,
    decimal PrecioUnitario,
    decimal Importe,
    string? Nota,
    EstadoCocina EstadoCocina,
    string? MotivoCancelacion);

/// <summary>
/// Un pedido con sus platos. Subtotal y Total no se guardan (RN-31): se calculan con los platos no cancelados.
/// Numero es el del día en la sede: "#12" junto con Fecha.
/// </summary>
public sealed record PedidoDto(
    Guid Id,
    DateOnly Fecha,
    int Numero,
    TipoPedido Tipo,
    EstadoPedido Estado,
    Guid? MesaId,
    int? MesaNumero,
    Guid MeseroId,
    string Mesero,
    string? Observaciones,
    decimal Subtotal,
    decimal Descuento,
    decimal Total,
    DateTime CreadoEn,
    IReadOnlyList<PedidoDetalleDto> Detalles);

/// <summary>
/// Una fila del listado: el pedido sin sus platos (el detalle completo es GET /api/pedidos/{id}).
/// CantidadPlatos suma las cantidades de los platos no cancelados; Subtotal y Total siguen RN-31.
/// </summary>
public sealed record PedidoResumenDto(
    Guid Id,
    DateOnly Fecha,
    int Numero,
    TipoPedido Tipo,
    EstadoPedido Estado,
    Guid? MesaId,
    int? MesaNumero,
    Guid MeseroId,
    string Mesero,
    int CantidadPlatos,
    decimal Subtotal,
    decimal Descuento,
    decimal Total,
    DateTime CreadoEn);

/// <summary>
/// Filtros opcionales del listado (?estado=Abierto&amp;mesaId=…&amp;fecha=2026-12-14&amp;pagina=1&amp;tamano=20).
/// Sin fecha no se asume "hoy": el cliente la manda si la quiere (así se pueden buscar pedidos de otros días).
/// </summary>
public sealed record ListarPedidosQuery : PaginacionQuery
{
    public EstadoPedido? Estado { get; init; }

    public Guid? MesaId { get; init; }

    /// <summary>Fecha de Lima en que se abrió el pedido (la misma que acompaña al número del día).</summary>
    public DateOnly? Fecha { get; init; }
}

/// <summary>Un plato a pedir. El precio no viaja: lo pone el servidor con el de la sede (RN-28).</summary>
public sealed record DetallePedidoRequest
{
    [Required]
    public required Guid? ProductoId { get; init; }

    [Range(1, 99)]
    public int Cantidad { get; init; } = 1;

    [StringLength(PedidoDetalle.NotaMaxLength)]
    public string? Nota { get; init; }
}

/// <summary>
/// CU-17. Tipo es TipoPedido? + [Required]: sin el "?", un cuerpo sin tipo llegaría como Salon (el primer valor del enum).
/// Detalles puede ir vacío: se abre la mesa al sentar a los clientes y se pide después.
/// </summary>
public sealed record CrearPedidoRequest
{
    [Required]
    public required TipoPedido? Tipo { get; init; }

    /// <summary>Obligatoria si Tipo = Salon; no se envía en ParaLlevar.</summary>
    public Guid? MesaId { get; init; }

    [StringLength(Pedido.ObservacionesMaxLength)]
    public string? Observaciones { get; init; }

    [MaxLength(50)]
    public List<DetallePedidoRequest> Detalles { get; init; } = [];
}

/// <summary>CU-18. Al menos un plato: agregar "nada" es un error del cliente.</summary>
public sealed record AgregarDetallesRequest
{
    [Required, MinLength(1), MaxLength(50)]
    public required List<DetallePedidoRequest> Detalles { get; init; }
}
