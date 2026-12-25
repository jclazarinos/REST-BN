using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Clientes;
using RestSistem.Application.Common.Models;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// Clientes y colaboradores (CU-39, CU-52). La cartera es la misma en todas las sedes. Sin DELETE a propósito (RN-101):
/// la supresión de datos se atiende anonimizando.
/// </summary>
[ApiController]
[Route("api/clientes")]
[Authorize(Policy = Permisos.ClientesGestionar)]
[Produces("application/json")]
public sealed class ClientesController(IClienteService clientes) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ResultadoPaginado<ClienteDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ResultadoPaginado<ClienteDto>> Listar([FromQuery] ListarClientesQuery query, CancellationToken ct) =>
        await clientes.ListarAsync(query, ct);

    [HttpGet("{id:guid}", Name = nameof(ObtenerCliente))]
    [ProducesResponseType<ClienteDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ClienteDto> ObtenerCliente(Guid id, CancellationToken ct) =>
        await clientes.ObtenerAsync(id, ct);

    /// <summary>Con DNI o RUC y sin nombre, el nombre se completa con la consulta (RN-102).</summary>
    [HttpPost]
    [ProducesResponseType<ClienteDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ClienteDto>> Crear(GuardarClienteRequest request, CancellationToken ct)
    {
        var creado = await clientes.CrearAsync(request, ct);
        return CreatedAtRoute(nameof(ObtenerCliente), new { id = creado.Id }, creado);
    }

    /// <summary>Reemplaza la ficha completa. Retirar el consentimiento borra la fecha de nacimiento (RN-99). Exige la versión leída: 409 si otra persona guardó antes (RN-142).</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType<ClienteDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ClienteDto> Actualizar(Guid id, ActualizarClienteRequest request, CancellationToken ct) =>
        await clientes.ActualizarAsync(id, request, ct);

    /// <summary>CU-52 (supresión, Ley 29733): borra sus datos personales y deja la fila. Irreversible.</summary>
    [HttpPost("{id:guid}/anonimizar")]
    [ProducesResponseType<ClienteDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ClienteDto> Anonimizar(Guid id, CancellationToken ct) =>
        await clientes.AnonimizarAsync(id, ct);
}
