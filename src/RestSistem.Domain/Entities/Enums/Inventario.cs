namespace RestSistem.Domain.Entities;

// Se guardan como texto en la BD (HasConversion<string>): renombrar un valor exige migración de datos.

/// <summary>En qué se mide un insumo. Las cantidades van siempre en esta unidad (2 kg de carne = 2000 Gramo).</summary>
public enum UnidadInsumo
{
    Gramo,
    Mililitro,
    Unidad,
}

/// <summary>RN-155: por qué cambió el stock.</summary>
public enum TipoMovimiento
{
    Compra,
    Venta,
    Merma,
    Ajuste,

    /// <summary>RN-161: deshace la venta de un plato anulado. Si ya estaba preparado, va seguida de su Merma.</summary>
    Anulacion,
}
