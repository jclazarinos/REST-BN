using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Carta;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// La carta de la sede de la sesión (CU-14): lo que el personal puede ofrecer, con el precio del local
/// y si está agotado hoy. Cualquier persona autenticada con un local elegido puede verla.
/// </summary>
[ApiController]
[Route("api/carta")]
[Authorize]
[Produces("application/json")]
public sealed class CartaController(ICartaService carta) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<CartaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<CartaDto> Obtener(CancellationToken ct) => await carta.ObtenerAsync(ct);

    /// <summary>CU-13: marca o repone "agotado hoy" en la sede de la sesión. Solo con carta.disponibilidad.</summary>
    [HttpPatch("{productoId:guid}/disponibilidad")]
    [Authorize(Policy = Permisos.CartaDisponibilidad)]
    [ProducesResponseType<ItemCartaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ItemCartaDto> CambiarDisponibilidad(Guid productoId, CambiarDisponibilidadRequest request, CancellationToken ct) =>
        await carta.CambiarDisponibilidadAsync(productoId, request, ct);
}
