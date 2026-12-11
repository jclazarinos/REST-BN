using System.Security.Claims;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Infrastructure.Seguridad;

namespace RestSistem.Api.Infraestructura;

/// <summary>Implementación de <see cref="IUsuarioActual"/> a partir de los claims del JWT de la petición.</summary>
internal sealed class UsuarioActual(IHttpContextAccessor accessor) : IUsuarioActual
{
    private ClaimsPrincipal User =>
        accessor.HttpContext?.User ?? throw new InvalidOperationException("No hay una petición HTTP en curso.");

    public Guid Id => User.UsuarioId();

    public bool EsSuperAdmin => User.HasClaim(ClaimsApp.SuperAdmin, "true");

    public Guid? LocalId => User.LocalId();

    public bool TienePermiso(string permiso) => EsSuperAdmin || User.HasClaim(ClaimsApp.Permiso, permiso);
}