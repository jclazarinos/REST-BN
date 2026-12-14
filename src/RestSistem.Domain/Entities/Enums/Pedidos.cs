namespace RestSistem.Domain.Entities;

// Se guardan como texto en la BD (HasConversion<string>): renombrar un valor exige migración de datos.

public enum TipoPedido
{
    Salon,
    ParaLlevar,
    Delivery,
}

/// <summary>Abierto → PorCobrar → Pagado · Cancelado. Pagado lo pone el módulo Caja.</summary>
public enum EstadoPedido
{
    Abierto,
    PorCobrar,
    Pagado,
    Cancelado,
}

/// <summary>Cómo se repartirá la cuenta al cobrar (lo usa Caja).</summary>
public enum ModoDivision
{
    Unica,
    PorItems,
    PartesIguales,
    Montos,
}

/// <summary>Pendiente → EnPreparacion → Listo → Entregado · Cancelado.</summary>
public enum EstadoCocina
{
    Pendiente,
    EnPreparacion,
    Listo,
    Entregado,
    Cancelado,
}
