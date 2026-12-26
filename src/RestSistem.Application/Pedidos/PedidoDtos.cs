using System.ComponentModel.DataAnnotations;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Delivery;
using RestSistem.Application.Common.Validacion;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Pedidos;

/// <summary>
/// EnviadoEn es el mismo en todos los platos de un envío: con él y RequiereCocina la caja o el mozo imprimen su comanda.
/// RequiereCocina es de la carta (una gaseosa no va en la comanda), tenga o no el local pantalla de cocina (RN-162).
/// </summary>
public sealed record PedidoDetalleDto(
    Guid Id,
    Guid ProductoId,
    string Producto,
    int Cantidad,
    decimal PrecioUnitario,
    decimal Importe,
    string? Nota,
    EstadoCocina EstadoCocina,
    string? MotivoCancelacion,
    bool RequiereCocina,
    DateTime EnviadoEn);

/// <summary>CU-53: a nombre de quién está el pedido (Fase 2).</summary>
public sealed record ClientePedidoDto(Guid Id, string Nombres, TipoCliente Tipo);

/// <summary>
/// CU-54: la promoción aplicada. Tipo, valor y público son la copia congelada en el pedido (RN-105), no los de hoy de la
/// promoción; el nombre sí es el actual.
/// </summary>
public sealed record PromocionPedidoDto(Guid Id, string Nombre, TipoDescuento TipoDescuento, decimal Valor, PublicoPromocion DirigidaA);

/// <summary>
/// Un pedido con sus platos. Subtotal y Total no se guardan (RN-31): se calculan con los platos no cancelados.
/// Numero es el del día en la sede: "#12" junto con Fecha. Entrega solo viene en los pedidos Delivery (RN-36).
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
    IReadOnlyList<PedidoDetalleDto> Detalles,
    EntregaDto? Entrega,
    ClientePedidoDto? Cliente,
    PromocionPedidoDto? Promocion);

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

/// <summary>CU-21. RN-30: el motivo es obligatorio (400 si falta; la BD lo exige además con un CHECK).</summary>
public sealed record CancelarPedidoRequest
{
    [Required, StringLength(Pedido.MotivoMaxLength)]
    public required string Motivo { get; init; }
}

/// <summary>
/// CU-42 y RN-161. Preparado dice si la comida se perdió (merma) o vuelve al stock. bool? + [Required]: sin el "?", olvidarlo
/// llegaría como false y devolvería al stock comida que ya se cocinó.
/// </summary>
public sealed record CancelarDetalleRequest
{
    [Required, StringLength(PedidoDetalle.MotivoMaxLength)]
    public required string Motivo { get; init; }

    [Required]
    public required bool? Preparado { get; init; }
}

/// <summary>
/// CU-22. Monto fijo en soles; 0 quita el descuento. decimal? + [Required]: sin el "?", un cuerpo vacío
/// llegaría como 0 y quitaría el descuento en silencio. El tope (no superar el subtotal) es RN-67 (422).
/// </summary>
public sealed record AplicarDescuentoRequest
{
    [Required, MaximoDecimales(2)]
    [Range(typeof(decimal), "0", MontoAttribute.Maximo, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public required decimal? Monto { get; init; }
}

/// <summary>CU-61: la mesa nueva del pedido de Salón (del local, activa y libre).</summary>
public sealed record CambiarMesaRequest
{
    [Required]
    public required Guid? MesaId { get; init; }
}
