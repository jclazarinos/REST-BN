using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Promociones;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// CU-40: el catálogo global de promociones (los dueños, promociones.gestionar). Aplicarlas a un pedido es otra cosa:
/// /api/pedidos/{id}/promocion con promociones.aplicar.
/// </summary>
[ApiController]
[Route("api/promociones")]
[Authorize(Policy = Permisos.PromocionesGestionar)]
[Produces("application/json")]
public sealed class PromocionesController(IPromocionService promociones) : ControllerBase
{
    /// <summary>Filtros: buscar (nombre), localId, activa, vigentesHoy y situacion (RN-141, fecha de Lima).</summary>
    [HttpGet]
    [ProducesResponseType<ResultadoPaginado<PromocionDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ResultadoPaginado<PromocionDto>> Listar([FromQuery] ListarPromocionesQuery query, CancellationToken ct) =>
        await promociones.ListarAsync(query, ct);

    [HttpGet("{id:guid}", Name = nameof(ObtenerPromocion))]
    [ProducesResponseType<PromocionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<PromocionDto> ObtenerPromocion(Guid id, CancellationToken ct) =>
        await promociones.ObtenerAsync(id, ct);

    [HttpPost]
    [ProducesResponseType<PromocionDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)] // una sede que no existe
    public async Task<ActionResult<PromocionDto>> Crear(GuardarPromocionRequest request, CancellationToken ct)
    {
        var creada = await promociones.CrearAsync(request, ct);
        return CreatedAtRoute(nameof(ObtenerPromocion), new { id = creada.Id }, creada);
    }

    /// <summary>Reemplaza todo, sedes incluidas. Los pedidos que ya la tienen no cambian (RN-105).</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType<PromocionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<PromocionDto> Actualizar(Guid id, ActualizarPromocionRequest request, CancellationToken ct) =>
        await promociones.ActualizarAsync(id, request, ct);

    /// <summary>RN-107: solo si ningún pedido la usó (si no, 409: desactívala).</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Eliminar(Guid id, CancellationToken ct)
    {
        await promociones.EliminarAsync(id, ct);
        return NoContent();
    }
}
