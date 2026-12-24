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
/// CU-66 (roles que puedo asignar) · RN-139 (caja abierta).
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

    // ---------- CU-57: editar o desactivar personal (RN-08, RN-09, RN-120) ----------

    /// <summary>Inicia sesión como esa persona (contraseña de CrearPersonalAsync) y devuelve su refresh token.</summary>
    private async Task<string> RefreshTokenDeAsync(string email, string password = ApiFactory.PasswordPersonal) =>
        (await ApiFactory.LoginAsync(api.CreateClient(), email, password)).RefreshToken;

    private async Task<HttpStatusCode> RefrescarAsync(string refreshToken) =>
        (await api.CreateClient().PostAsJsonAsync("/api/auth/refresh", new { refreshToken })).StatusCode;

    private async Task<HttpStatusCode> LoginStatusAsync(string email, string password) =>
        (await api.CreateClient().PostAsJsonAsync("/api/auth/login", new { email, password })).StatusCode;

    [Fact]
    public async Task Editar_nombre_200()
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var id = await UsuarioIdAsync(await api.CrearPersonalAsync("Mesero"));

        var resp = await superAdmin.PutAsJsonAsync($"{Ruta}/{id}", new { nombre = "  Rosa Quispe  ", activo = true });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var detalle = await resp.Content.ReadFromJsonAsync<UsuarioDetalleDto>(Json.Opciones);
        Assert.Equal("Rosa Quispe", detalle!.Nombre);
        Assert.True(detalle.Activo);
    }

    [Fact]
    public async Task Desactivar_corta_el_refresh_401_y_el_login_401()
    {
        // RN-120: el administrador del local desactiva a un mesero de su local que tenía sesión abierta.
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");
        var email = await api.CrearPersonalAsync("Mesero");
        var refresh = await RefreshTokenDeAsync(email);

        var resp = await adminLocal.PutAsJsonAsync($"{Ruta}/{await UsuarioIdAsync(email)}", new { nombre = "Mesero", activo = false });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.False((await resp.Content.ReadFromJsonAsync<UsuarioDetalleDto>(Json.Opciones))!.Activo);
        Assert.Equal(HttpStatusCode.Unauthorized, await RefrescarAsync(refresh));
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginStatusAsync(email, ApiFactory.PasswordPersonal));
    }

    [Fact]
    public async Task Reactivar_vuelve_a_entrar()
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var email = await api.CrearPersonalAsync("Mesero");
        var ruta = $"{Ruta}/{await UsuarioIdAsync(email)}";

        (await superAdmin.PutAsJsonAsync(ruta, new { nombre = "Mesero", activo = false })).EnsureSuccessStatusCode();
        (await superAdmin.PutAsJsonAsync(ruta, new { nombre = "Mesero", activo = true })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, await LoginStatusAsync(email, ApiFactory.PasswordPersonal));
    }

    [Fact]
    public async Task Desactivarse_a_si_mismo_403()
    {
        // RN-09: ni el administrador del local ni el super admin se editan desde la gestión de personal.
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");
        var superAdmin = await api.CrearClienteAutenticadoAsync();

        var propio = await adminLocal.PutAsJsonAsync($"{Ruta}/{await MiIdAsync(adminLocal)}", new { nombre = "Yo", activo = false });
        var propioSa = await superAdmin.PutAsJsonAsync($"{Ruta}/{await MiIdAsync(superAdmin)}", new { nombre = "Yo", activo = false });

        Assert.Equal(HttpStatusCode.Forbidden, propio.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, propioSa.StatusCode);
    }

    [Fact]
    public async Task Editar_personal_de_otro_local_o_super_admin_404()
    {
        // RN-08: fuera de su alcance responde 404 (no confirma que exista). El super admin no tiene locales.
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");
        var deOtroLocal = await UsuarioIdAsync(await api.CrearPersonalAsync("Mesero", await api.CrearLocalAsync()));
        var superAdminId = await MiIdAsync(await api.CrearClienteAutenticadoAsync());

        var otro = await adminLocal.PutAsJsonAsync($"{Ruta}/{deOtroLocal}", new { nombre = "Rosa Quispe", activo = false });
        var sa = await adminLocal.PutAsJsonAsync($"{Ruta}/{superAdminId}", new { nombre = "Rosa Quispe", activo = false });
        var inexistente = await adminLocal.PutAsJsonAsync($"{Ruta}/{Guid.NewGuid()}", new { nombre = "Rosa Quispe", activo = true });

        Assert.Equal(HttpStatusCode.NotFound, otro.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, sa.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, inexistente.StatusCode);
    }

    [Fact]
    public async Task Editar_sin_permiso_403()
    {
        var mesero = await api.CrearClientePersonalAsync("Mesero");
        var id = await UsuarioIdAsync(await api.CrearPersonalAsync("Cocinero"));

        var resp = await mesero.PutAsJsonAsync($"{Ruta}/{id}", new { nombre = "Rosa Quispe", activo = false });

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Admin_local_no_cambia_el_activo_de_quien_trabaja_en_otro_local_403()
    {
        // RN-126: activo vale en todos sus locales; si también trabaja en otro, solo el super admin lo cambia.
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var email = await api.CrearPersonalAsync("Mesero", await api.LocalPrincipalIdAsync(), await api.CrearLocalAsync());
        var ruta = $"{Ruta}/{await UsuarioIdAsync(email)}";

        var desactivar = await adminLocal.PutAsJsonAsync(ruta, new { nombre = "Mesero", activo = false });
        var corregirNombre = await adminLocal.PutAsJsonAsync(ruta, new { nombre = "Rosa Quispe", activo = true });
        var porSuperAdmin = await superAdmin.PutAsJsonAsync(ruta, new { nombre = "Rosa Quispe", activo = false });
        var reactivar = await adminLocal.PutAsJsonAsync(ruta, new { nombre = "Rosa Quispe", activo = true });

        Assert.Equal(HttpStatusCode.Forbidden, desactivar.StatusCode);
        Assert.Equal(HttpStatusCode.OK, corregirNombre.StatusCode); // el nombre sí lo corrige
        Assert.Equal(HttpStatusCode.OK, porSuperAdmin.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, reactivar.StatusCode); // tampoco deshace lo del super admin
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginStatusAsync(email, ApiFactory.PasswordPersonal));
    }

    [Fact]
    public async Task Editar_con_datos_invalidos_400()
    {
        // Sin "activo" responde 400 en vez de desactivar a la persona sin querer (bool? + [Required]).
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var ruta = $"{Ruta}/{await UsuarioIdAsync(await api.CrearPersonalAsync("Mesero"))}";

        var sinNombre = await superAdmin.PutAsJsonAsync(ruta, new { nombre = "", activo = true });
        var sinActivo = await superAdmin.PutAsJsonAsync(ruta, new { nombre = "Rosa" });

        Assert.Equal(HttpStatusCode.BadRequest, sinNombre.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, sinActivo.StatusCode);
    }

    // ---------- CU-59: restablecer contraseña (RN-08, RN-09, RN-120, RN-121) ----------

    [Fact]
    public async Task Restablecer_204_entra_con_la_nueva_y_su_refresh_anterior_da_401()
    {
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");
        var email = await api.CrearPersonalAsync("Mesero");
        var refresh = await RefreshTokenDeAsync(email);

        var resp = await adminLocal.PostAsJsonAsync($"{Ruta}/{await UsuarioIdAsync(email)}/password", new { nueva = "Temporal2026" });

        Assert.Equal(HttpStatusCode.NoContent, resp.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await RefrescarAsync(refresh));
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginStatusAsync(email, ApiFactory.PasswordPersonal));
        Assert.Equal(HttpStatusCode.OK, await LoginStatusAsync(email, "Temporal2026"));
    }

    [Fact]
    public async Task Admin_local_no_restablece_la_contrasena_de_quien_trabaja_en_otro_local_403()
    {
        // RN-126: la contraseña vale en todos sus locales; si también trabaja en otro, solo el super admin la restablece.
        // Con quien trabaja solo en su local, el administrador sí puede (Restablecer_204_…).
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var email = await api.CrearPersonalAsync("Mesero", await api.LocalPrincipalIdAsync(), await api.CrearLocalAsync());
        var ruta = $"{Ruta}/{await UsuarioIdAsync(email)}/password";

        var porAdmin = await adminLocal.PostAsJsonAsync(ruta, new { nueva = "Temporal2026" });

        Assert.Equal(HttpStatusCode.Forbidden, porAdmin.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await LoginStatusAsync(email, ApiFactory.PasswordPersonal)); // no cambió nada

        var porSuperAdmin = await superAdmin.PostAsJsonAsync(ruta, new { nueva = "Temporal2026" });

        Assert.Equal(HttpStatusCode.NoContent, porSuperAdmin.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await LoginStatusAsync(email, "Temporal2026"));
    }

    [Fact]
    public async Task Restablecer_la_propia_403()
    {
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");

        var resp = await adminLocal.PostAsJsonAsync($"{Ruta}/{await MiIdAsync(adminLocal)}/password", new { nueva = "Temporal2026" });

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Restablecer_personal_de_otro_local_404_y_sin_permiso_403()
    {
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");
        var mesero = await api.CrearClientePersonalAsync("Mesero");
        var deOtroLocal = await UsuarioIdAsync(await api.CrearPersonalAsync("Mesero", await api.CrearLocalAsync()));
        var cocinero = await UsuarioIdAsync(await api.CrearPersonalAsync("Cocinero"));

        var otro = await adminLocal.PostAsJsonAsync($"{Ruta}/{deOtroLocal}/password", new { nueva = "Temporal2026" });
        var sinPermiso = await mesero.PostAsJsonAsync($"{Ruta}/{cocinero}/password", new { nueva = "Temporal2026" });

        Assert.Equal(HttpStatusCode.NotFound, otro.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, sinPermiso.StatusCode);
    }

    [Fact]
    public async Task Password_de_7_caracteres_400_en_los_tres_endpoints()
    {
        // RN-121: la misma regla al crear personal, restablecer y cambiar la propia.
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var email = await api.CrearPersonalAsync("Mesero");
        var mesero = await api.CrearClienteAutenticadoAsync(email, ApiFactory.PasswordPersonal);

        var crear = await superAdmin.PostAsJsonAsync(Ruta, new { nombre = "Ana Torres", email = Email(), password = "1234567" });
        var restablecer = await superAdmin.PostAsJsonAsync($"{Ruta}/{await UsuarioIdAsync(email)}/password", new { nueva = "1234567" });
        var cambiar = await mesero.PostAsJsonAsync("/api/auth/cambiar-password", new { actual = ApiFactory.PasswordPersonal, nueva = "1234567" });

        Assert.Equal(HttpStatusCode.BadRequest, crear.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, restablecer.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, cambiar.StatusCode);
    }

    // ---------- CU-66: roles que puedo asignar, y el rol en el listado ----------

    private static async Task<List<RolAsignableDto>> RolesAsignablesAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<RolAsignableDto>>($"{Ruta}/roles-asignables", Json.Opciones))!;

    [Fact]
    public async Task Roles_asignables_solo_los_que_puede_dar()
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var crear = await superAdmin.PostAsJsonAsync("/api/roles",
            new { nombre = Json.Unico("Gerente"), permisos = new[] { Permisos.PedidosCrear, Permisos.LocalesGestionar } });
        var gerente = (await crear.Content.ReadFromJsonAsync<RolDto>(Json.Opciones))!;
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");

        var mios = await RolesAsignablesAsync(adminLocal);
        var deSuperAdmin = await RolesAsignablesAsync(superAdmin);

        Assert.DoesNotContain(mios, r => r.Id == gerente.Id); // pide locales.gestionar, que no tiene
        Assert.Contains(deSuperAdmin, r => r.Id == gerente.Id);
        foreach (var rol in (string[])["Administrador de local", "Cajero", "Cocinero", "Mesero"])
        {
            Assert.Contains(mios, r => r.Nombre == rol);
        }

        // Lo que ofrece es justo lo que el alta acepta.
        var alta = await adminLocal.PostAsJsonAsync(Ruta, Nuevo(Email(), rolId: mios[0].Id));
        Assert.Equal(HttpStatusCode.Created, alta.StatusCode);
    }

    [Fact]
    public async Task Roles_asignables_sin_permiso_403()
    {
        var mesero = await api.CrearClientePersonalAsync("Mesero");

        Assert.Equal(HttpStatusCode.Forbidden, (await mesero.GetAsync($"{Ruta}/roles-asignables")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync($"{Ruta}/roles-asignables")).StatusCode);
    }

    [Fact]
    public async Task Listar_trae_el_rol_solo_del_local_de_la_sesion()
    {
        var principal = await api.LocalPrincipalIdAsync();
        var email = await api.CrearPersonalAsync("Mesero", principal, await api.CrearLocalAsync());
        var ruta = $"{Ruta}?buscar={Uri.EscapeDataString(email)}";
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");
        var superAdmin = await api.CrearClienteAutenticadoAsync();

        var paraAdmin = await adminLocal.GetFromJsonAsync<ResultadoPaginado<UsuarioDetalleDto>>(ruta, Json.Opciones);
        var paraSuperAdmin = await superAdmin.GetFromJsonAsync<ResultadoPaginado<UsuarioDetalleDto>>(ruta, Json.Opciones);

        var asignacion = Assert.Single(Assert.Single(paraAdmin!.Items).Locales); // no revela dónde más trabaja (RN-08)
        Assert.Equal(principal, asignacion.LocalId);
        Assert.Equal("Mesero", asignacion.Rol);
        Assert.Equal(2, Assert.Single(paraSuperAdmin!.Items).Locales.Count);
    }

    // ---------- RN-139: con la caja abierta no se retira a nadie ----------

    /// <summary>Un cajero con su turno abierto en un local nuevo, y el administrador de ese local.</summary>
    private async Task<(HttpClient Admin, HttpClient Cajero, Guid CajeroId, Guid LocalId)> CajeroConCajaAbiertaAsync()
    {
        var localId = await api.CrearLocalAsync();
        var admin = await api.CrearClienteAutenticadoAsync(
            await api.CrearPersonalAsync("Administrador de local", localId), ApiFactory.PasswordPersonal);
        var email = await api.CrearPersonalAsync("Cajero", localId);
        var cajero = await api.CrearClienteAutenticadoAsync(email, ApiFactory.PasswordPersonal);
        (await cajero.PostAsJsonAsync("/api/caja/turnos", new { montoInicial = 50m })).EnsureSuccessStatusCode();
        return (admin, cajero, await UsuarioIdAsync(email), localId);
    }

    private static async Task CerrarCajaAsync(HttpClient cajero) =>
        (await cajero.PostAsJsonAsync("/api/caja/turnos/actual/cerrar", new { montoDeclarado = 50m })).EnsureSuccessStatusCode();

    private static async Task ComprobarCajaAbiertaAsync(HttpResponseMessage resp)
    {
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains("tiene la caja abierta", await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Desactivar_con_caja_abierta_422_y_al_cerrarla_se_puede()
    {
        var (admin, cajero, id, _) = await CajeroConCajaAbiertaAsync();

        await ComprobarCajaAbiertaAsync(await admin.PutAsJsonAsync($"{Ruta}/{id}", new { nombre = "Otro nombre", activo = false }));
        var detalle = await admin.GetFromJsonAsync<UsuarioDetalleDto>($"{Ruta}/{id}", Json.Opciones);
        Assert.True(detalle!.Activo);
        Assert.Equal("Cajero", detalle.Nombre); // no cambió nada

        // Corregir el nombre no depende de la caja.
        (await admin.PutAsJsonAsync($"{Ruta}/{id}", new { nombre = "Rosa Quispe", activo = true })).EnsureSuccessStatusCode();

        await CerrarCajaAsync(cajero);
        (await admin.PutAsJsonAsync($"{Ruta}/{id}", new { nombre = "Rosa Quispe", activo = false })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Quitar_del_local_con_caja_abierta_422()
    {
        var (admin, cajero, id, localId) = await CajeroConCajaAbiertaAsync();
        var ruta = $"{Ruta}/{id}/locales/{localId}";

        await ComprobarCajaAbiertaAsync(await admin.DeleteAsync(ruta));
        await ComprobarCajaAbiertaAsync(await admin.PutAsJsonAsync(ruta, new { rolId = await RolIdAsync("Cajero"), activo = false }));

        // Su caja de este local no frena quitarlo de otro.
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var otra = $"{Ruta}/{id}/locales/{await api.CrearLocalAsync()}";
        (await superAdmin.PutAsJsonAsync(otra, new { rolId = await RolIdAsync("Mesero") })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await superAdmin.DeleteAsync(otra)).StatusCode);

        await CerrarCajaAsync(cajero);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(ruta)).StatusCode);
    }

    [Fact]
    public async Task Cambiar_a_un_rol_sin_caja_con_caja_abierta_422()
    {
        var (admin, cajero, id, localId) = await CajeroConCajaAbiertaAsync();
        var ruta = $"{Ruta}/{id}/locales/{localId}";

        await ComprobarCajaAbiertaAsync(await admin.PutAsJsonAsync(ruta, new { rolId = await RolIdAsync("Mesero") }));

        // A un rol que también opera caja, sí: puede cerrar su turno.
        (await admin.PutAsJsonAsync(ruta, new { rolId = await RolIdAsync("Administrador de local") })).EnsureSuccessStatusCode();

        await CerrarCajaAsync(cajero);
        (await admin.PutAsJsonAsync(ruta, new { rolId = await RolIdAsync("Mesero") })).EnsureSuccessStatusCode();
    }
}
