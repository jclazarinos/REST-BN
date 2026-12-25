using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Mesas;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// Mesas del local de la sesión. Verlas (CU-16, el plano del salón) puede cualquier persona autenticada con un local;
/// crearlas y editarlas (CU-15) exige mesas.gestionar. No hay DELETE: una mesa se desactiva.
/// </summary>
[ApiController]
[Route("api/mesas")]
[Authorize]
[Produces("application/json")]
public sealed class MesasController(IMesaService mesas) : ControllerBase
{
    /// <summary>Mesas con su estado libre/ocupada derivado de los pedidos. Por defecto solo las activas.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<MesaDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IReadOnlyList<MesaDto>> Listar([FromQuery] ListarMesasQuery query, CancellationToken ct) =>
        await mesas.ListarAsync(query, ct);

    [HttpGet("{id:guid}", Name = nameof(ObtenerMesa))]
    [ProducesResponseType<MesaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<MesaDto> ObtenerMesa(Guid id, CancellationToken ct) => await mesas.ObtenerAsync(id, ct);

    [HttpPost]
    [Authorize(Policy = Permisos.MesasGestionar)]
    [ProducesResponseType<MesaDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<MesaDto>> Crear(GuardarMesaRequest request, CancellationToken ct)
    {
        var creada = await mesas.CrearAsync(request, ct);
        return CreatedAtRoute(nameof(ObtenerMesa), new { id = creada.Id }, creada);
    }

    /// <summary>Actualiza todos los datos de la mesa. Para retirarla, envía activa: false (422 si está en uso, RN-138).</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Policy = Permisos.MesasGestionar)]
    [ProducesResponseType<MesaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<MesaDto> Actualizar(Guid id, ActualizarMesaRequest request, CancellationToken ct) =>
        await mesas.ActualizarAsync(id, request, ct);
}
