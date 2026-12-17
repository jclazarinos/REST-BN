namespace RestSistem.Domain.Entities;

// Se guardan como texto en la BD (HasConversion<string>): renombrar un valor exige migración de datos.

/// <summary>Porcentaje sobre el subtotal (0 &lt; valor ≤ 100) o monto fijo en soles con tope en el subtotal (RN-105).</summary>
public enum TipoDescuento
{
    Porcentaje,
    MontoFijo,
}

/// <summary>RN-55. Clientes: cualquier cliente registrado (incluidos colaboradores). Colaboradores: solo ellos.</summary>
public enum PublicoPromocion
{
    Todos,
    Clientes,
    Colaboradores,
}
