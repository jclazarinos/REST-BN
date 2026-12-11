using System.Net;
using System.Net.Http.Json;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Locales;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>CU-06 Gestionar locales · RN-12 (nombre único) · RN-15 (local inactivo) · RN-16 (no se borran).</summary>
[Collection(ApiCollection.Nombre)]
public sealed class LocalesTests(ApiFactory api)
{
    private const string Ruta = "/api/locales";

    private static object Local(string nombre, bool activo = true, string? codigoSunat = "0002") =>
        new { nombre, direccion = "Av. Larco 345, Miraflores", telefono = "014445555", codigoSunat, deliveryHabilitado = true, activo };

    [Fact]
    public async Task Crear_como_super_admin_devuelve_201_con_location()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var nombre = Json.Unico("Sede Miraflores");

        var resp = await client.PostAsJsonAsync(Ruta, Local(nombre));

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        Assert.NotNull(resp.Headers.Location);
        var creado = await resp.Content.ReadFromJsonAsync<LocalDto>(Json.Opciones);
        Assert.Equal(nombre, creado!.Nombre);
        Assert.True(creado.DeliveryHabilitado);
        Assert.True(creado.Activo);
    }

    [Fact]
    public async Task Crear_sin_token_devuelve_401()
    {
        var resp = await api.CreateClient().PostAsJsonAsync(Ruta, Local(Json.Unico("Sede")));
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Administrador_de_local_no_gestiona_locales_403()
    {
        // locales.gestionar es de los dueños: el rol base "Administrador de local" no lo tiene.
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");

        Assert.Equal(HttpStatusCode.Forbidden, (await adminLocal.GetAsync(Ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await adminLocal.PostAsJsonAsync(Ruta, Local(Json.Unico("Sede")))).StatusCode);
    }

    [Fact]
    public async Task Crear_con_codigo_sunat_invalido_devuelve_400()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var resp = await client.PostAsJsonAsync(Ruta, Local(Json.Unico("Sede"), codigoSunat: "12A"));
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Crear_nombre_duplicado_sin_importar_mayusculas_devuelve_409()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var nombre = Json.Unico("Sede Surco");
        (await client.PostAsJsonAsync(Ruta, Local(nombre))).EnsureSuccessStatusCode();

        var resp = await client.PostAsJsonAsync(Ruta, Local(nombre.ToUpperInvariant()));

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Obtener_y_actualizar_inexistente_devuelven_404()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Ruta}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"{Ruta}/{id}", Local(Json.Unico("Sede")))).StatusCode);
    }

    [Fact]
    public async Task Actualizar_y_filtrar_solo_activos()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var prefijo = Json.Unico("Sede Filtro");
        var crear = await client.PostAsJsonAsync(Ruta, Local($"{prefijo} A"));
        var local = await crear.Content.ReadFromJsonAsync<LocalDto>(Json.Opciones);
        (await client.PostAsJsonAsync(Ruta, Local($"{prefijo} B"))).EnsureSuccessStatusCode();

        var put = await client.PutAsJsonAsync($"{Ruta}/{local!.Id}", Local($"{prefijo} A", activo: false));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var actualizado = await put.Content.ReadFromJsonAsync<LocalDto>(Json.Opciones);
        Assert.False(actualizado!.Activo);
        Assert.NotNull(actualizado.ActualizadoEn);

        var todos = await client.GetFromJsonAsync<ResultadoPaginado<LocalDto>>($"{Ruta}?buscar={Uri.EscapeDataString(prefijo)}", Json.Opciones);
        var activos = await client.GetFromJsonAsync<ResultadoPaginado<LocalDto>>($"{Ruta}?buscar={Uri.EscapeDataString(prefijo)}&soloActivos=true", Json.Opciones);
        Assert.Equal(2, todos!.Total);
        Assert.Equal(1, activos!.Total);
    }

    [Fact]
    public async Task No_existe_DELETE_un_local_se_desactiva()
    {
        // RN-16: un local tiene historia (ventas, cierres); no hay endpoint de borrado.
        var client = await api.CrearClienteAutenticadoAsync();
        var resp = await client.DeleteAsync($"{Ruta}/{await api.CrearLocalAsync()}");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, resp.StatusCode);
    }

    [Fact]
    public async Task Local_desactivado_saca_a_su_personal_del_login()
    {
        // RN-15: quien solo trabaja en un local inactivo se queda sin locales disponibles → 403.
        var client = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync();
        var email = await api.CrearPersonalAsync("Mesero", localId);
        var local = await client.GetFromJsonAsync<LocalDto>($"{Ruta}/{localId}", Json.Opciones);

        (await client.PutAsJsonAsync($"{Ruta}/{localId}", Local(local!.Nombre, activo: false))).EnsureSuccessStatusCode();
        var login = await api.CreateClient().PostAsJsonAsync("/api/auth/login", new { email, password = ApiFactory.PasswordPersonal });

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
    }
}
