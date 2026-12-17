using System.ComponentModel.DataAnnotations;

using RestSistem.Domain.Entities;

namespace RestSistem.Application.Reservas;

/// <summary>
/// Una reserva. Fecha y Hora son de Lima (lo que ve el personal); Inicio y Fin, los instantes en UTC. PedidoId: el
/// pedido que abrió la llegada (solo Atendida).
/// </summary>
public sealed record ReservaDto(
    Guid Id,
    Guid ClienteId,
    string Cliente,
    string? ClienteTelefono,
    Guid? MesaId,
    int? MesaNumero,
    DateOnly Fecha,
    TimeOnly Hora,
    DateTime Inicio,
    DateTime Fin,
    int Personas,
    EstadoReserva Estado,
    string? Nota,
    string? MotivoCancelacion,
    Guid? PedidoId,
    DateTime CreadoEn);

/// <summary>
/// POST y PUT (el PUT reemplaza los datos). Fecha y hora de LIMA. Sin duración: la configurada (Reservas:DuracionMinutos).
/// Forma (400) aquí; que sea futura, quepa en la mesa y no se cruce (RN-108, RN-110) lo ven el servicio y la entidad.
/// </summary>
public sealed record GuardarReservaRequest
{
    [Required]
    public Guid? ClienteId { get; init; }

    [Required]
    public DateOnly? Fecha { get; init; }

    [Required]
    public TimeOnly? Hora { get; init; }

    [Required, Range(1, Reserva.MaximoPersonas)]
    public int? Personas { get; init; }

    /// <summary>Opcional: se puede asignar después o al llegar.</summary>
    public Guid? MesaId { get; init; }

    [Range(Reserva.DuracionMinima, Reserva.DuracionMaxima)]
    public int? DuracionMinutos { get; init; }

    [StringLength(Reserva.NotaMaxLength)]
    public string? Nota { get; init; }
}

/// <summary>La agenda de un día de Lima (sin fecha: hoy), opcionalmente por estado o mesa.</summary>
public sealed record ListarReservasQuery
{
    public DateOnly? Fecha { get; init; }

    public EstadoReserva? Estado { get; init; }

    public Guid? MesaId { get; init; }
}

public sealed record CancelarReservaRequest
{
    [StringLength(Reserva.MotivoMaxLength)]
    public string? Motivo { get; init; }
}

/// <summary>CU-56: la mesa donde se sienta; sin ella, la de la reserva.</summary>
public sealed record LlegadaReservaRequest
{
    public Guid? MesaId { get; init; }
}
