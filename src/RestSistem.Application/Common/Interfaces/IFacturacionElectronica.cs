using RestSistem.Domain.Entities;

namespace RestSistem.Application.Common.Interfaces;

/// <summary>
/// SUNAT a través de un proveedor OSE/PSE. Application solo conoce esta interfaz; Infrastructure trae la implementación
/// (FacturacionFalsa en desarrollo y tests; el proveedor real, cuando se elija). Contrato: no lanza por fallas de
/// comunicación, devuelve <see cref="ResultadoEnvio.SinRespuesta"/>; aun así, el servicio se protege (RN-90).
/// </summary>
public interface IFacturacionElectronica
{
    /// <summary>Beta o Produccion.</summary>
    string Entorno { get; }

    Task<ResultadoEnvio> EmitirAsync(Comprobante comprobante, CancellationToken ct);

    Task<ResultadoEnvio> ComunicarBajaAsync(Comprobante comprobante, CancellationToken ct);
}
