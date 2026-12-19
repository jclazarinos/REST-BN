using System.Net;
using System.Net.Http.Json;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;

using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// RN-122: límite de intentos de login por IP. ApiFactory lo sube a 100000 porque todos los tests comparten la misma
/// "IP"; aquí cada test levanta su propio host (WithWebHostBuilder) con un límite de 3 y un contador propio, sobre la
/// misma BD, sin otro contenedor.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class LimiteLoginTests(ApiFactory api)
{
    private const int Limite = 3;

    private async Task<HttpResponseMessage> LoginFallidoAsync(HttpClient client) =>
        await client.PostAsJsonAsync("/api/auth/login", new { email = "nadie@test.local", password = "NoEsLaClave1" });

    [Fact]
    public async Task Login_que_supera_el_limite_por_minuto_429_con_retry_after()
    {
        await using var host = api.WithWebHostBuilder(b => b.UseSetting("LimiteLogin:PorMinuto", $"{Limite}"));
        var client = host.CreateClient();

        for (var i = 0; i < Limite; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginFallidoAsync(client)).StatusCode);
        }

        var bloqueado = await LoginFallidoAsync(client);
        Assert.Equal(HttpStatusCode.TooManyRequests, bloqueado.StatusCode);
        Assert.True(bloqueado.Headers.RetryAfter is not null, "Falta Retry-After");
        var problema = await bloqueado.Content.ReadFromJsonAsync<ProblemDetails>(Json.Opciones);
        Assert.Equal(429, problema!.Status);

        // Cuentan todos los intentos: con el límite agotado, ni la contraseña correcta entra.
        var correcto = await client.PostAsJsonAsync("/api/auth/login",
            new { email = ApiFactory.AdminEmail, password = ApiFactory.AdminPassword });
        Assert.Equal(HttpStatusCode.TooManyRequests, correcto.StatusCode);
    }

    [Fact]
    public async Task Los_demas_endpoints_no_tienen_limite()
    {
        await using var host = api.WithWebHostBuilder(b => b.UseSetting("LimiteLogin:PorMinuto", $"{Limite}"));
        var client = host.CreateClient();
        for (var i = 0; i <= Limite; i++)
        {
            await LoginFallidoAsync(client);
        }

        for (var i = 0; i <= Limite; i++)
        {
            var refresh = await client.PostAsJsonAsync("/api/auth/refresh", new { refreshToken = "no-existe" });
            Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        }
    }
}
