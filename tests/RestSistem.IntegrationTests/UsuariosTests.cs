using System.Net;
using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Roles;
using RestSistem.Application.Usuarios;
using RestSistem.Domain.Seguridad;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// CU-08 Gestionar personal · CU-09 Asignar o quitar local y rol · RN-06 (super admin) · RN-07 (anti-escalada) ·
/// RN-08 (alcance) · RN-09 (no a sí mismo) · RN-12 (email único) · RN-13 (local y rol juntos) · RN-15 (local inactivo).
/// El "Administrador de local" de estos tests tiene su sesión en el local principal.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class UsuariosTests(ApiFactory api)
{
    private const string Ruta = "/api/usuarios";
    private const string Password = "Personal123!";

    private static string Email() => $"usuario-{Guid.NewGuid():N}@test.local";

    private static object Nuevo(string email, Guid? localId = null, Guid? rolId = null) =>
        new { nombre = "Ana Torres", email, password = Password, localId, rolId };

    private Task<Guid> RolIdAsync(string nombre) =>
        api.ConDbAsync(db => db.Roles.Where(r => r.Nombre == nombre).Select(r => r.Id).SingleAsync());

    private Task<Guid> UsuarioIdAsync(string email) =>
        api.ConDbAsync(db => db.Usuarios.Where(u => u.Email == email).Select(u => u.Id).SingleAsync());

    private static async Task<Guid> MiIdAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<UsuarioDetalleDto>("/api/auth/me", Json.Opciones))!.Id;

    // ---------- CU-08: crear y consultar ----------

    [Fact]
    public async Task Super_admin_crea_personal_con_local_y_rol_201()
    {
        var admin = await api.CrearClienteAutenticadoAsync();
        var local = await api.LocalPrincipalIdAsync();

        var resp = await admin.PostAsJsonAsync(Ruta, Nuevo(Email(), local, await RolIdAsync("Mesero")));

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        Assert.NotNull(resp.Headers.Location);
        var creado = await resp.Content.ReadFromJsonAsync<UsuarioDetalleDto>(Json.Opciones);
        var asignacion = Assert.Single(creado!.Locales);
        Assert.Equal(local, asignacion.LocalId);
        Assert.Equal("Mesero", asignacion.Rol);
        Assert.False(creado.EsSuperAdmin);
    }

    [Fact]
    public async Task Crear_sin_token_devuelve_401()
    {
        var resp = await api.CreateClient().PostAsJsonAsync(Ruta, Nuevo(Email()));
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Crear_con_email_invalido_devuelve_400()
    {
        var admin = await api.CrearClienteAutenticadoAsync();
        var resp = await admin.PostAsJsonAsync(Ruta, Nuevo("no-es-un-email"));
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Crear_email_duplicado_sin_importar_mayusculas_devuelve_409()
    {
        // RN-12: el email se guarda en minúsculas, así que ANA@… y ana@… son el mismo.
        var admin = await api.CrearClienteAutenticadoAsync();
        var email = Email();
        (await admin.PostAsJsonAsync(Ruta, Nuevo(email))).EnsureSuccessStatusCode();

        var resp = await admin.PostAsJsonAsync(Ruta, Nuevo(email.ToUpperInvariant()));

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Local_sin_rol_devuelve_422()
    {
        // RN-13: local y rol van juntos (o ninguno).
        var admin = await api.CrearClienteAutenticadoAsync();
        var resp = await admin.PostAsJsonAsync(Ruta, Nuevo(Email(), await api.LocalPrincipalIdAsync()));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Administrador_de_local_sin_rol_devuelve_422()
    {
        // RN-13: el admin de un local siempre crea personal con un rol en su local.
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");
        var resp = await adminLocal.PostAsJsonAsync(Ruta, Nuevo(Email()));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Administrador_de_local_crea_personal_en_su_local_sin_indicarlo()
    {
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");

        var resp = await adminLocal.PostAsJsonAsync(Ruta, Nuevo(Email(), rolId: await RolIdAsync("Mesero")));

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var creado = await resp.Content.ReadFromJsonAsync<UsuarioDetalleDto>(Json.Opciones);
        Assert.Equal(await api.LocalPrincipalIdAsync(), Assert.Single(creado!.Locales).LocalId);
    }

    [Fact]
    public async Task Obtener_inexistente_devuelve_404()
    {
        var admin = await api.CrearClienteAutenticadoAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Ruta}/{Guid.NewGuid()}")).StatusCode);
    }

    // ---------- RN-07: anti-escalada ----------

    [Fact]
    public async Task Administrador_de_local_no_asigna_un_rol_con_permisos_que_no_tiene_403()
    {
        var admin = await api.CrearClienteAutenticadoAsync();
        var rolCrear = await admin.PostAsJsonAsync("/api/roles",
            new { nombre = Json.Unico("Gerente"), permisos = new[] { Permisos.PedidosCrear, Permisos.LocalesGestionar } });
        var rolGerente = (await rolCrear.Content.ReadFromJsonAsync<RolDto>(Json.Opciones))!;
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");

        var resp = await adminLocal.PostAsJsonAsync(Ruta, Nuevo(Email(), rolId: rolGerente.Id));

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        Assert.Contains(Permisos.LocalesGestionar, await resp.Content.ReadAsStringAsync());
    }

    // ---------- RN-08: alcance por local ----------

    [Fact]
    public async Task Administrador_de_local_no_ve_personal_de_otro_local_404()
    {
        // 404 y no 403: fuera de su alcance no confirma que el usuario exista.
        var email = await api.CrearPersonalAsync("Mesero", await api.CrearLocalAsync());
        var id = await UsuarioIdAsync(email);
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");
        var superAdmin = await api.CrearClienteAutenticadoAsync();

        var lista = await adminLocal.GetFromJsonAsync<ResultadoPaginado<UsuarioDto>>($"{Ruta}?buscar={Uri.EscapeDataString(email)}", Json.Opciones);

        Assert.Equal(HttpStatusCode.NotFound, (await adminLocal.GetAsync($"{Ruta}/{id}")).StatusCode);
        Assert.Equal(0, lista!.Total);
        Assert.Equal(HttpStatusCode.OK, (await superAdmin.GetAsync($"{Ruta}/{id}")).StatusCode);
    }

    [Fact]
    public async Task Administrador_de_local_no_asigna_personal_a_otro_local_403()
    {
        var email = await api.CrearPersonalAsync("Mesero");
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");

        var resp = await adminLocal.PutAsJsonAsync($"{Ruta}/{await UsuarioIdAsync(email)}/locales/{await api.CrearLocalAsync()}",
            new { rolId = await RolIdAsync("Mesero") });

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    // ---------- RN-09 y RN-06 ----------

    [Fact]
    public async Task Nadie_cambia_su_propia_asignacion_403()
    {
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");

        var resp = await adminLocal.PutAsJsonAsync($"{Ruta}/{await MiIdAsync(adminLocal)}/locales/{await api.LocalPrincipalIdAsync()}",
            new { rolId = await RolIdAsync("Mesero") });

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Un_super_admin_no_recibe_asignaciones_422()
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();

        var resp = await superAdmin.PutAsJsonAsync($"{Ruta}/{await MiIdAsync(superAdmin)}/locales/{await api.LocalPrincipalIdAsync()}",
            new { rolId = await RolIdAsync("Mesero") });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    // ---------- CU-09: asignar y quitar ----------

    [Fact]
    public async Task Asignar_a_un_local_inactivo_devuelve_422()
    {
        // RN-15
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var email = await api.CrearPersonalAsync("Mesero");
        var inactivo = await api.CrearLocalAsync();
        await api.ConDbAsync(db => db.Locales.Where(l => l.Id == inactivo).ExecuteUpdateAsync(s => s.SetProperty(l => l.Activo, false)));

        var resp = await superAdmin.PutAsJsonAsync($"{Ruta}/{await UsuarioIdAsync(email)}/locales/{inactivo}",
            new { rolId = await RolIdAsync("Mesero") });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Asignar_y_quitar_un_local_flujo_completo()
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var email = await api.CrearPersonalAsync("Mesero");
        var id = await UsuarioIdAsync(email);
        var otro = await api.CrearLocalAsync();
        var ruta = $"{Ruta}/{id}/locales/{otro}";

        var put = await superAdmin.PutAsJsonAsync(ruta, new { rolId = await RolIdAsync("Cajero") });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var detalle = await put.Content.ReadFromJsonAsync<UsuarioDetalleDto>(Json.Opciones);
        Assert.Equal("Cajero", detalle!.Locales.Single(l => l.LocalId == otro).Rol);
        Assert.Equal(2, detalle.Locales.Count); // conserva el local principal: un rol distinto en cada sede

        Assert.Equal(HttpStatusCode.NoContent, (await superAdmin.DeleteAsync(ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await superAdmin.DeleteAsync(ruta)).StatusCode);
    }
}
