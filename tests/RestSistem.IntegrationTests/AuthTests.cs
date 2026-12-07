using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using RestSistem.Application.Auth;
using RestSistem.Application.Usuarios;
using RestSistem.Domain.Enums;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

[Collection(ApiCollection.Nombre)]
public sealed class AuthTests(ApiFactory api)
{
    [Fact]
    public async Task Health_con_bd_disponible_devuelve_200()
    {
        var resp = await api.CreateClient().GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    [Fact]
    public async Task Login_con_credenciales_validas_devuelve_tokens()
    {
        var auth = await ApiFactory.LoginAsync(api.CreateClient(), ApiFactory.AdminEmail, ApiFactory.AdminPassword);

        Assert.False(string.IsNullOrWhiteSpace(auth.AccessToken));
        Assert.False(string.IsNullOrWhiteSpace(auth.RefreshToken));
        Assert.Equal(RolLegacy.Admin, auth.Usuario.Rol);
    }

    [Fact]
    public async Task Login_con_password_incorrecta_devuelve_401()
    {
        var resp = await api.CreateClient().PostAsJsonAsync("/api/auth/login",
            new { email = ApiFactory.AdminEmail, password = "incorrecta" });

        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Login_con_email_invalido_devuelve_400()
    {
        var resp = await api.CreateClient().PostAsJsonAsync("/api/auth/login",
            new { email = "no-es-email", password = "x" });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Me_sin_token_devuelve_401()
    {
        var resp = await api.CreateClient().GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Me_con_token_devuelve_usuario_actual()
    {
        var client = await api.CrearClienteAutenticadoAsync();

        var me = await client.GetFromJsonAsync<UsuarioDto>("/api/auth/me", Json.Opciones);

        Assert.Equal(ApiFactory.AdminEmail, me!.Email);
    }

    [Fact]
    public async Task Refresh_rota_el_token_y_el_anterior_deja_de_servir()
    {
        var client = api.CreateClient();
        var login = await ApiFactory.LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);

        var r1 = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = login.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        var nuevo = await r1.Content.ReadFromJsonAsync<AuthResponse>(Json.Opciones);
        Assert.NotEqual(login.RefreshToken, nuevo!.RefreshToken);

        var r2 = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = login.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, r2.StatusCode);
    }

    [Fact]
    public async Task Logout_revoca_el_refresh_token()
    {
        var client = api.CreateClient();
        var login = await ApiFactory.LoginAsync(client, ApiFactory.AdminEmail, ApiFactory.AdminPassword);

        var logout = await client.PostAsJsonAsync("/api/auth/logout", new { refreshToken = login.RefreshToken });
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        var refresh = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = login.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    [Fact]
    public async Task Usuarios_solo_accesible_para_admin()
    {
        var admin = await api.CrearClienteAutenticadoAsync();
        var email = $"mesero-{Guid.NewGuid():N}@test.local";
        var crear = await admin.PostAsJsonAsync("/api/usuarios",
            new { nombre = "Mesero Test", email, password = "Mesero123!", rol = "Mesero" });
        Assert.Equal(HttpStatusCode.Created, crear.StatusCode);

        var mesero = await api.CrearClienteAutenticadoAsync(email, "Mesero123!");
        var resp = await mesero.GetAsync("/api/usuarios");

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }
}
