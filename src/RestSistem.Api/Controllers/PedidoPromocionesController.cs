using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Pedidos;
using RestSistem.Application.Promociones;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// CU-53 y CU-54: el cliente y la promoción de un pedido del local de la sesión (de cualquier mesero, como cobrar).
/// Lo de otro local: 404. Otro cambió el pedido a la vez: 409 (RN-73).
/// </summary>
[ApiController]
[Route("api/pedidos/{pedidoId:guid}")]
[Authorize]
[Produces("application/json")]
public sealed class PedidoPromocionesController(IPedidoPromocionService servicio) : ControllerBase
{
    /// <summary>CU-53: asocia un cliente (clienteId null lo quita). Anonimizado, pedido cerrado o promo que lo exige: 422.</summary>
    [HttpPut("cliente")]
    [Authorize(Policy = Permisos.ClientesGestionar)]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PedidoDto> AsignarCliente(Guid pedidoId, AsignarClienteRequest request, CancellationToken ct) =>
        await servicio.AsignarClienteAsync(pedidoId, request, ct);

    /// <summary>CU-54: las promociones que hoy se le pueden aplicar, con el descuento que darían (mayor primero).</summary>
    [HttpGet("promociones")]
    [Authorize(Policy = Permisos.PromocionesAplicar)]
    [ProducesResponseType<IReadOnlyList<PromocionAplicableDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IReadOnlyList<PromocionAplicableDto>> Aplicables(Guid pedidoId, CancellationToken ct) =>
        await servicio.ListarAplicablesAsync(pedidoId, ct);

    /// <summary>
    /// CU-54: aplica la promoción; reemplaza el descuento manual (RN-104) y se recalcula con los platos (RN-105).
    /// No vigente, de otra sede, de otro público, pedido cerrado o dividido: 422.
    /// </summary>
    [HttpPut("promocion")]
    [Authorize(Policy = Permisos.PromocionesAplicar)]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PedidoDto> Aplicar(Guid pedidoId, AplicarPromocionRequest request, CancellationToken ct) =>
        await servicio.AplicarAsync(pedidoId, request, ct);

    /// <summary>CU-54: quita la promoción (descuento 0). Sin promoción no hace nada.</summary>
    [HttpDelete("promocion")]
    [Authorize(Policy = Permisos.PromocionesAplicar)]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PedidoDto> Quitar(Guid pedidoId, CancellationToken ct) =>
        await servicio.QuitarAsync(pedidoId, ct);
}
