using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Roles;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>Roles y su conjunto de permisos (permiso roles.gestionar: por defecto, solo los dueños).</summary>
[ApiController]
[Route("api/roles")]
[Authorize(Policy = Permisos.RolesGestionar)]
[Produces("application/json")]
public sealed class RolesController(IRolService roles) : ControllerBase
{
    /// <summary>Catálogo de permisos que se pueden asignar a un rol (definido en el código).</summary>
    [HttpGet("/api/permisos")]
    [ProducesResponseType<IReadOnlyList<PermisoDto>>(StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<PermisoDto>> CatalogoPermisos(CancellationToken ct) =>
        await roles.CatalogoPermisosAsync(ct);

    [HttpGet]
    [ProducesResponseType<IReadOnlyList<RolDto>>(StatusCodes.Status200OK)]
    public async Task<IReadOnlyList<RolDto>> Listar(CancellationToken ct) =>
        await roles.ListarAsync(ct);

    [HttpGet("{id:guid}", Name = nameof(ObtenerRol))]
    [ProducesResponseType<RolDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<RolDto> ObtenerRol(Guid id, CancellationToken ct) =>
        await roles.ObtenerAsync(id, ct);

    [HttpPost]
    [ProducesResponseType<RolDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<RolDto>> Crear(GuardarRolRequest request, CancellationToken ct)
    {
        var creado = await roles.CrearAsync(request, ct);
        return CreatedAtRoute(nameof(ObtenerRol), new { id = creado.Id }, creado);
    }

    /// <summary>
    /// Renombra el rol y reemplaza sus permisos. Llega al personal en su próximo refresh (≤ 15 min). 403 si el rol tiene o
    /// tendría permisos que tú no tienes (RN-147); 409 si cambió desde que lo abriste (RN-148); 422 si le quitas la caja
    /// con un turno abierto (RN-149).
    /// </summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType<RolDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<RolDto> Actualizar(Guid id, ActualizarRolRequest request, CancellationToken ct) =>
        await roles.ActualizarAsync(id, request, ct);

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Eliminar(Guid id, CancellationToken ct)
    {
        await roles.EliminarAsync(id, ct);
        return NoContent();
    }
}