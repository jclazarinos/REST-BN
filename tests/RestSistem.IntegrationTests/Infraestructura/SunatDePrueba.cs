using System.Collections.Concurrent;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.IntegrationTests.Infraestructura;

/// <summary>Cómo responde el SUNAT de prueba al siguiente envío de un local.</summary>
public enum RespuestaSunat
{
    Aceptar,
    Rechazar,
    SinRespuesta,
    Lanzar,
}

/// <summary>
/// SUNAT programable para los tests de integración. Se programa POR LOCAL (cada test usa su propio local), así los
/// tests no se pisan: sin programación, acepta todo como FacturacionFalsa. Anota cada llamada para poder verificarlas.
/// </summary>
public sealed class SunatDePrueba : IFacturacionElectronica
{
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<RespuestaSunat>> _programado = new();

    public ConcurrentBag<(Guid LocalId, string Numero, OperacionSunat Operacion)> Llamadas { get; } = [];

    public string Entorno => "Beta";

    /// <summary>Las próximas respuestas para los envíos de ese local, en orden; después vuelve a aceptar.</summary>
    public void Programar(Guid localId, params RespuestaSunat[] respuestas)
    {
        var cola = _programado.GetOrAdd(localId, _ => new ConcurrentQueue<RespuestaSunat>());
        foreach (var r in respuestas)
        {
            cola.Enqueue(r);
        }
    }

    public Task<ResultadoEnvio> EmitirAsync(Comprobante comprobante, CancellationToken ct) =>
        Responder(comprobante, OperacionSunat.Emision);

    public Task<ResultadoEnvio> ComunicarBajaAsync(Comprobante comprobante, CancellationToken ct) =>
        Responder(comprobante, OperacionSunat.Baja);

    private Task<ResultadoEnvio> Responder(Comprobante comprobante, OperacionSunat operacion)
    {
        Llamadas.Add((comprobante.LocalId, comprobante.Numero, operacion));

        var respuesta = _programado.TryGetValue(comprobante.LocalId, out var cola) && cola.TryDequeue(out var r)
            ? r
            : RespuestaSunat.Aceptar;

        var solicitud = $$"""{"numero":"{{comprobante.Numero}}","operacion":"{{operacion}}"}""";
        return respuesta switch
        {
            RespuestaSunat.Aceptar => Task.FromResult(new ResultadoEnvio(EstadoSunat.Aceptado, "0", "Aceptado (prueba)",
                solicitud, """{"codigo":"0"}""", $"https://sunat-de-prueba/{comprobante.Numero}.pdf", "HASHDEPRUEBA")),
            RespuestaSunat.Rechazar => Task.FromResult(new ResultadoEnvio(EstadoSunat.Rechazado, "2017",
                "El número de RUC del receptor no existe (prueba)", solicitud, """{"codigo":"2017"}""", null, null)),
            RespuestaSunat.SinRespuesta => Task.FromResult(ResultadoEnvio.SinRespuesta(solicitud, "Tiempo de espera agotado (prueba)")),
            _ => throw new HttpRequestException("No se pudo conectar con el proveedor (prueba)."),
        };
    }
}
