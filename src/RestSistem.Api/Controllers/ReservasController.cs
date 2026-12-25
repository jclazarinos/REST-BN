using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Reservas;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// CU-41, CU-55 y CU-56: la agenda de reservas del local de la sesión (reservas.gestionar). Fecha y hora en hora de Lima.
/// Lo de otro local: 404. Dos cambios simultáneos de la misma reserva: 409.
/// </summary>
[ApiController]
[Route("api/reservas")]
[Authorize(Policy = Permisos.ReservasGestionar)]
[Produces("application/json")]
public sealed class ReservasController(IReservaService reservas) : ControllerBase
{
    /// <summary>La agenda de un día de Lima (sin fecha: hoy), por hora. Filtros: estado y mesaId.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<ReservaDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IReadOnlyList<ReservaDto>> Listar([FromQuery] ListarReservasQuery query, CancellationToken ct) =>
        await reservas.ListarAsync(query, ct);

    [HttpGet("{id:guid}", Name = nameof(ObtenerReserva))]
    [ProducesResponseType<ReservaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ReservaDto> ObtenerReserva(Guid id, CancellationToken ct) =>
        await reservas.ObtenerAsync(id, ct);

    /// <summary>
    /// CU-41. Sede sin reservas, en el pasado, más personas que la mesa o cliente anonimizado: 422. Mesa ya reservada
    /// en ese horario: 409 (RN-108).
    /// </summary>
    [HttpPost]
    [ProducesResponseType<ReservaDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ReservaDto>> Crear(GuardarReservaRequest request, CancellationToken ct)
    {
        var creada = await reservas.CrearAsync(request, ct);
        return CreatedAtRoute(nameof(ObtenerReserva), new { id = creada.Id }, creada);
    }

    /// <summary>CU-41: reemplaza los datos de una reserva Pendiente o Confirmada (RN-109). Exige la version leída (RN-144).</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType<ReservaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ReservaDto> Actualizar(Guid id, ActualizarReservaRequest request, CancellationToken ct) =>
        await reservas.ActualizarAsync(id, request, ct);

    /// <summary>CU-55: Pendiente → Confirmada.</summary>
    [HttpPost("{id:guid}/confirmar")]
    [ProducesResponseType<ReservaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ReservaDto> Confirmar(Guid id, CancellationToken ct) =>
        await reservas.ConfirmarAsync(id, ct);

    /// <summary>CU-55: Pendiente o Confirmada → Cancelada (motivo opcional). Libera la mesa en ese horario.</summary>
    [HttpPost("{id:guid}/cancelar")]
    [ProducesResponseType<ReservaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ReservaDto> Cancelar(Guid id, CancelarReservaRequest request, CancellationToken ct) =>
        await reservas.CancelarAsync(id, request, ct);

    /// <summary>CU-55: el cliente no vino (solo desde la hora de inicio).</summary>
    [HttpPost("{id:guid}/no-asistio")]
    [ProducesResponseType<ReservaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ReservaDto> NoAsistio(Guid id, CancellationToken ct) =>
        await reservas.MarcarNoAsistioAsync(id, ct);

    /// <summary>
    /// CU-56: el cliente llegó. Abre el pedido de salón de la mesa (la de la reserva o mesaId) con el cliente y deja la
    /// reserva Atendida con su pedidoId. Exige además pedidos.crear (403). Mesa ocupada: 409.
    /// </summary>
    [HttpPost("{id:guid}/llegada")]
    [ProducesResponseType<ReservaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ReservaDto> Llegada(Guid id, LlegadaReservaRequest request, CancellationToken ct) =>
        await reservas.RegistrarLlegadaAsync(id, request, ct);
}
