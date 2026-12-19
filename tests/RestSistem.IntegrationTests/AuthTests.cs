using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

using RestSistem.Application.Auth;
using RestSistem.Application.Usuarios;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

[Collection(ApiCollection.Nombre)]
public sealed class AuthTests(ApiFactory api)
{
    // ---------- CU-58: cambiar mi contraseña (RN-120, RN-121) ----------
    // Cada test usa su propio personal: nunca se cambia la contraseña del admin, que comparten todos los tests.

    private const string NuevaPassword = "NuevaClave2026";

    private static async Task<HttpResponseMessage> CambiarPasswordAsync(HttpClient client, string accessToken, object cuerpo)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/cambiar-password")
        {
            Content = JsonContent.Create(cuerpo),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task Cambiar_password_200_y_la_anterior_ya_no_entra()
    {
        var client = api.CreateClient();
        var email = await api.CrearPersonalAsync("Mesero");
        var sesion = await ApiFactory.LoginAsync(client, email, ApiFactory.PasswordPersonal);

        var resp = await CambiarPasswordAsync(client, sesion.AccessToken, new { actual = ApiFactory.PasswordPersonal, nueva = NuevaPassword });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var nueva = await resp.Content.ReadFromJsonAsync<AuthResponse>(Json.Opciones);
        Assert.Equal(sesion.Local!.Id, nueva!.Local!.Id); // sigue en el mismo local
        var anterior = await client.PostAsJsonAsync("/api/auth/login", new { email, password = ApiFactory.PasswordPersonal });
        Assert.Equal(HttpStatusCode.Unauthorized, anterior.StatusCode);
        await ApiFactory.LoginAsync(client, email, NuevaPassword); // la nueva sí entra
    }

    [Fact]
    public async Task Cambiar_password_revoca_los_refresh_tokens_anteriores()
    {
        // RN-120: las dos sesiones abiertas (p. ej. tablet y caja) se cortan; la respuesta trae la sesión que sigue.
        var client = api.CreateClient();
        var email = await api.CrearPersonalAsync("Mesero");
        var tablet = await ApiFactory.LoginAsync(client, email, ApiFactory.PasswordPersonal);
        var caja = await ApiFactory.LoginAsync(client, email, ApiFactory.PasswordPersonal);

        var resp = await CambiarPasswordAsync(client, tablet.AccessToken, new { actual = ApiFactory.PasswordPersonal, nueva = NuevaPassword });
        var sigue = await resp.Content.ReadFromJsonAsync<AuthResponse>(Json.Opciones);

        async Task<HttpStatusCode> Refrescar(string token) =>
            (await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = token })).StatusCode;
        Assert.Equal(HttpStatusCode.Unauthorized, await Refrescar(tablet.RefreshToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await Refrescar(caja.RefreshToken));
        Assert.Equal(HttpStatusCode.OK, await Refrescar(sigue!.RefreshToken));
    }

    [Fact]
    public async Task Cambiar_password_con_la_actual_incorrecta_o_repetida_422()
    {
        // 422 y no 401: un 401 haría que el frontend intente renovar la sesión (RF-02).
        var client = api.CreateClient();
        var email = await api.CrearPersonalAsync("Mesero");
        var sesion = await ApiFactory.LoginAsync(client, email, ApiFactory.PasswordPersonal);

        var incorrecta = await CambiarPasswordAsync(client, sesion.AccessToken, new { actual = "NoEsLaClave1", nueva = NuevaPassword });
        var repetida = await CambiarPasswordAsync(client, sesion.AccessToken,
            new { actual = ApiFactory.PasswordPersonal, nueva = ApiFactory.PasswordPersonal });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, incorrecta.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, repetida.StatusCode);
        await ApiFactory.LoginAsync(client, email, ApiFactory.PasswordPersonal); // no cambió nada
    }

    [Fact]
    public async Task Cambiar_password_sin_token_401_y_sin_actual_400()
    {
        var client = api.CreateClient();
        var email = await api.CrearPersonalAsync("Mesero");
        var sesion = await ApiFactory.LoginAsync(client, email, ApiFactory.PasswordPersonal);

        var sinToken = await client.PostAsJsonAsync("/api/auth/cambiar-password", new { actual = ApiFactory.PasswordPersonal, nueva = NuevaPassword });
        var sinActual = await CambiarPasswordAsync(client, sesion.AccessToken, new { nueva = NuevaPassword });

        Assert.Equal(HttpStatusCode.Unauthorized, sinToken.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, sinActual.StatusCode);
    }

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
        Assert.True(auth.Usuario.EsSuperAdmin);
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
    public async Task Usuarios_requiere_el_permiso_usuarios_gestionar()
    {
        var mesero = await api.CrearClientePersonalAsync("Mesero");
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");

        Assert.Equal(HttpStatusCode.Forbidden, (await mesero.GetAsync("/api/usuarios")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminLocal.GetAsync("/api/usuarios")).StatusCode);
    }
}