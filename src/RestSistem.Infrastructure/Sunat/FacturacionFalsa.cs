using System.Security.Cryptography;
using System.Text.Json;

using Microsoft.Extensions.Options;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Sunat;

/// <summary>Configuración de SUNAT (sección "Sunat"). El proveedor real y su token llegan cuando se elija (variables de entorno).</summary>
public sealed class SunatOptions
{
    public const string Seccion = "Sunat";

    /// <summary>Beta o Produccion.</summary>
    public string Entorno { get; set; } = "Beta";

    /// <summary>Falso (por defecto: no sale a internet). Otro valor exige implementar ese proveedor.</summary>
    public string Proveedor { get; set; } = ProveedorFalso;

    public const string ProveedorFalso = "Falso";
}

/// <summary>
/// SUNAT de mentira para desarrollo y tests: no sale a internet y acepta todo. Arma una solicitud y una respuesta JSON
/// parecidas a las de un proveedor real, para que la bitácora (RN-50) y el flujo completo se puedan ver funcionando.
/// </summary>
internal sealed class FacturacionFalsa(IOptions<SunatOptions> opciones) : IFacturacionElectronica
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Entorno => opciones.Value.Entorno;

    public Task<ResultadoEnvio> EmitirAsync(Comprobante comprobante, CancellationToken ct)
    {
        var solicitud = JsonSerializer.Serialize(new
        {
            operacion = "emision",
            tipo = comprobante.Tipo.ToString(),
            numero = comprobante.Numero,
            cliente = new { tipoDoc = comprobante.ClienteTipoDoc.ToString(), numDoc = comprobante.ClienteNumDoc, nombre = comprobante.ClienteNombre },
            opGravada = comprobante.OpGravada,
            igv = comprobante.Igv,
            descuento = comprobante.Descuento,
            total = comprobante.Total,
            lineas = comprobante.Detalles.Select(d => new { d.Descripcion, d.Cantidad, d.PrecioUnitario, d.Total }),
        }, Json);

        var hash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(solicitud)))[..28];
        var mensaje = $"La {comprobante.Tipo} {comprobante.Numero} ha sido aceptada (facturación falsa).";
        var respuesta = JsonSerializer.Serialize(new { codigo = "0", mensaje, hash }, Json);

        return Task.FromResult(new ResultadoEnvio(
            EstadoSunat.Aceptado, "0", mensaje, solicitud, respuesta,
            $"https://facturacion-falsa.local/{comprobante.Numero}.pdf", hash));
    }

    public Task<ResultadoEnvio> ComunicarBajaAsync(Comprobante comprobante, CancellationToken ct)
    {
        var solicitud = JsonSerializer.Serialize(new { operacion = "baja", numero = comprobante.Numero, motivo = comprobante.MotivoAnulacion }, Json);
        var mensaje = $"Baja de {comprobante.Numero} aceptada (facturación falsa).";
        return Task.FromResult(new ResultadoEnvio(
            EstadoSunat.Aceptado, "0", mensaje, solicitud, JsonSerializer.Serialize(new { codigo = "0", mensaje }, Json), null, null));
    }
}
