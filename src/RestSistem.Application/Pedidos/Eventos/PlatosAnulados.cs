using Mediator;

namespace RestSistem.Application.Pedidos.Eventos;

/// <summary>
/// RN-161: se anularon platos ya enviados (uno, o todos los de un pedido cancelado). Preparado: la comida se perdió. Se
/// publica como <see cref="PlatosEnviados"/>: después de guardar y en la misma transacción.
/// </summary>
public sealed record PlatosAnulados(
    Guid LocalId, int Numero, Guid UsuarioId, string Motivo, bool Preparado, IReadOnlyList<Guid> DetalleIds) : INotification;
