using System.Net;
using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Roles;
using RestSistem.Domain.Seguridad;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>CU-07 Gestionar roles y permisos · RN-10 (rol base) · RN-11 (rol en uso) · RN-12 (nombre único) · RN-147 a RN-149.</summary>
[Collection(ApiCollection.Nombre)]
public sealed class RolesTests(ApiFactory api)
{
    private const string Ruta = "/api/roles";

    private static object Rol(string nombre, params string[] permisos) =>
        new { nombre, descripcion = "Rol de prueba", permisos };

    private static object Cambio(RolDto abierto, params string[] permisos) =>
        new { nombre = abierto.Nombre, descripcion = "Rol de prueba", permisos, version = abierto.Version };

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

        var put = await client.PutAsJsonAsync($"{Ruta}/{rol.Id}", Cambio(rol, Permisos.CocinaVer, Permisos.CajaOperar));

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

    // ---------- RN-147: nadie edita un rol con más permisos que los suyos ----------

    /// <summary>Alguien que no es super admin, con un rol propio que incluye roles.gestionar.</summary>
    private async Task<(HttpClient Cliente, RolDto SuRol)> GestorDeRolesAsync(params string[] otros)
    {
        var rol = await CrearRolAsync(await api.CrearClienteAutenticadoAsync(), [Permisos.RolesGestionar, .. otros]);
        return (await api.CrearClientePersonalAsync(rol.Nombre), rol);
    }

    private static async Task ProhibidoAsync(HttpResponseMessage resp, string permiso)
    {
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        Assert.Contains(permiso, await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Editar_su_propio_rol_para_darse_permisos_403()
    {
        var (gestor, suRol) = await GestorDeRolesAsync();

        await ProhibidoAsync(
            await gestor.PutAsJsonAsync($"{Ruta}/{suRol.Id}", Cambio(suRol, Permisos.RolesGestionar, Permisos.PagosAnular)),
            Permisos.PagosAnular);

        var actual = await gestor.GetFromJsonAsync<RolDto>($"{Ruta}/{suRol.Id}", Json.Opciones);
        Assert.Equal([Permisos.RolesGestionar], actual!.Permisos);
    }

    [Fact]
    public async Task Crear_rol_con_permisos_que_no_tiene_403()
    {
        var (gestor, _) = await GestorDeRolesAsync(Permisos.CocinaVer);

        await ProhibidoAsync(
            await gestor.PostAsJsonAsync(Ruta, Rol(Json.Unico("Rol"), Permisos.CocinaVer, Permisos.PagosAnular)), Permisos.PagosAnular);
    }

    [Fact]
    public async Task Editar_o_eliminar_un_rol_con_mas_permisos_403()
    {
        var (gestor, _) = await GestorDeRolesAsync(Permisos.CocinaVer);
        var ajeno = await CrearRolAsync(await api.CrearClienteAutenticadoAsync(), Permisos.CocinaVer, Permisos.PagosAnular);

        // Tampoco para quitarle justo lo que le falta: dejaría a otros sin un permiso que no puede devolver.
        await ProhibidoAsync(await gestor.PutAsJsonAsync($"{Ruta}/{ajeno.Id}", Cambio(ajeno, Permisos.CocinaVer)), Permisos.PagosAnular);
        await ProhibidoAsync(await gestor.DeleteAsync($"{Ruta}/{ajeno.Id}"), Permisos.PagosAnular);
        Assert.Equal(HttpStatusCode.OK, (await gestor.GetAsync($"{Ruta}/{ajeno.Id}")).StatusCode);
    }

    [Fact]
    public async Task Con_sus_propios_permisos_si_gestiona_roles()
    {
        var (gestor, _) = await GestorDeRolesAsync(Permisos.CocinaVer, Permisos.PedidosCrear);

        var rol = await CrearRolAsync(gestor, Permisos.CocinaVer);
        (await gestor.PutAsJsonAsync($"{Ruta}/{rol.Id}", Cambio(rol, Permisos.PedidosCrear))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await gestor.DeleteAsync($"{Ruta}/{rol.Id}")).StatusCode);
    }

    // ---------- RN-148: la versión ----------

    [Fact]
    public async Task Editar_rol_con_version_vieja_409_y_no_pisa_el_cambio()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var abierto = await CrearRolAsync(client, Permisos.PedidosCrear);

        (await client.PutAsJsonAsync($"{Ruta}/{abierto.Id}", Cambio(abierto, Permisos.PedidosCrear, Permisos.CocinaVer))).EnsureSuccessStatusCode();
        var viejo = await client.PutAsJsonAsync($"{Ruta}/{abierto.Id}", Cambio(abierto, Permisos.PedidosCrear, Permisos.ReportesVer));

        Assert.Equal(HttpStatusCode.Conflict, viejo.StatusCode);
        Assert.Contains("Otra persona modificó este rol", await viejo.Content.ReadAsStringAsync());
        var actual = await client.GetFromJsonAsync<RolDto>($"{Ruta}/{abierto.Id}", Json.Opciones);
        Assert.Equal([Permisos.CocinaVer, Permisos.PedidosCrear], actual!.Permisos);
    }

