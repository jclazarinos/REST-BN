using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Comprobantes;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// CU-48: series de comprobantes de un local (NV01, B001, F001). Las configuran los dueños (locales.gestionar):
/// se registran ante SUNAT por establecimiento. Sin edición ni borrado.
/// </summary>
[ApiController]
[Route("api/locales/{localId:guid}/series")]
[Authorize(Policy = Permisos.LocalesGestionar)]
[Produces("application/json")]
public sealed class SeriesController(ISerieService series) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<SerieDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IReadOnlyList<SerieDto>> Listar(Guid localId, CancellationToken ct) => await series.ListarAsync(localId, ct);

    /// <summary>RN-89: formato o prefijo inválido: 400. La serie ya existe, o el local ya tiene ese tipo: 409.</summary>
    [HttpPost]
    [ProducesResponseType<SerieDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SerieDto>> Crear(Guid localId, CrearSerieRequest request, CancellationToken ct)
    {
        var serie = await series.CrearAsync(localId, request, ct);
        return Created($"/api/locales/{localId}/series", serie);
    }
}
