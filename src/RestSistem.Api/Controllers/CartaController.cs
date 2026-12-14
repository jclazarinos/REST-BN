using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Carta;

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
}
