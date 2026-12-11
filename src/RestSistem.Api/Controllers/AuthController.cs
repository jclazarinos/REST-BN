using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Api.Infraestructura;
using RestSistem.Application.Auth;
using RestSistem.Application.Usuarios;

namespace RestSistem.Api.Controllers;

[ApiController]
[Route("api/auth")]
[Produces("application/json")]
public sealed class AuthController(IAuthService auth, IUsuarioService usuarios) : ControllerBase
{
    /// <summary>Inicia sesión y devuelve access token + refresh token.</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<AuthResponse> Login(LoginRequest request, CancellationToken ct) =>
        await auth.LoginAsync(request, ct);

    /// <summary>Canjea un refresh token por tokens nuevos (el anterior queda revocado).</summary>
    [HttpPost("refresh")]
    [AllowAnonymous]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<AuthResponse> Refresh(RefreshRequest request, CancellationToken ct) =>
        await auth.RefrescarAsync(request, ct);

    /// <summary>
    /// Cambia el local de trabajo de la sesión. Usa el refresh token como credencial
    /// (lo rota) y devuelve tokens nuevos con los permisos del rol en ese local.
    /// </summary>
    [HttpPost("cambiar-local")]
    [AllowAnonymous]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<AuthResponse> CambiarLocal(CambiarLocalRequest request, CancellationToken ct) =>
        await auth.CambiarLocalAsync(request, ct);

    /// <summary>Revoca el refresh token (cerrar sesión).</summary>
    [HttpPost("logout")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(RefreshRequest request, CancellationToken ct)
    {
        await auth.LogoutAsync(request, ct);
        return NoContent();
    }

    /// <summary>Datos del usuario autenticado.</summary>
    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType<UsuarioDetalleDto>(StatusCodes.Status200OK)]
    public async Task<UsuarioDetalleDto> Me(CancellationToken ct) =>
        await usuarios.ObtenerPropioAsync(ct);
}