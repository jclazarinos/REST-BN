using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>Cuánto ocupa una reserva su mesa si no se indica (RN-108). Configurable: Reservas:DuracionMinutos.</summary>
public sealed record ConfiguracionReservas(int DuracionMinutos);

/// <summary>
/// Lo editable de una reserva, ya resuelto por el servicio: inicio y fin en UTC, y la capacidad de la mesa si tiene.
/// </summary>
public sealed record DatosReserva(
    Guid ClienteId,
    DateTime Inicio,
    DateTime Fin,
    int Personas,
    Guid? MesaId,
    int? CapacidadMesa,
    string? Nota);

/// <summary>
/// Una reserva de una sede (CU-41). Agregado propio con concurrencia optimista (xmin, como el pedido). Ocupa su mesa en
/// [Inicio, Fin): que dos reservas activas de la misma mesa no se crucen lo garantiza la BD (RN-108). Ciclo (RN-109):
/// Pendiente → Confirmada; Pendiente o Confirmada → Atendida, Cancelada o NoAsistio, que son finales.
/// </summary>
public class Reserva : Entidad
{
    public const int NotaMaxLength = 300;
    public const int MotivoMaxLength = 200;
    public const int MaximoPersonas = 50;
    public const int DuracionMinima = 30;
    public const int DuracionMaxima = 360;

    /// <summary>RN-146: con cuánta anticipación avisa el plano del salón que la mesa está reservada.</summary>
    public const int AvisoEnPlanoMinutos = 120;

    /// <summary>Para EF.</summary>
    private Reserva()
    {
    }

    /// <summary>RN-110. Que la sede las habilite (RN-56), el cliente y la mesa existan y no haya cruce lo ve el servicio.</summary>
    public static Reserva Registrar(Guid localId, DatosReserva datos, DateTime ahora)
    {
        var reserva = new Reserva { LocalId = localId, Estado = EstadoReserva.Pendiente };
        reserva.Aplicar(datos, ahora);
        return reserva;
    }

    public Guid LocalId { get; private set; }

    public Guid ClienteId { get; private set; }
    public Cliente Cliente { get; private set; } = null!;

    /// <summary>Opcional: se puede asignar después o al llegar.</summary>
    public Guid? MesaId { get; private set; }
    public Mesa? Mesa { get; private set; }

    /// <summary>UTC. La API lo recibe y lo muestra en hora de Lima.</summary>
    public DateTime Inicio { get; private set; }

    /// <summary>UTC, exclusivo: otra reserva puede empezar justo aquí.</summary>
    public DateTime Fin { get; private set; }

    public int Personas { get; private set; }

    public EstadoReserva Estado { get; private set; }

    public string? Nota { get; private set; }

    public string? MotivoCancelacion { get; private set; }

    /// <summary>RN-111: el pedido que abrió la llegada. Solo en Atendida.</summary>
    public Guid? PedidoId { get; private set; }

    /// <summary>Pendiente o Confirmada: ocupa su mesa y aún se edita.</summary>
    public bool EstaActiva => Estado is EstadoReserva.Pendiente or EstadoReserva.Confirmada;

    /// <summary>RN-109: solo una reserva activa se edita; RN-110 vuelve a validarse completo.</summary>
    public void Editar(DatosReserva datos, DateTime ahora)
    {
        ExigirActiva("editar");
        Aplicar(datos, ahora);
    }

    public void Confirmar()
    {
        if (Estado != EstadoReserva.Pendiente)
        {
            throw new ReglaDominioException($"Solo se confirma una reserva pendiente (esta está {Estado}).");
        }

        Estado = EstadoReserva.Confirmada;
    }

    /// <summary>El motivo es opcional (p. ej. "avisó por teléfono").</summary>
    public void Cancelar(string? motivo)
    {
        ExigirActiva("cancelar");
        Estado = EstadoReserva.Cancelada;
        MotivoCancelacion = string.IsNullOrWhiteSpace(motivo) ? null : motivo.Trim();
    }

    /// <summary>RN-109: no se puede decir que no vino antes de la hora.</summary>
    public void MarcarNoAsistio(DateTime ahora)
    {
        ExigirActiva("marcar como no asistida");
        if (ahora < Inicio)
        {
            throw new ReglaDominioException("Aún no es la hora de la reserva: no se puede marcar que no asistió.");
        }

        Estado = EstadoReserva.NoAsistio;
    }

    /// <summary>RN-111: el cliente llegó y se sentó en esa mesa, con ese pedido (que el servicio abre en la misma transacción).</summary>
    public void RegistrarLlegada(Guid pedidoId, Guid mesaId)
    {
        ExigirActiva("registrar su llegada");
        Estado = EstadoReserva.Atendida;
        PedidoId = pedidoId;
        MesaId = mesaId;
    }

    private void ExigirActiva(string accion)
    {
        if (!EstaActiva)
        {
            throw new ReglaDominioException($"La reserva está {Estado}: ya no se puede {accion}.");
        }
    }

    private void Aplicar(DatosReserva datos, DateTime ahora)
    {
        if (datos.Inicio <= ahora)
        {
            throw new ReglaDominioException("La reserva debe ser para una fecha y hora futuras.");
        }

        var minutos = (datos.Fin - datos.Inicio).TotalMinutes;
        if (minutos < DuracionMinima || minutos > DuracionMaxima)
        {
            throw new ReglaDominioException($"Una reserva dura entre {DuracionMinima} y {DuracionMaxima} minutos.");
        }

        if (datos.Personas is < 1 or > MaximoPersonas)
        {
            throw new ReglaDominioException($"Una reserva es para 1 a {MaximoPersonas} personas.");
        }

        if (datos.MesaId is not null && datos.CapacidadMesa is { } capacidad && datos.Personas > capacidad)
        {
            throw new ReglaDominioException(
                $"La mesa es para {capacidad} personas: elige otra o reserva sin mesa y júntalas al llegar.");
        }

        ClienteId = datos.ClienteId;
        Inicio = datos.Inicio;
        Fin = datos.Fin;
        Personas = datos.Personas;
        MesaId = datos.MesaId;
        Nota = string.IsNullOrWhiteSpace(datos.Nota) ? null : datos.Nota.Trim();
    }
}
