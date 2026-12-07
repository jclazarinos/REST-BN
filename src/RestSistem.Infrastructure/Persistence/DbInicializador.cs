using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;
using RestSistem.Domain.Enums;

namespace RestSistem.Infrastructure.Persistence;

public sealed class BaseDatosOptions
{
    public const string Seccion = "BaseDatos";

    /// <summary>Aplica migraciones pendientes al arrancar. true en dev/docker, false en producción.</summary>
    public bool MigrarAlIniciar { get; set; }

    /// <summary>Si no hay usuarios, crea este Admin inicial.</summary>
    public string? AdminEmail { get; set; }
    public string? AdminPassword { get; set; }
}

public static class DbInicializador
{
    public static async Task InicializarBaseDeDatosAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var opciones = scope.ServiceProvider.GetRequiredService<IOptions<BaseDatosOptions>>().Value;
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DbInicializador));

        if (opciones.MigrarAlIniciar)
        {
            logger.LogInformation("Aplicando migraciones pendientes...");
            await db.Database.MigrateAsync(ct);
        }

        // Orden importante: los roles base necesitan que los permisos ya existan.
        await SemillaSeguridad.SincronizarPermisosAsync(db, logger, ct);
        await SemillaSeguridad.CrearRolesBaseAsync(db, logger, ct);
        await SemillaSeguridad.CrearLocalInicialAsync(db, logger, ct);

        if (string.IsNullOrWhiteSpace(opciones.AdminEmail) || string.IsNullOrWhiteSpace(opciones.AdminPassword))
        {
            return;
        }

        if (await db.Usuarios.AnyAsync(ct))
        {
            return;
        }

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        db.Usuarios.Add(new Usuario
        {
            Nombre = "Administrador",
            Email = Usuario.NormalizarEmail(opciones.AdminEmail),
            PasswordHash = hasher.Hash(opciones.AdminPassword),
            Rol = RolLegacy.Admin, // TEMPORAL: se elimina en el bloque 3
            EsSuperAdmin = true,   // los dueños no dependen de roles ni de locales
        });
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Super admin inicial creado: {Email}", opciones.AdminEmail);
    }
}