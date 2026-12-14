using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Cocina;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// La cocina del local de la sesión. Ver la cola o el pase exige cocina.ver (el Mesero también lo tiene, para saber
/// qué llevar); cambiar el estado de un plato exige cocina.actualizar. Entregar es del mesero: POST …/pedidos/…/entregar.
/// </summary>
[ApiController]
[Route("api/cocina/platos")]
[Authorize]
[Produces("application/json")]
public sealed class CocinaController(ICocinaService cocina) : ControllerBase
{
    /// <summary>
    /// CU-23: sin estado, la cola (Pendiente y EnPreparacion); con estado=Listo, el pase. Por orden de llegada.
    /// Entregado o Cancelado: 400 (no son trabajo pendiente). Sin local en la sesión: 403.
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Permisos.CocinaVer)]
    [ProducesResponseType<IReadOnlyList<PlatoCocinaDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IReadOnlyList<PlatoCocinaDto>> Listar([FromQuery] ListarPlatosQuery query, CancellationToken ct) =>
        await cocina.ListarAsync(query, ct);

    /// <summary>
    /// CU-24: marca un plato EnPreparacion o Listo (otro valor: 400). Solo hacia adelante (RN-33: si no, 422).
    /// Plato de otro local: 404. Alguien editó el mismo pedido a la vez: 409 (RN-73).
    /// </summary>
    [HttpPut("{detalleId:guid}/estado")]
    [Authorize(Policy = Permisos.CocinaActualizar)]
    [ProducesResponseType<PlatoCocinaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PlatoCocinaDto> CambiarEstado(Guid detalleId, CambiarEstadoPlatoRequest request, CancellationToken ct) =>
        await cocina.CambiarEstadoAsync(detalleId, request, ct);
}
