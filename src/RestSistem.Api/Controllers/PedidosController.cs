using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Pedidos;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// Pedidos del local de la sesión. Tomarlos exige pedidos.crear; verlos, pedidos.crear (solo los propios)
/// o pedidos.ver_todos (los del local). Lo de otro local o ajeno responde 404.
/// </summary>
[ApiController]
[Route("api/pedidos")]
[Authorize]
[Produces("application/json")]
public sealed class PedidosController(IPedidoService pedidos) : ControllerBase
{
    /// <summary>
    /// CU-19: pedidos del local, del más reciente al más antiguo, sin sus platos (el detalle es GET {id}).
    /// Filtros opcionales: estado, mesaId y fecha (de Lima; si no se manda, no se asume hoy).
    /// Sin pedidos.ver_todos, solo los propios. Sin pedidos.crear ni pedidos.ver_todos: 403.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<ResultadoPaginado<PedidoResumenDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ResultadoPaginado<PedidoResumenDto>> Listar([FromQuery] ListarPedidosQuery query, CancellationToken ct) =>
        await pedidos.ListarAsync(query, ct);

    /// <summary>El pedido con sus platos, subtotal, descuento y total.</summary>
    [HttpGet("{id:guid}", Name = nameof(ObtenerPedido))]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<PedidoDto> ObtenerPedido(Guid id, CancellationToken ct) => await pedidos.ObtenerAsync(id, ct);

    /// <summary>
    /// CU-17: abre un pedido Salon (con mesaId) o ParaLlevar, con o sin platos. Recibe el número del día en la sede.
    /// Delivery no se crea aquí (422). Mesa ocupada: 409; mesa inactiva o producto no disponible hoy: 422.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = Permisos.PedidosCrear)]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PedidoDto>> Crear(CrearPedidoRequest request, CancellationToken ct)
    {
        var creado = await pedidos.CrearAsync(request, ct);
        return CreatedAtRoute(nameof(ObtenerPedido), new { id = creado.Id }, creado);
    }

    /// <summary>CU-18: agrega platos mientras el pedido siga Abierto (si pidió la cuenta: 422).</summary>
    [HttpPost("{id:guid}/detalles")]
    [Authorize(Policy = Permisos.PedidosCrear)]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PedidoDto> AgregarDetalles(Guid id, AgregarDetallesRequest request, CancellationToken ct) =>
        await pedidos.AgregarDetallesAsync(id, request, ct);
}
