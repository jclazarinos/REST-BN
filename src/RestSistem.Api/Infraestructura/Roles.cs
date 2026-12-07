using System.Security.Claims;
using RestSistem.Domain.Enums;
using RestSistem.Infrastructure.Seguridad;

namespace RestSistem.Api.Infraestructura;

/// <summary>
/// Constantes para [Authorize(Roles = ...)]. Combinar con coma: Roles = Roles.Admin + "," + Roles.Cajero
/// </summary>
public static class Roles
{
    public const string Admin = nameof(RolLegacy.Admin);
    public const string Mesero = nameof(RolLegacy.Mesero);
    public const string Cocinero = nameof(RolLegacy.Cocinero);
    public const string Cajero = nameof(RolLegacy.Cajero);
}

public static class ClaimsPrincipalExtensions
{
    /// <summary>Id del usuario autenticado (claim "sub").</summary>
    public static Guid UsuarioId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(ClaimsApp.Id)
            ?? throw new InvalidOperationException("El token no tiene claim 'sub'."));
}
