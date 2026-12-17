namespace RestSistem.Domain.Entities;

// Se guardan como texto en la BD (HasConversion<string>): renombrar un valor exige migración de datos.

/// <summary>RN-83: Pagada cuando sus pagos suman su monto.</summary>
public enum EstadoCuenta
{
    Pendiente,
    Pagada,
}

/// <summary>Solo Efectivo entra al cuadre de la caja física (RN-44).</summary>
public enum MetodoPago
{
    Efectivo,
    Tarjeta,
    Yape,
    Plin,
    Transferencia,
}
