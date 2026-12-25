using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Inventario;
using RestSistem.Application.Inventario.Comandos;
using RestSistem.Application.Inventario.Consultas;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>CU-72: qué insumos lleva una unidad de un producto. Global, como el producto.</summary>
[ApiController]
[Route("api/productos/{productoId:guid}/receta")]
[Authorize(Policy = Permisos.InsumosGestionar)]
[Produces("application/json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
public sealed class RecetasController(IMediator mediator) : ControllerBase
{
    /// <summary>Un producto sin receta responde items vacío.</summary>
    [HttpGet]
    [ProducesResponseType<RecetaDto>(StatusCodes.Status200OK)]
    public async Task<RecetaDto> ObtenerReceta(Guid productoId, CancellationToken ct) =>
        await mediator.Send(new ObtenerRecetaQuery(productoId), ct);

    /// <summary>Reemplaza la receta completa. Exige la versión leída (409 si el producto o su receta cambiaron).</summary>
    [HttpPut]
    [ProducesResponseType<RecetaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<RecetaDto> GuardarReceta(Guid productoId, GuardarRecetaRequest request, CancellationToken ct) =>
        await mediator.Send(new GuardarRecetaCommand(productoId, request), ct);
}
