using System.Security.Claims;

using RestSistem.Infrastructure.Seguridad;

namespace RestSistem.Api.Infraestructura;

/// <summary>Lectura cómoda de los claims de la sesión actual en los controllers.</summary>
public static class ClaimsPrincipalExtensions
{
    /// <summary>Id del usuario autenticado (claim "sub").</summary>
    public static Guid UsuarioId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(ClaimsApp.Id)
            ?? throw new InvalidOperationException("El token no tiene claim 'sub'."));

    /// <summary>Local de la sesión (claim "local"), o null si todavía no eligió uno.</summary>
    public static Guid? LocalId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimsApp.Local), out var id) ? id : null;
}