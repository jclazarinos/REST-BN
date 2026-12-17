namespace RestSistem.Domain.Entities;

// Se guarda como texto en la BD (HasConversion<string>): renombrar un valor exige migración de datos.

/// <summary>
/// RN-109: Pendiente → Confirmada; Pendiente o Confirmada → Atendida (llegó), Cancelada o NoAsistio. Las tres últimas
/// son finales. Solo Pendiente y Confirmada ocupan su mesa (RN-108).
/// </summary>
public enum EstadoReserva
{
    Pendiente,
    Confirmada,
    Atendida,
    Cancelada,
    NoAsistio,
}
