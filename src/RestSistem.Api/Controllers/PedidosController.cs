using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Pedidos;
using RestSistem.Application.Pedidos.Comandos;
using RestSistem.Application.Pedidos.Consultas;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// Pedidos del local de la sesión. Tomarlos exige pedidos.crear; verlos, pedidos.crear (solo los propios)
/// o pedidos.ver_todos (los del local). Lo de otro local o ajeno responde 404.
/// Controller delgado (CQRS, RN-113): traduce HTTP a una query o un command y lo envía por IMediator.
/// </summary>
[ApiController]
[Route("api/pedidos")]
[Authorize]
[Produces("application/json")]
public sealed class PedidosController(IMediator mediator) : ControllerBase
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
        await mediator.Send(query, ct);

    /// <summary>El pedido con sus platos, subtotal, descuento y total.</summary>
    [HttpGet("{id:guid}", Name = nameof(ObtenerPedido))]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<PedidoDto> ObtenerPedido(Guid id, CancellationToken ct) =>
        await mediator.Send(new ObtenerPedidoQuery(id), ct);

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
        var creado = await mediator.Send(new CrearPedidoCommand(request), ct);
        return CreatedAtRoute(nameof(ObtenerPedido), new { id = creado.Id }, creado);
    }

    /// <summary>CU-18: agrega platos mientras el pedido siga Abierto (si pidió la cuenta: 422).</summary>
    [HttpPost("{id:guid}/detalles")]
    [Authorize(Policy = Permisos.PedidosCrear)]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)] // RN-73: otro lo modificó a la vez
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PedidoDto> AgregarDetalles(Guid id, AgregarDetallesRequest request, CancellationToken ct) =>
        await mediator.Send(new AgregarDetallesCommand(id, request), ct);

    /// <summary>CU-20: Abierto → PorCobrar; ya no admite platos. Sin platos (o todos cancelados), o si no está Abierto: 422.</summary>
    [HttpPost("{id:guid}/pedir-cuenta")]
    [Authorize(Policy = Permisos.PedidosCrear)]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)] // RN-73: otro lo modificó a la vez
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PedidoDto> PedirCuenta(Guid id, CancellationToken ct) =>
        await mediator.Send(new PedirCuentaCommand(id), ct);

    /// <summary>
    /// CU-60: PorCobrar → Abierto (pidieron la cuenta y luego otro plato); vuelve a admitir platos. Dividido o con pagos
    /// (RN-123), o si no está PorCobrar: 422.
    /// </summary>
    [HttpPost("{id:guid}/reabrir")]
    [Authorize(Policy = Permisos.PedidosCrear)]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)] // RN-73: otro lo modificó a la vez
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PedidoDto> Reabrir(Guid id, CancellationToken ct) =>
        await mediator.Send(new ReabrirPedidoCommand(id), ct);

    /// <summary>
    /// CU-61: lleva el pedido de Salón (Abierto o PorCobrar) a otra mesa; la anterior queda libre. Para llevar, delivery o
    /// cerrado: 422. Mesa de otro local: 404; inactiva: 422 (RN-65); ocupada: 409 (RN-64). La misma mesa: 200 sin cambios.
    /// </summary>
    [HttpPut("{id:guid}/mesa")]
    [Authorize(Policy = Permisos.PedidosCrear)]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)] // RN-64 (mesa ocupada) o RN-73
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PedidoDto> CambiarMesa(Guid id, CambiarMesaRequest request, CancellationToken ct) =>
        await mediator.Send(new CambiarMesaCommand(id, request), ct);

    /// <summary>
    /// CU-21: Abierto o PorCobrar → Cancelado, con motivo obligatorio (400). Cancela los platos no entregados
    /// y libera la mesa. Si ya está Pagado o Cancelado: 422.
    /// </summary>
    [HttpPost("{id:guid}/cancelar")]
    [Authorize(Policy = Permisos.PedidosCancelar)]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)] // RN-73: otro lo modificó a la vez
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PedidoDto> Cancelar(Guid id, CancelarPedidoRequest request, CancellationToken ct) =>
        await mediator.Send(new CancelarPedidoCommand(id, request), ct);

    /// <summary>
    /// CU-42: quita un plato. Pendiente: basta pedidos.crear y no pide motivo. EnPreparacion o Listo: exige
    /// pedidos.cancelar (403) y motivo (422). Entregado o ya cancelado: 422. El cuerpo puede ir vacío.
    /// El permiso depende del estado del plato, por eso lo decide el servicio y no una policy.
    /// </summary>
    [HttpPost("{id:guid}/detalles/{detalleId:guid}/cancelar")]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)] // RN-73: otro lo modificó a la vez
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PedidoDto> CancelarDetalle(
        Guid id,
        Guid detalleId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CancelarDetalleRequest? request,
        CancellationToken ct) =>
        await mediator.Send(new CancelarDetalleCommand(id, detalleId, request ?? new CancelarDetalleRequest()), ct);

    /// <summary>CU-43: el mesero entrega un plato Listo (lo ve en el pase, GET /api/cocina/platos?estado=Listo). Si no está Listo: 422.</summary>
    [HttpPost("{id:guid}/detalles/{detalleId:guid}/entregar")]
    [Authorize(Policy = Permisos.PedidosCrear)]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)] // RN-73: otro lo modificó a la vez
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PedidoDto> EntregarPlato(Guid id, Guid detalleId, CancellationToken ct) =>
        await mediator.Send(new EntregarPlatoCommand(id, detalleId), ct);

    /// <summary>CU-22: descuento en soles (0 lo quita), en Abierto o PorCobrar. Mayor que el subtotal: 422.</summary>
    [HttpPut("{id:guid}/descuento")]
    [Authorize(Policy = Permisos.PedidosAplicarDescuento)]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)] // RN-73: otro lo modificó a la vez
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<PedidoDto> AplicarDescuento(Guid id, AplicarDescuentoRequest request, CancellationToken ct) =>
        await mediator.Send(new AplicarDescuentoCommand(id, request), ct);
}
