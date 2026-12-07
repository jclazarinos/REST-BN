using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using RestSistem.Application.Auth;
using Testcontainers.PostgreSql;

namespace RestSistem.IntegrationTests.Infraestructura;

/// <summary>
/// Levanta la API completa contra un PostgreSQL real en Docker (Testcontainers).
/// Un solo contenedor para toda la colección "api": rápido y aislado de tu BD local.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminEmail = "admin@test.local";
    public const string AdminPassword = "Admin123!";

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17-alpine").Build();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", _db.GetConnectionString());
        builder.UseSetting("Jwt:Key", "clave-de-tests-con-al-menos-32-caracteres!!");
        builder.UseSetting("BaseDatos:MigrarAlIniciar", "true");
        builder.UseSetting("BaseDatos:AdminEmail", AdminEmail);
        builder.UseSetting("BaseDatos:AdminPassword", AdminPassword);
    }

    public Task InitializeAsync() => _db.StartAsync();

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _db.DisposeAsync();
    }

    /// <summary>HttpClient ya autenticado con las credenciales dadas.</summary>
    public async Task<HttpClient> CrearClienteAutenticadoAsync(string email = AdminEmail, string password = AdminPassword)
    {
        var client = CreateClient();
        var auth = await LoginAsync(client, email, password);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }

    public static async Task<AuthResponse> LoginAsync(HttpClient client, string email, string password)
    {
        var resp = await client.PostAsJsonAsync("/api/auth/login", new { email, password }, Json.Opciones);
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<AuthResponse>(Json.Opciones))!;
    }
}

[CollectionDefinition(Nombre)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Nombre = "api";
}
