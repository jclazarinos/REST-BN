using System.Net;
using System.Net.Http.Json;

using Microsoft.IdentityModel.JsonWebTokens;

using RestSistem.Application.Auth;
using RestSistem.Domain.Seguridad;
using RestSistem.Infrastructure.Seguridad;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>Elegir local al iniciar sesión, cambiarlo y conservarlo al refrescar.</summary>
[Collection(ApiCollection.Nombre)]
public sealed class SesionLocalTests(ApiFactory api)
{
    private static async Task<AuthResponse> LeerAsync(HttpResponseMessage resp)
    {
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<AuthResponse>(Json.Opciones))!;
    }

    private static JsonWebToken Jwt(AuthResponse auth) => new(auth.AccessToken);

    [Fact]
    public async Task Personal_con_un_solo_local_entra_directo_con_los_permisos_de_su_rol()
    {
        var email = await api.CrearPersonalAsync("Mesero");

        var auth = await ApiFactory.LoginAsync(api.CreateClient(), email, ApiFactory.PasswordPersonal);

        Assert.NotNull(auth.Local);
        Assert.Equal("Mesero", auth.Local.Rol);
        Assert.Contains(Permisos.PedidosCrear, auth.Permisos);
        Assert.DoesNotContain(Permisos.CajaOperar, auth.Permisos);
        // Lo mismo viaja FIRMADO dentro del token, que es lo que mira el servidor:
        Assert.Equal(auth.Local.Id.ToString(), Jwt(auth).GetClaim(ClaimsApp.Local).Value);
        Assert.Contains(Jwt(auth).Claims, c => c.Type == ClaimsApp.Permiso && c.Value == Permisos.PedidosCrear);
    }

    [Fact]
    public async Task Personal_sin_locales_no_puede_iniciar_sesion()
    {
        // Creado por la API de usuarios: todavía no tiene ningún local asignado.
        var admin = await api.CrearClienteAutenticadoAsync();
        var email = $"nuevo-{Guid.NewGuid():N}@test.local";
        (await admin.PostAsJsonAsync("/api/usuarios",
            new { nombre = "Nuevo", email, password = "Nuevo1234!" })).EnsureSuccessStatusCode();

        var resp = await api.CreateClient().PostAsJsonAsync("/api/auth/login", new { email, password = "Nuevo1234!" });

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Personal_con_varios_locales_entra_sin_local_y_luego_elige()
    {
        var principal = await api.LocalPrincipalIdAsync();
        var otro = await api.CrearLocalAsync();
        var email = await api.CrearPersonalAsync("Cajero", principal, otro);
        var client = api.CreateClient();

        var login = await ApiFactory.LoginAsync(client, email, ApiFactory.PasswordPersonal);

        Assert.Null(login.Local);
        Assert.Equal(2, login.LocalesDisponibles.Count);
        Assert.Empty(login.Permisos); // sin local no hay permisos: no puede operar todavía

        var elegido = await LeerAsync(await client.PostAsJsonAsync("/api/auth/cambiar-local",
            new { refreshToken = login.RefreshToken, localId = otro }));

        Assert.Equal(otro, elegido.Local!.Id);
        Assert.Contains(Permisos.CajaOperar, elegido.Permisos);
    }

    [Fact]
    public async Task Login_pidiendo_un_local_ajeno_devuelve_403()
    {
        var email = await api.CrearPersonalAsync("Mesero"); // solo en el local principal
        var ajeno = await api.CrearLocalAsync();

        var resp = await api.CreateClient().PostAsJsonAsync("/api/auth/login",
            new { email, password = ApiFactory.PasswordPersonal, localId = ajeno });

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Cambiar_a_un_local_ajeno_devuelve_403()
    {
        var email = await api.CrearPersonalAsync("Mesero");
        var client = api.CreateClient();
        var login = await ApiFactory.LoginAsync(client, email, ApiFactory.PasswordPersonal);

        var resp = await client.PostAsJsonAsync("/api/auth/cambiar-local",
            new { refreshToken = login.RefreshToken, localId = await api.CrearLocalAsync() });

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Refresh_conserva_el_local_elegido()
    {
        var principal = await api.LocalPrincipalIdAsync();
        var otro = await api.CrearLocalAsync();
        var email = await api.CrearPersonalAsync("Cajero", principal, otro);
        var client = api.CreateClient();
        var login = await ApiFactory.LoginAsync(client, email, ApiFactory.PasswordPersonal, otro);

        var refrescado = await LeerAsync(await client.PostAsJsonAsync("/api/auth/refresh",
            new { refreshToken = login.RefreshToken }));

        Assert.Equal(otro, refrescado.Local!.Id);
        Assert.Equal(otro.ToString(), Jwt(refrescado).GetClaim(ClaimsApp.Local).Value);
    }

    [Fact]
    public async Task Super_admin_ve_todos_los_locales_y_tiene_todos_los_permisos()
    {
        await api.CrearLocalAsync(); // asegura que haya más de uno

        var auth = await ApiFactory.LoginAsync(api.CreateClient(), ApiFactory.AdminEmail, ApiFactory.AdminPassword);

        Assert.True(auth.EsSuperAdmin);
        Assert.True(auth.LocalesDisponibles.Count >= 2);
        Assert.Equal(Permisos.Catalogo.Count, auth.Permisos.Count);
        Assert.Equal("true", Jwt(auth).GetClaim(ClaimsApp.SuperAdmin).Value);
    }
}