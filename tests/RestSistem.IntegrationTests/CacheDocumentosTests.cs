using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// RN-51: el upsert atómico de la caché contra un PostgreSQL real (el ON CONFLICT solo se puede probar con la BD).
/// Cada test usa un RUC distinto, porque la caché es global y la BD se comparte entre tests.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class CacheDocumentosTests(ApiFactory api)
{
    private static readonly DateTime Ahora = DateTime.UtcNow;

    /// <summary>RUC válidos (verificador correcto) distintos para cada test.</summary>
    private static string RucValido(string base10)
    {
        int[] pesos = [5, 4, 3, 2, 7, 6, 5, 4, 3, 2];
        var verificador = (11 - (base10.Select((c, i) => (c - '0') * pesos[i]).Sum() % 11)) switch { 10 => 0, 11 => 1, var d => d };
        return base10 + verificador;
    }

    private async Task GuardarAsync(DocumentoConsultado documento)
    {
        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ICacheDocumentos>().GuardarAsync(documento, CancellationToken.None);
    }

    private Task<List<DocumentoConsultado>> FilasAsync(string ruc) =>
        api.ConDbAsync(db => db.DocumentosConsultados.AsNoTracking()
            .Where(d => d.TipoDoc == TipoDocumentoCliente.RUC && d.Numero == ruc).ToListAsync());

    private static DocumentoConsultado Consulta(string ruc, string condicion, DateTime cuando) =>
        DocumentoConsultado.Registrar(TipoDocumentoCliente.RUC, ruc, new DatosDocumento("EMPRESA SAC", "AV. LIMA 1", "ACTIVO", condicion), cuando);

    [Fact]
    public async Task Guardar_inserta_y_volver_a_guardar_actualiza_la_misma_fila()
    {
        var ruc = RucValido("2070000001");
        await GuardarAsync(Consulta(ruc, "HABIDO", Ahora.AddDays(-10)));
        var original = Assert.Single(await FilasAsync(ruc));

        await GuardarAsync(Consulta(ruc, "NO HABIDO", Ahora));

        var actualizada = Assert.Single(await FilasAsync(ruc));
        Assert.Equal(original.Id, actualizada.Id);              // misma fila
        Assert.Equal("NO HABIDO", actualizada.Condicion);
        Assert.True(actualizada.ConsultadoEn > original.ConsultadoEn);
        Assert.NotNull(actualizada.ActualizadoEn);
    }

    [Fact]
    public async Task Consultas_simultaneas_del_mismo_ruc_no_chocan()
    {
        var ruc = RucValido("2070000002");

        // Diez cajeros guardan el mismo RUC a la vez: con "buscar y Add" chocarían con el índice único.
        await Task.WhenAll(Enumerable.Range(0, 10).Select(i => GuardarAsync(Consulta(ruc, "HABIDO", Ahora.AddSeconds(i)))));

        Assert.Single(await FilasAsync(ruc));
    }
}
