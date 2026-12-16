namespace RestSistem.Domain.Entities;

// Se guarda como texto en la BD (HasConversion<string>): renombrar un valor exige migración de datos.

/// <summary>
/// RN-74: Pendiente → EnCamino → Entregado | Fallido, solo hacia adelante.
/// Pendiente → Cancelada solo cuando se cancela su pedido. Entregado, Fallido y Cancelada son finales.
/// </summary>
public enum EstadoEntrega
{
    Pendiente,
    EnCamino,
    Entregado,
    Fallido,
    Cancelada,
}
