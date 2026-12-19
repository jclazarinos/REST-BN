using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

using RestSistem.Api.Infraestructura;
using RestSistem.Application.Auth;
using RestSistem.Application.Usuarios;

namespace RestSistem.Api.Controllers;

[ApiController]
[Route("api/auth")]
[Produces("application/json")]
public sealed class AuthController(IAuthService auth, IUsuarioService usuarios) : ControllerBase
{
    /// <summary>Inicia sesión y devuelve access token + refresh token. Más de 10 intentos por minuto desde una IP: 429 (RN-122).</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(LimiteLogin.Politica)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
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

    /// <summary>
    /// CU-58: cambia la propia contraseña. Corta las demás sesiones (RN-120) y devuelve tokens nuevos para seguir en
    /// esta. La actual incorrecta o una nueva igual a la actual: 422 (no 401, para no disparar la renovación de sesión).
    /// </summary>
    [HttpPost("cambiar-password")]
    [Authorize]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<AuthResponse> CambiarPassword(CambiarPasswordRequest request, CancellationToken ct) =>
        await auth.CambiarPasswordAsync(request, ct);

    /// <summary>Datos del usuario autenticado.</summary>
    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType<UsuarioDetalleDto>(StatusCodes.Status200OK)]
    public async Task<UsuarioDetalleDto> Me(CancellationToken ct) =>
        await usuarios.ObtenerPropioAsync(ct);
}