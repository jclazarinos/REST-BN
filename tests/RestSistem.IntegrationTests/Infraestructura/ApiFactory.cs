using System.Net.Http.Headers;
using System.Net.Http.Json;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using RestSistem.Application.Auth;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;
using RestSistem.Infrastructure.Persistence;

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

        // RN-122: todos los tests comparten la misma "IP" y hacen cientos de logins por minuto. LimiteLoginTests usa su
        // propio host (WithWebHostBuilder) con un límite bajo.
        builder.UseSetting("LimiteLogin:PorMinuto", "100000");

        // SUNAT programable por local en lugar de FacturacionFalsa (ver SunatDePrueba).
        builder.ConfigureTestServices(s => s.AddSingleton<IFacturacionElectronica>(Sunat));

        // Consulta DNI/RUC programable por número en lugar de ConsultaDocumentosFalsa (ver ConsultaDocumentosDePrueba).
        builder.ConfigureTestServices(s => s.AddSingleton<IConsultaDocumentos>(Documentos));
    }

    /// <summary>La consulta DNI/RUC que usa la API en los tests: se programa por número y cuenta las llamadas.</summary>
    public ConsultaDocumentosDePrueba Documentos { get; } = new();

    /// <summary>El SUNAT que usa la API en los tests: se programa por local para rechazar o no responder.</summary>
    public SunatDePrueba Sunat { get; } = new();

    public Task InitializeAsync() => _db.StartAsync();

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _db.DisposeAsync();
    }

    /// <summary>Contraseña de todo el personal creado con <see cref="CrearPersonalAsync"/>.</summary>
    public const string PasswordPersonal = "Personal123!";

    /// <summary>HttpClient ya autenticado con las credenciales dadas (por defecto, el super admin).</summary>
    public async Task<HttpClient> CrearClienteAutenticadoAsync(
        string email = AdminEmail, string password = AdminPassword, Guid? localId = null)
    {
        var client = CreateClient();
        var auth = await LoginAsync(client, email, password, localId);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }

    /// <summary>Cliente autenticado como personal con ese rol (nombre de rol base) en el local principal.</summary>
    public async Task<HttpClient> CrearClientePersonalAsync(string rol) =>
        await CrearClienteAutenticadoAsync(await CrearPersonalAsync(rol), PasswordPersonal);

    public static async Task<AuthResponse> LoginAsync(HttpClient client, string email, string password, Guid? localId = null)
    {
        var resp = await client.PostAsJsonAsync("/api/auth/login", new { email, password, localId }, Json.Opciones);
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<AuthResponse>(Json.Opciones))!;
    }

    // ---------- Datos de prueba directos en la BD ----------
    // Mientras no existan los endpoints de gestión de locales y asignaciones (bloque 5),
    // los tests crean el personal escribiendo directamente con el DbContext.

    public async Task<T> ConDbAsync<T>(Func<AppDbContext, Task<T>> accion)
    {
        await using var scope = Services.CreateAsyncScope();
        return await accion(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public Task<Guid> LocalPrincipalIdAsync() =>
        ConDbAsync(db => db.Locales.Where(l => l.Nombre == "Local principal").Select(l => l.Id).SingleAsync());

    /// <summary>
    /// pantallaCocina va encendida, al revés que en la aplicación (RN-162): casi todos los tests siguen a un plato por la
    /// cola de cocina. Los del local sin pantalla están en EnvioACocinaTests.
    /// </summary>
    public Task<Guid> CrearLocalAsync(
        bool deliveryHabilitado = false, bool reservasHabilitadas = false, bool pantallaCocina = true) => ConDbAsync(async db =>
    {
        var local = new Local
        {
            Nombre = Json.Unico("Local"),
            Direccion = "Av. Pruebas 123",
            DeliveryHabilitado = deliveryHabilitado,
            ReservasHabilitadas = reservasHabilitadas,
            PantallaCocina = pantallaCocina,
        };
        db.Locales.Add(local);
        await db.SaveChangesAsync();
        return local.Id;
    });

    /// <summary>
    /// Una caja en el local con un cajero propio (RN-42: uno por cajero), para que se puedan abrir pedidos (RN-152) sin
    /// tocar el turno del cajero del test. Cerrada, sirve de referencia a los pedidos que se arman directo en la BD.
    /// </summary>
    public async Task<Guid> CrearCajaAsync(Guid localId, bool abierta = true)
    {
        var email = await CrearPersonalAsync("Cajero", localId);
        return await ConDbAsync(async db =>
        {
            var turno = TurnoCaja.Abrir(localId, await db.Usuarios.Where(u => u.Email == email).Select(u => u.Id).SingleAsync(), 0m);
            if (!abierta)
            {
                turno.Cerrar(0m, 0m, DateTime.UtcNow, null);
            }

            db.TurnosCaja.Add(turno);
            await db.SaveChangesAsync();
            return turno.Id;
        });
    }

    /// <summary>
    /// Crea un usuario con el rol base indicado ("Mesero", "Cajero"…) en los locales dados
    /// (por defecto, el local principal). Devuelve su email; la contraseña es <see cref="PasswordPersonal"/>.
    /// </summary>
    public async Task<string> CrearPersonalAsync(string rol, params Guid[] locales)
    {
        if (locales.Length == 0)
        {
            locales = [await LocalPrincipalIdAsync()];
        }

        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var rolId = await db.Roles.Where(r => r.Nombre == rol).Select(r => r.Id).SingleAsync();

        var usuario = new Usuario
        {
            Nombre = rol,
            Email = $"{rol.Replace(' ', '-').ToLowerInvariant()}-{Guid.NewGuid():N}@test.local",
            PasswordHash = hasher.Hash(PasswordPersonal),
        };
        foreach (var localId in locales)
        {
            usuario.Locales.Add(new UsuarioLocal { LocalId = localId, RolId = rolId });
        }

        db.Usuarios.Add(usuario);
        await db.SaveChangesAsync();
        return usuario.Email;
    }
}

[CollectionDefinition(Nombre)]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>
{
    public const string Nombre = "api";
}