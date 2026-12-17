using System.Collections.Concurrent;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.IntegrationTests.Infraestructura;

/// <summary>
/// Consulta DNI/RUC programable para los tests. Se programa POR NÚMERO (cada test usa números propios, la caché es
/// global): sin programación, encuentra todo como ConsultaDocumentosFalsa. Cuenta las llamadas para verificar la caché.
/// </summary>
public sealed class ConsultaDocumentosDePrueba : IConsultaDocumentos
{
    private readonly ConcurrentDictionary<string, Func<ResultadoConsulta>> _programado = new();

    public ConcurrentDictionary<string, int> Llamadas { get; } = new();

    public void Responder(string numero, DatosDocumento datos) => _programado[numero] = () => ResultadoConsulta.Encontrado(datos);

    public void NoExiste(string numero) => _programado[numero] = ResultadoConsulta.NoExiste;

    public void SinRespuesta(string numero) => _programado[numero] = () => ResultadoConsulta.SinRespuesta("Tiempo de espera agotado (prueba)");

    public void Lanzar(string numero) => _programado[numero] = () => throw new HttpRequestException("Proveedor caído (prueba)");

    public int LlamadasA(string numero) => Llamadas.GetValueOrDefault(numero);

    public Task<ResultadoConsulta> ConsultarAsync(TipoDocumentoCliente tipo, string numero, CancellationToken ct)
    {
        Llamadas.AddOrUpdate(numero, 1, (_, n) => n + 1);
        if (_programado.TryGetValue(numero, out var respuesta))
        {
            return Task.FromResult(respuesta());
        }

        return Task.FromResult(ResultadoConsulta.Encontrado(tipo == TipoDocumentoCliente.RUC
            ? new DatosDocumento($"EMPRESA {numero} S.A.C.", "AV. DE PRUEBA 123, LIMA", "ACTIVO", "HABIDO")
            : new DatosDocumento($"PERSONA {numero}", null, null, null)));
    }

    // ---------- Números válidos y distintos para cada test ----------

    private static int _ultimo;

    /// <summary>Un RUC válido (con su verificador) que ningún otro test usa.</summary>
    public static string NuevoRuc()
    {
        var base10 = $"206{Interlocked.Increment(ref _ultimo):D7}";
        int[] pesos = [5, 4, 3, 2, 7, 6, 5, 4, 3, 2];
        var verificador = (11 - (base10.Select((c, i) => (c - '0') * pesos[i]).Sum() % 11)) switch { 10 => 0, 11 => 1, var d => d };
        return base10 + verificador;
    }

    /// <summary>Un DNI que ningún otro test usa.</summary>
    public static string NuevoDni() => $"7{Interlocked.Increment(ref _ultimo):D7}";
}
