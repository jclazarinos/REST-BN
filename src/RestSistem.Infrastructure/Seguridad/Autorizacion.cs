using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

using RestSistem.Domain.Seguridad;

namespace RestSistem.Infrastructure.Seguridad;

/// <summary>"Para entrar aquí necesitas la llave X."</summary>
public sealed class PermisoRequirement(string permiso) : IAuthorizationRequirement
{
    public string Permiso { get; } = permiso;
}

/// <summary>
/// El portero: deja pasar si el token es de super admin o si trae el permiso pedido.
/// No consulta la BD: los permisos ya vienen firmados dentro del JWT.
/// </summary>
internal sealed class PermisoHandler : AuthorizationHandler<PermisoRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermisoRequirement requirement)
    {
        var usuario = context.User;
        var esSuperAdmin = usuario.HasClaim(ClaimsApp.SuperAdmin, "true");

        if (esSuperAdmin || usuario.HasClaim(ClaimsApp.Permiso, requirement.Permiso))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask; // sin Succeed → 403 (o 401 si ni siquiera hay token)
    }
}

internal static class AutorizacionExtensions
{
    /// <summary>
    /// Una política por cada permiso del catálogo, con el mismo nombre que el código del permiso.
    /// Uso: [Authorize(Policy = Permisos.CartaGestionar)]. Un nombre que no exista falla al arrancar
    /// la petición (no se queda abierto en silencio).
    /// </summary>
    public static IServiceCollection AddPoliticasDePermisos(this IServiceCollection services)
    {
        services.AddSingleton<IAuthorizationHandler, PermisoHandler>();
        services.AddAuthorization(opciones =>
        {
            foreach (var permiso in Permisos.Catalogo)
            {
                opciones.AddPolicy(permiso.Codigo, politica => politica
                    .RequireAuthenticatedUser()
                    .AddRequirements(new PermisoRequirement(permiso.Codigo)));
            }
        });
        return services;
    }
}