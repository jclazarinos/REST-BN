using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Delivery;
using RestSistem.Application.Pedidos;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// Delivery del local de la sesión: todo exige delivery.gestionar (Cajero y Administrador de local por defecto) y ve
/// todos los delivery del local, no solo los propios (RN-80). Otro local o un pedido que no es Delivery: 404.
/// Los platos de un delivery Pendiente se agregan o quitan con /api/pedidos (CU-18, CU-42).
/// </summary>
[ApiController]
[Route("api/delivery")]
[Authorize(Policy = Permisos.DeliveryGestionar)]
[Produces("application/json")]
public sealed class DeliveryController(IDeliveryService delivery) : ControllerBase
{
    /// <summary>
    /// CU-44: el panel de delivery, del más reciente al más antiguo, con cuántos platos siguen en cocina.
    /// Filtros opcionales: estado de la entrega y fecha (de Lima; si no se manda, no se asume hoy).
    /// </summary>
    [HttpGet]
    [ProducesResponseType<ResultadoPaginado<EntregaResumenDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ResultadoPaginado<EntregaResumenDto>> Listar([FromQuery] ListarEntregasQuery query, CancellationToken ct) =>
        await delivery.ListarAsync(query, ct);

    /// <summary>El pedido Delivery con sus platos y su entrega.</summary>
    [HttpGet("{pedidoId:guid}", Name = nameof(ObtenerDelivery))]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<PedidoDto> ObtenerDelivery(Guid pedidoId, CancellationToken ct) => await delivery.ObtenerAsync(pedidoId, ct);

    /// <summary>
    /// CU-25: registra el pedido Delivery con su entrega Pendiente (al menos un plato). Recibe el número del día.
    /// Sede sin delivery o producto no disponible hoy: 422.
    /// </summary>
    [HttpPost]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PedidoDto>> Crear(CrearDeliveryRequest request, CancellationToken ct)
    {
        var creado = await delivery.CrearAsync(request, ct);
        return CreatedAtRoute(nameof(ObtenerDelivery), new { pedidoId = creado.Id }, creado);
    }

    /// <summary>
    /// CU-26: Pendiente → EnCamino y los platos pasan a Entregado. Exige todo Listo (422). Puede fijar el proveedor y el
    /// costo que cotizó el repartidor; el cuerpo puede ir vacío.
    /// </summary>
    [HttpPost("{pedidoId:guid}/despachar")]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)] // RN-73: otro lo modificó a la vez
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PedidoDto> Despachar(
        Guid pedidoId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] DespacharRequest? request,
        CancellationToken ct) =>
        await delivery.DespacharAsync(pedidoId, request ?? new DespacharRequest(), ct);

    /// <summary>CU-27: EnCamino → Entregado. Si no está EnCamino: 422.</summary>
    [HttpPost("{pedidoId:guid}/entregado")]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PedidoDto> ConfirmarEntrega(Guid pedidoId, CancellationToken ct) =>
        await delivery.ConfirmarEntregaAsync(pedidoId, ct);

    /// <summary>CU-27: EnCamino → Fallido, con motivo obligatorio (400). Después, el pedido se puede cancelar (CU-21).</summary>
    [HttpPost("{pedidoId:guid}/fallido")]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PedidoDto> RegistrarFallo(Guid pedidoId, RegistrarFalloRequest request, CancellationToken ct) =>
        await delivery.RegistrarFalloAsync(pedidoId, request, ct);

    /// <summary>CU-45: corrige dirección y contacto (reemplazo completo) mientras la entrega sigue Pendiente (si no, 422).</summary>
    [HttpPut("{pedidoId:guid}/entrega")]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PedidoDto> CorregirEntrega(Guid pedidoId, CorregirEntregaRequest request, CancellationToken ct) =>
        await delivery.CorregirEntregaAsync(pedidoId, request, ct);
}
