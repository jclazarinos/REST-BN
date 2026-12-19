using System.Net;
using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Empresas;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// CU-63 · RN-128 (una sola empresa) · RN-92 (RUC con verificador). La empresa es UNA fila para toda la BD que comparten
/// los tests: cada test deja la tabla como la necesita (los de esta colección corren uno tras otro).
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class EmpresaTests(ApiFactory api)
{
    private const string Ruta = "/api/empresa";

    /// <summary>RUC válidos (11 dígitos con su verificador módulo 11).</summary>
    public const string RucValido = "20131312955";
    public const string OtroRucValido = "20600000005";

    public static object Datos(string ruc = RucValido, string razonSocial = "Restaurantes del Sur SAC") => new
    {
        ruc,
        razonSocial,
        nombreComercial = "El Fogón",
        domicilioFiscal = "Av. Arequipa 100, Lima",
    };

    private Task SinEmpresaAsync() => api.ConDbAsync(db => db.Empresas.ExecuteDeleteAsync());

    [Fact]
    public async Task Empresa_sin_configurar_404()
    {
        await SinEmpresaAsync();
        var duenio = await api.CrearClienteAutenticadoAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await duenio.GetAsync(Ruta)).StatusCode);
    }

    [Fact]
    public async Task Guardar_empresa_la_crea_y_despues_la_actualiza()
    {
        await SinEmpresaAsync();
        var duenio = await api.CrearClienteAutenticadoAsync();

        var creada = await LeerAsync(await duenio.PutAsJsonAsync(Ruta, Datos()));
        Assert.Equal(RucValido, creada.Ruc);
        Assert.Equal("El Fogón", creada.NombreComercial);

        var actualizada = await LeerAsync(await duenio.PutAsJsonAsync(Ruta, new
        {
            ruc = OtroRucValido,
            razonSocial = "  Fogón Peruano SAC ",
            nombreComercial = "   ",
            domicilioFiscal = "Jr. Unión 200, Lima",
        }));

        Assert.Equal(creada.Id, actualizada.Id); // la misma fila (RN-128)
        Assert.Equal(OtroRucValido, actualizada.Ruc);
        Assert.Equal("Fogón Peruano SAC", actualizada.RazonSocial);
        Assert.Null(actualizada.NombreComercial);
        Assert.Equal(1, await api.ConDbAsync(db => db.Empresas.CountAsync()));
        var leida = await LeerAsync(await duenio.GetAsync(Ruta));
        Assert.Equal((actualizada.Id, actualizada.Ruc, actualizada.RazonSocial, actualizada.DomicilioFiscal),
            (leida.Id, leida.Ruc, leida.RazonSocial, leida.DomicilioFiscal));
    }

    [Fact]
    public async Task La_base_de_datos_no_acepta_una_segunda_empresa()
    {
        await SinEmpresaAsync();
        var duenio = await api.CrearClienteAutenticadoAsync();
        await LeerAsync(await duenio.PutAsJsonAsync(Ruta, Datos()));

        // Como si dos dueños la crearan a la vez: el índice ux_empresa_unica rechaza la segunda fila.
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => api.ConDbAsync(async db =>
        {
            db.Empresas.Add(new Domain.Entities.Empresa
            {
                Ruc = OtroRucValido, RazonSocial = "Otra SAC", DomicilioFiscal = "Calle 1, Lima",
            });
            return await db.SaveChangesAsync();
        }));
        Assert.Contains("ux_empresa_unica", error.InnerException?.Message);
    }

    [Theory]
    [InlineData("20131312954")] // verificador incorrecto
    [InlineData("2013131295")] // 10 dígitos
    [InlineData("30131312955")] // no empieza con 10, 15, 17 o 20
    public async Task RUC_con_verificador_incorrecto_400(string ruc)
    {
        var duenio = await api.CrearClienteAutenticadoAsync();

        var resp = await duenio.PutAsJsonAsync(Ruta, Datos(ruc));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Sin_razon_social_ni_domicilio_400()
    {
        var duenio = await api.CrearClienteAutenticadoAsync();

        var resp = await duenio.PutAsJsonAsync(Ruta, new { ruc = RucValido, razonSocial = "", domicilioFiscal = "" });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Sin_locales_gestionar_403_y_sin_sesion_401()
    {
        var cajero = await api.CrearClientePersonalAsync("Cajero");
        var administradorDeLocal = await api.CrearClientePersonalAsync("Administrador de local");

        Assert.Equal(HttpStatusCode.Forbidden, (await cajero.GetAsync(Ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await administradorDeLocal.PutAsJsonAsync(Ruta, Datos())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync(Ruta)).StatusCode);
    }

    private static async Task<EmpresaDto> LeerAsync(HttpResponseMessage resp)
    {
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<EmpresaDto>(Json.Opciones))!;
    }
}
