using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Usuarios;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// Gestión del personal (permiso usuarios.gestionar). El super admin gestiona todo;
/// el administrador de un local, solo el personal de su local y sin escalar permisos.
/// </summary>
[ApiController]
[Route("api/usuarios")]
[Authorize(Policy = Permisos.UsuariosGestionar)]
[Produces("application/json")]
public sealed class UsuariosController(IUsuarioService usuarios) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ResultadoPaginado<UsuarioDetalleDto>>(StatusCodes.Status200OK)]
    public async Task<ResultadoPaginado<UsuarioDetalleDto>> Listar([FromQuery] ListarUsuariosQuery query, CancellationToken ct) =>
        await usuarios.ListarAsync(query, ct);

    /// <summary>CU-66: los roles que puedes asignar, porque tienes todos sus permisos (RN-07).</summary>
    [HttpGet("roles-asignables")]
    [ProducesResponseType<IReadOnlyList<RolAsignableDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IReadOnlyList<RolAsignableDto>> RolesAsignables(CancellationToken ct) =>
        await usuarios.RolesAsignablesAsync(ct);

    [HttpGet("{id:guid}", Name = nameof(ObtenerUsuario))]
    [ProducesResponseType<UsuarioDetalleDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<UsuarioDetalleDto> ObtenerUsuario(Guid id, CancellationToken ct) =>
        await usuarios.ObtenerAsync(id, ct);

    /// <summary>Crea un usuario y, opcionalmente, lo asigna a un local con un rol.</summary>
    [HttpPost]
    [ProducesResponseType<UsuarioDetalleDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<UsuarioDetalleDto>> Crear(CrearUsuarioRequest request, CancellationToken ct)
    {
        var creado = await usuarios.CrearAsync(request, ct);
        return CreatedAtRoute(nameof(ObtenerUsuario), new { id = creado.Id }, creado);
    }

    /// <summary>
    /// CU-57: corrige el nombre o activa y desactiva a la persona (el email no cambia). Desactivarla corta sus sesiones
    /// (RN-120). Fuera de tu local: 404 (RN-08); a ti mismo: 403 (RN-09).
    /// </summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType<UsuarioDetalleDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<UsuarioDetalleDto> Actualizar(Guid id, ActualizarUsuarioRequest request, CancellationToken ct) =>
        await usuarios.ActualizarAsync(id, request, ct);

    /// <summary>
    /// CU-59: contraseña temporal para quien olvidó la suya; corta sus sesiones (RN-120). Fuera de tu local: 404 (RN-08);
    /// la propia: 403 (se cambia con POST /api/auth/cambiar-password).
    /// </summary>
    [HttpPost("{id:guid}/password")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RestablecerPassword(Guid id, RestablecerPasswordRequest request, CancellationToken ct)
    {
        await usuarios.RestablecerPasswordAsync(id, request, ct);
        return NoContent();
    }

    /// <summary>Asigna (o cambia) el rol del usuario en un local. Idempotente.</summary>
    [HttpPut("{id:guid}/locales/{localId:guid}")]
    [ProducesResponseType<UsuarioDetalleDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<UsuarioDetalleDto> AsignarLocal(Guid id, Guid localId, AsignarLocalRequest request, CancellationToken ct) =>
        await usuarios.AsignarLocalAsync(id, localId, request, ct);

    /// <summary>Quita al usuario de un local. Su sesión pierde ese local en el próximo refresh.</summary>
    [HttpDelete("{id:guid}/locales/{localId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> QuitarLocal(Guid id, Guid localId, CancellationToken ct)
    {
        await usuarios.QuitarLocalAsync(id, localId, ct);
        return NoContent();
    }
}