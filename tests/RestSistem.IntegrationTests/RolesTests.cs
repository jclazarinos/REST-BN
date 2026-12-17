using System.Net;
using System.Net.Http.Json;

using RestSistem.Application.Roles;
using RestSistem.Domain.Seguridad;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>CU-07 Gestionar roles y permisos · RN-10 (rol base) · RN-11 (rol en uso) · RN-12 (nombre único).</summary>
[Collection(ApiCollection.Nombre)]
public sealed class RolesTests(ApiFactory api)
{
    private const string Ruta = "/api/roles";

    private static object Rol(string nombre, params string[] permisos) =>
        new { nombre, descripcion = "Rol de prueba", permisos };

    private async Task<RolDto> CrearRolAsync(HttpClient client, params string[] permisos)
    {
        var resp = await client.PostAsJsonAsync(Ruta, Rol(Json.Unico("Rol"), permisos));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<RolDto>(Json.Opciones))!;
    }

    [Fact]
    public async Task Catalogo_de_permisos_es_el_del_codigo()
    {
        var client = await api.CrearClienteAutenticadoAsync();

        var catalogo = await client.GetFromJsonAsync<List<PermisoDto>>("/api/permisos", Json.Opciones);

        Assert.Equal(Permisos.Catalogo.Select(p => p.Codigo).Order(), catalogo!.Select(p => p.Codigo).Order());
    }

    [Fact]
    public async Task Crear_con_permisos_devuelve_201_con_location()
    {
        var client = await api.CrearClienteAutenticadoAsync();

        var resp = await client.PostAsJsonAsync(Ruta, Rol(Json.Unico("Barista"), Permisos.PedidosCrear, Permisos.CocinaVer));

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        Assert.NotNull(resp.Headers.Location);
        var rol = await resp.Content.ReadFromJsonAsync<RolDto>(Json.Opciones);
        Assert.Equal([Permisos.CocinaVer, Permisos.PedidosCrear], rol!.Permisos);
        Assert.False(rol.EsSistema);
        Assert.Equal(0, rol.Asignaciones);
    }

    [Fact]
    public async Task Crear_sin_token_devuelve_401()
    {
        var resp = await api.CreateClient().PostAsJsonAsync(Ruta, Rol(Json.Unico("Rol")));
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Administrador_de_local_no_gestiona_roles_403()
    {
        // roles.gestionar es de los dueños: un admin de sede no cambia qué puede hacer cada rol.
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");

        Assert.Equal(HttpStatusCode.Forbidden, (await adminLocal.GetAsync(Ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await adminLocal.PostAsJsonAsync(Ruta, Rol(Json.Unico("Rol")))).StatusCode);
    }

    [Fact]
    public async Task Crear_con_nombre_vacio_devuelve_400()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var resp = await client.PostAsJsonAsync(Ruta, Rol("", Permisos.PedidosCrear));
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Crear_con_permiso_que_no_existe_devuelve_422()
    {
        // Los permisos se eligen del catálogo; no se inventan desde la API.
        var client = await api.CrearClienteAutenticadoAsync();
        var resp = await client.PostAsJsonAsync(Ruta, Rol(Json.Unico("Rol"), Permisos.PedidosCrear, "pedidos.inventado"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Crear_nombre_duplicado_sin_importar_mayusculas_devuelve_409()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var rol = await CrearRolAsync(client, Permisos.PedidosCrear);

        var resp = await client.PostAsJsonAsync(Ruta, Rol(rol.Nombre.ToUpperInvariant(), Permisos.PedidosCrear));

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Obtener_inexistente_devuelve_404()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Ruta}/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Actualizar_reemplaza_el_conjunto_de_permisos()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var rol = await CrearRolAsync(client, Permisos.PedidosCrear, Permisos.CocinaVer);

        var put = await client.PutAsJsonAsync($"{Ruta}/{rol.Id}", Rol(rol.Nombre, Permisos.CocinaVer, Permisos.CajaOperar));

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var actualizado = await put.Content.ReadFromJsonAsync<RolDto>(Json.Opciones);
        Assert.Equal([Permisos.CajaOperar, Permisos.CocinaVer], actualizado!.Permisos);
    }

    [Fact]
    public async Task Eliminar_rol_base_devuelve_422()
    {
        // RN-10: los roles base se pueden editar, pero no eliminar.
        var client = await api.CrearClienteAutenticadoAsync();
        var roles = await client.GetFromJsonAsync<List<RolDto>>(Ruta, Json.Opciones);
        var mesero = roles!.Single(r => r.Nombre == "Mesero");

        var resp = await client.DeleteAsync($"{Ruta}/{mesero.Id}");

        Assert.True(mesero.EsSistema);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Eliminar_rol_asignado_devuelve_409()
    {
        // RN-11: primero hay que reasignar a quienes lo tienen.
        var client = await api.CrearClienteAutenticadoAsync();
        var rol = await CrearRolAsync(client, Permisos.PedidosCrear);
        (await client.PostAsJsonAsync("/api/usuarios", new
        {
            nombre = "Con rol nuevo",
            email = $"rol-{Guid.NewGuid():N}@test.local",
            password = "Personal123!",
            localId = await api.LocalPrincipalIdAsync(),
            rolId = rol.Id,
        })).EnsureSuccessStatusCode();

        var resp = await client.DeleteAsync($"{Ruta}/{rol.Id}");

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        Assert.Contains("1 persona(s)", await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Eliminar_rol_libre_devuelve_204_y_luego_404()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var rol = await CrearRolAsync(client, Permisos.PedidosCrear);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Ruta}/{rol.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Ruta}/{rol.Id}")).StatusCode);
    }
}
