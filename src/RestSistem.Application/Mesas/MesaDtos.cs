using System.ComponentModel.DataAnnotations;

using RestSistem.Domain.Entities;

namespace RestSistem.Application.Mesas;

/// <summary>
/// Una mesa del salón con su estado del momento. Ocupada se deriva (RN-25): es ocupada si tiene un pedido
/// Abierto o PorCobrar, y PedidoActivoId es ese pedido (para abrirlo directo desde el plano del salón).
/// PedidoActivo es su resumen (RN-119), solo si quien consulta puede ver ese pedido (RN-32: propio, o con
/// pedidos.ver_todos); si no, null aunque la mesa esté ocupada. ProximaReserva (RN-146): un aviso, no un bloqueo.
/// Version: se devuelve tal cual al guardar (RN-150); la pantalla de mesas edita desde la lista.
/// </summary>
public sealed record MesaDto(
    Guid Id,
    int Numero,
    int Capacidad,
    string? Zona,
    bool Activa,
    Guid? PedidoActivoId,
    PedidoActivoMesaDto? PedidoActivo,
    ProximaReservaMesaDto? ProximaReserva,
    uint Version)
{
    public bool Ocupada => PedidoActivoId is not null;
}

/// <summary>
/// RN-119: lo que el plano del salón muestra del pedido activo de una mesa. Total con la fórmula de RN-31 (platos no
/// cancelados menos el descuento); PlatosListos son los que cocina marcó Listo y aún no se entregaron.
/// </summary>
public sealed record PedidoActivoMesaDto(
    Guid Id,
    int Numero,
    EstadoPedido Estado,
    Guid MeseroId,
    string Mesero,
    decimal Total,
    int PlatosListos);

/// <summary>
/// RN-146: la reserva activa que empieza pronto en la mesa, o que ya empezó y sigue esperando. Sin nombre ni teléfono:
/// el plano lo ve personal sin reservas.gestionar. Inicio en UTC.
/// </summary>
public sealed record ProximaReservaMesaDto(DateTime Inicio, int Personas);

/// <summary>Sirve para crear y para actualizar. Para "retirar" una mesa se envía activa: false (no hay borrado).</summary>
public record GuardarMesaRequest
{
    [Range(1, 9999)]
    public int Numero { get; init; }

    [Range(1, 50)]
    public int Capacidad { get; init; }

    [StringLength(Mesa.ZonaMaxLength)]
    public string? Zona { get; init; }

    public bool Activa { get; init; } = true;
}

public sealed record ActualizarMesaRequest : GuardarMesaRequest
{
    /// <summary>La versión que devolvió la mesa al abrirla (RN-150). Si alguien la cambió después, 409.</summary>
    [Required]
    public uint? Version { get; init; }
}

public sealed record ListarMesasQuery
{
    /// <summary>Por defecto solo las activas (el plano del salón). Quien gestiona mesas pide también las inactivas.</summary>
    public bool IncluirInactivas { get; init; }
}
