using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// La empresa que emite los comprobantes de todas las sedes: un solo RUC (las series siguen por local, RN-89).
/// RN-128: una sola fila. Cada local aporta su dirección de establecimiento y su código SUNAT (ver <see cref="Local"/>).
/// RN-127: al emitir, el comprobante copia estos datos; cambiarlos después no altera lo ya emitido.
/// </summary>
public class Empresa : Entidad
{
    public const int RucLength = 11;
    public const int RazonSocialMaxLength = 200;
    public const int NombreComercialMaxLength = 100;
    public const int DomicilioFiscalMaxLength = 250;

    /// <summary>RN-92: 11 dígitos con su verificador (lo valida el request).</summary>
    public required string Ruc { get; set; }

    public required string RazonSocial { get; set; }

    /// <summary>El nombre con el que se conoce el restaurante, si difiere de la razón social.</summary>
    public string? NombreComercial { get; set; }

    public required string DomicilioFiscal { get; set; }
}
