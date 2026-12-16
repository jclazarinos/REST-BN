namespace RestSistem.Domain.Entities;

// Se guardan como texto en la BD (HasConversion<string>): renombrar un valor exige migración de datos.

/// <summary>NotaVenta es interna (no va a SUNAT, RN-49); Boleta y Factura son electrónicas.</summary>
public enum TipoComprobante
{
    NotaVenta,
    Boleta,
    Factura,
}

/// <summary>Documento del cliente. Ninguno = "Clientes varios" (solo nota de venta o boleta de menos de S/ 700, RN-88).</summary>
public enum TipoDocumentoCliente
{
    Ninguno,
    DNI,
    RUC,
    CE,
}

/// <summary>RN-48: un comprobante solo pasa de Emitido a Anulado.</summary>
public enum EstadoComprobante
{
    Emitido,
    Anulado,
}

/// <summary>Pendiente: aún sin respuesta de SUNAT (se reenvía, RN-90). Null en una nota de venta.</summary>
public enum EstadoSunat
{
    Pendiente,
    Aceptado,
    Rechazado,
}

/// <summary>Qué se envió en un intento (RN-50).</summary>
public enum OperacionSunat
{
    Emision,
    Baja,
}
