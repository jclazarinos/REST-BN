using System.Net;
using System.Net.Http.Json;

using Microsoft.Extensions.DependencyInjection;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Documentos;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// CU-38 Consultar DNI o RUC · RN-51 (caché y vigencia), RN-52 (alertas), RN-53 (datos mínimos), RN-92 (formato y
/// verificador), RN-94 (proveedor caído). Cada test usa números propios: la caché es global y la BD se comparte.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class DocumentosTests(ApiFactory api)
{
    private const string Ruta = "/api/documentos";

    private Task<HttpClient> CajeroAsync() => api.CrearClientePersonalAsync("Cajero");

    private static async Task<DocumentoConsultadoDto> LeerAsync(HttpResponseMessage resp)
    {
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<DocumentoConsultadoDto>(Json.Opciones))!;
    }

    [Fact]
    public async Task Consultar_ruc_200_y_la_segunda_vez_sale_de_la_cache()
    {
        var cajero = await CajeroAsync();
        var ruc = ConsultaDocumentosDePrueba.NuevoRuc();

        var primera = await LeerAsync(await cajero.GetAsync($"{Ruta}/RUC/{ruc}"));
        var segunda = await LeerAsync(await cajero.GetAsync($"{Ruta}/RUC/{ruc}"));

        Assert.False(primera.DesdeCache);
        Assert.Equal("AV. DE PRUEBA 123, LIMA", primera.Direccion);
        Assert.Empty(primera.Alertas);
        Assert.True(segunda.DesdeCache);
        Assert.Equal(primera.Nombre, segunda.Nombre);
        Assert.Equal(1, api.Documentos.LlamadasA(ruc)); // la segunda no pagó otra consulta
    }

    [Fact]
    public async Task Consultar_dni_200_solo_con_nombre()
    {
        var cajero = await CajeroAsync();
        var dni = ConsultaDocumentosDePrueba.NuevoDni();
        api.Documentos.Responder(dni, new DatosDocumento("ANA PÉREZ", "Jr. Privado 123", "ACTIVO", "HABIDO")); // el proveedor trae de más

        var consulta = await LeerAsync(await cajero.GetAsync($"{Ruta}/DNI/{dni}"));

        Assert.Equal("ANA PÉREZ", consulta.Nombre);
        Assert.Null(consulta.Direccion); // RN-53: de un DNI, solo el nombre
        Assert.Null(consulta.Condicion);
    }

    [Fact]
    public async Task Ruc_vencido_se_vuelve_a_consultar_y_ahora_no_habido_trae_alerta()
    {
        var cajero = await CajeroAsync();
        var ruc = ConsultaDocumentosDePrueba.NuevoRuc();
        await using (var scope = api.Services.CreateAsyncScope())
        {
            // Una consulta de hace 10 días: un RUC vale 7 (RN-51).
            await scope.ServiceProvider.GetRequiredService<ICacheDocumentos>().GuardarAsync(
                DocumentoConsultado.Registrar(TipoDocumentoCliente.RUC, ruc,
                    new DatosDocumento("EMPRESA VIEJA SAC", "AV. 1", "ACTIVO", "HABIDO"), DateTime.UtcNow.AddDays(-10)),
                CancellationToken.None);
        }

        api.Documentos.Responder(ruc, new DatosDocumento("EMPRESA NUEVA SAC", "AV. 2", "ACTIVO", "NO HABIDO"));

        var consulta = await LeerAsync(await cajero.GetAsync($"{Ruta}/RUC/{ruc}"));

        Assert.False(consulta.DesdeCache);
        Assert.Equal("EMPRESA NUEVA SAC", consulta.Nombre);
        Assert.Contains(consulta.Alertas, a => a.Contains("NO HABIDO")); // RN-52: avisa, no bloquea
        Assert.Equal(1, api.Documentos.LlamadasA(ruc));

        var desdeCache = await LeerAsync(await cajero.GetAsync($"{Ruta}/RUC/{ruc}"));
        Assert.Equal("EMPRESA NUEVA SAC", desdeCache.Nombre); // la fila se actualizó
    }

    [Fact]
    public async Task Proveedor_caido_con_cache_vencida_la_devuelve_desactualizada()
    {
        var cajero = await CajeroAsync();
        var ruc = ConsultaDocumentosDePrueba.NuevoRuc();
        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ICacheDocumentos>().GuardarAsync(
                DocumentoConsultado.Registrar(TipoDocumentoCliente.RUC, ruc,
                    new DatosDocumento("EMPRESA SAC", "AV. 1", "ACTIVO", "HABIDO"), DateTime.UtcNow.AddDays(-30)),
                CancellationToken.None);
        }

        api.Documentos.Lanzar(ruc);

        var consulta = await LeerAsync(await cajero.GetAsync($"{Ruta}/RUC/{ruc}"));
        Assert.True(consulta.Desactualizado);
        Assert.Equal("EMPRESA SAC", consulta.Nombre);
    }

    [Fact]
    public async Task Proveedor_caido_sin_cache_503_y_documento_inexistente_404()
    {
        var cajero = await CajeroAsync();
        var caido = ConsultaDocumentosDePrueba.NuevoRuc();
        var inexistente = ConsultaDocumentosDePrueba.NuevoDni();
        api.Documentos.SinRespuesta(caido);
        api.Documentos.NoExiste(inexistente);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await cajero.GetAsync($"{Ruta}/RUC/{caido}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cajero.GetAsync($"{Ruta}/DNI/{inexistente}")).StatusCode);

        // No se guardó nada: la próxima vez vuelve a consultar.
        await cajero.GetAsync($"{Ruta}/DNI/{inexistente}");
        Assert.Equal(2, api.Documentos.LlamadasA(inexistente));
    }

    [Theory]
    [InlineData("RUC/20131312954")] // verificador incorrecto
    [InlineData("RUC/2013131295")]
    [InlineData("DNI/4567891")]     // 7 dígitos
    [InlineData("CE/ABC123")]       // solo DNI y RUC
    [InlineData("PASAPORTE/123")]   // tipo desconocido
    public async Task Formato_invalido_400_sin_gastar_una_consulta(string ruta)
    {
        var cajero = await CajeroAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await cajero.GetAsync($"{Ruta}/{ruta}")).StatusCode);
        Assert.Equal(0, api.Documentos.LlamadasA(ruta.Split('/')[1]));
    }

    [Fact]
    public async Task Mesero_no_consulta_403_y_sin_token_401()
    {
        var mesero = await api.CrearClientePersonalAsync("Mesero");
        Assert.Equal(HttpStatusCode.Forbidden, (await mesero.GetAsync($"{Ruta}/RUC/20131312955")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync($"{Ruta}/RUC/20131312955")).StatusCode);
    }
}
