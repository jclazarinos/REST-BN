using System.ComponentModel.DataAnnotations;

using RestSistem.Domain.Entities;

namespace RestSistem.Application.Cocina;

/// <summary>
/// Un plato visto desde la cocina o el pase: qué preparar (producto, cantidad, nota) y para quién
/// (#pedido del día, mesa o "Para llevar"). Los tiempos sirven para ver cuánto lleva esperando.
/// MeseroId y Mesero (RN-134): de quién es el pedido. El pase muestra todo el local, pero sin pedidos.ver_todos solo se
/// entrega lo propio (RN-32); es informativo: quien decide sigue siendo el backend al entregar (CU-43, 404).
/// </summary>
public sealed record PlatoCocinaDto(
    Guid Id,
    Guid PedidoId,
    int PedidoNumero,
    TipoPedido Tipo,
    int? MesaNumero,
    Guid MeseroId,
    string Mesero,
    Guid ProductoId,
    string Producto,
    int Cantidad,
    string? Nota,
    EstadoCocina Estado,
    DateTime CreadoEn,
    DateTime? IniciadoEn,
    DateTime? ListoEn);

/// <summary>
/// CU-23. Sin estado: la cola (Pendiente y EnPreparacion). Con estado=Listo: el pase (lo que el mesero debe llevar).
/// Entregado y Cancelado no se piden aquí (400): son historia, no trabajo pendiente, y crecen cada día.
/// </summary>
public sealed record ListarPlatosQuery
{
    [AllowedValues(null, EstadoCocina.Pendiente, EstadoCocina.EnPreparacion, EstadoCocina.Listo)]
    public EstadoCocina? Estado { get; init; }
}

/// <summary>
/// CU-24. La cocina solo marca EnPreparacion o Listo: cualquier otro valor es un error de forma (400).
/// EstadoCocina? + [Required]: sin el "?", un cuerpo vacío llegaría como Pendiente (el primer valor del enum).
/// Si la transición no corresponde al estado actual del plato, es regla de negocio (RN-33, 422).
/// </summary>
public sealed record CambiarEstadoPlatoRequest
{
    [Required, AllowedValues(EstadoCocina.EnPreparacion, EstadoCocina.Listo)]
    public required EstadoCocina? Estado { get; init; }
}
