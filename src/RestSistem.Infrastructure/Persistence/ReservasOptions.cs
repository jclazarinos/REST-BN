namespace RestSistem.Infrastructure.Persistence;

/// <summary>Sección "Reservas" de la configuración.</summary>
public sealed class ReservasOptions
{
    public const string Seccion = "Reservas";

    /// <summary>RN-108: cuánto ocupa una reserva su mesa si el pedido de reserva no lo indica (30 a 360).</summary>
    public int DuracionMinutos { get; set; } = 120;
}