    [Theory]
    [InlineData(Permisos.PedidosCrear, Permisos.CocinaVer)] // agrega uno
    [InlineData] // quita el que tenía
    public async Task Cambiar_solo_permisos_cambia_la_version(params string[] permisos)
    {
        // Los permisos están en rol_permisos: sin tocar la fila del rol, su xmin seguiría igual.
        var client = await api.CrearClienteAutenticadoAsync();
        var abierto = await CrearRolAsync(client, Permisos.PedidosCrear);

        var put = await client.PutAsJsonAsync($"{Ruta}/{abierto.Id}", Cambio(abierto, permisos));

        var guardado = await put.Content.ReadFromJsonAsync<RolDto>(Json.Opciones);
        Assert.Equal(permisos.Order(), guardado!.Permisos);
        Assert.NotEqual(abierto.Version, guardado.Version);
    }

    [Fact]
    public async Task Editar_rol_sin_version_400()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var rol = await CrearRolAsync(client, Permisos.PedidosCrear);

        var resp = await client.PutAsJsonAsync($"{Ruta}/{rol.Id}", Rol(rol.Nombre, Permisos.CocinaVer));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    // ---------- RN-149: la caja abierta ----------

    private async Task<(HttpClient SuperAdmin, RolDto Rol, HttpClient Cajero)> RolConCajaAbiertaAsync()
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var rol = await CrearRolAsync(superAdmin, Permisos.CajaOperar, Permisos.PagosRegistrar);
        var cajero = await api.CrearClientePersonalAsync(rol.Nombre);
        (await cajero.PostAsJsonAsync("/api/caja/turnos", new { montoInicial = 50m })).EnsureSuccessStatusCode();
        return (superAdmin, rol, cajero);
    }

    [Fact]
    public async Task Quitar_la_caja_al_rol_con_caja_abierta_422_y_al_cerrarla_se_puede()
    {
        var (superAdmin, rol, cajero) = await RolConCajaAbiertaAsync();

        var resp = await superAdmin.PutAsJsonAsync($"{Ruta}/{rol.Id}", Cambio(rol, Permisos.PagosRegistrar));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        var mensaje = await resp.Content.ReadAsStringAsync();
        Assert.Contains(rol.Nombre, mensaje); // CrearPersonalAsync le pone de nombre el de su rol
        Assert.Contains("Local principal", mensaje);
        var igual = await superAdmin.GetFromJsonAsync<RolDto>($"{Ruta}/{rol.Id}", Json.Opciones);
        Assert.Contains(Permisos.CajaOperar, igual!.Permisos);

        (await cajero.PostAsJsonAsync("/api/caja/turnos/actual/cerrar", new { montoDeclarado = 50m })).EnsureSuccessStatusCode();
        (await superAdmin.PutAsJsonAsync($"{Ruta}/{rol.Id}", Cambio(rol, Permisos.PagosRegistrar))).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Otros_cambios_del_rol_no_dependen_de_la_caja()
    {
        var (superAdmin, rol, cajero) = await RolConCajaAbiertaAsync();
        (await superAdmin.PutAsJsonAsync($"{Ruta}/{rol.Id}", Cambio(rol, Permisos.CajaOperar))).EnsureSuccessStatusCode();

        // Su caja abierta en un local donde tiene OTRO rol no frena a este: allí sigue pudiendo cerrarla.
        var otroRol = await CrearRolAsync(superAdmin, Permisos.CajaOperar);
        var cajeroId = await api.ConDbAsync(db => db.UsuarioLocales.Where(ul => ul.RolId == rol.Id).Select(ul => ul.UsuarioId).SingleAsync());
        (await superAdmin.PutAsJsonAsync($"/api/usuarios/{cajeroId}/locales/{await api.CrearLocalAsync()}", new { rolId = otroRol.Id }))
            .EnsureSuccessStatusCode();
        (await superAdmin.PutAsJsonAsync($"{Ruta}/{otroRol.Id}", Cambio(otroRol, Permisos.CocinaVer))).EnsureSuccessStatusCode();

        (await cajero.PostAsJsonAsync("/api/caja/turnos/actual/cerrar", new { montoDeclarado = 50m })).EnsureSuccessStatusCode();
    }
}
