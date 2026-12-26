using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>Una sede del restaurante. Casi todo lo operativo (mesas, pedidos, caja) pertenece a un local.</summary>
public class Local : Entidad
{
    public const int NombreMaxLength = 100;
    public const int DireccionMaxLength = 250;
    public const int TelefonoMaxLength = 20;
    public const int CodigoSunatMaxLength = 4;

    public required string Nombre { get; set; }

    /// <summary>También es la dirección del establecimiento en los comprobantes.</summary>
    public required string Direccion { get; set; }

    public string? Telefono { get; set; }

    /// <summary>Código de establecimiento anexo ante SUNAT (p. ej. "0001").</summary>
    public string? CodigoSunat { get; set; }

    /// <summary>Funcionalidad encendida o apagada para esta sede.</summary>
    public bool DeliveryHabilitado { get; set; }

    /// <summary>Funcionalidad encendida o apagada para esta sede (fase 2).</summary>
    public bool ReservasHabilitadas { get; set; }

    /// <summary>
    /// RN-162: hay alguien en cocina que marca los platos en una pantalla. Apagada (lo normal), la comanda solo se imprime y
    /// los platos nacen Listo, para que el mozo entregue sin esperar una marca que nadie pondrá.
    /// </summary>
    public bool PantallaCocina { get; set; }

    public bool Activo { get; set; } = true;
}