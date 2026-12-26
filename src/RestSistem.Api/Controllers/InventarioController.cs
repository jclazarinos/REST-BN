using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Inventario;
using RestSistem.Application.Inventario.Comandos;
using RestSistem.Application.Inventario.Consultas;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// Inventario del local de la sesión. El catálogo de insumos es global y lo mantienen los dueños (insumos.gestionar); el
/// stock, el mínimo y los movimientos son de cada sede (inventario.operar). El stock solo cambia con un movimiento (RN-155).
/// </summary>
[ApiController]
[Route("api/inventario")]
[Authorize]
[Produces("application/json")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class InventarioController(IMediator mediator) : ControllerBase
{
    /// <summary>CU-71: insumos con el stock de la sede. soloBajoMinimo=true es la alerta de lo que falta.</summary>
    [HttpGet("insumos")]
    [Authorize(Policy = Politicas.InsumosVer)]
    [ProducesResponseType<ResultadoPaginado<InsumoDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ResultadoPaginado<InsumoDto>> ListarInsumos([FromQuery] ListarInsumosQuery query, CancellationToken ct) =>
        await mediator.Send(query, ct);

    [HttpGet("insumos/{id:guid}", Name = nameof(ObtenerInsumo))]
    [Authorize(Policy = Politicas.InsumosVer)]
    [ProducesResponseType<InsumoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<InsumoDto> ObtenerInsumo(Guid id, CancellationToken ct) => await mediator.Send(new ObtenerInsumoQuery(id), ct);

    /// <summary>CU-70: crea un insumo en el catálogo, con stock 0 en todas las sedes.</summary>
    [HttpPost("insumos")]
    [Authorize(Policy = Permisos.InsumosGestionar)]
    [ProducesResponseType<InsumoDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<InsumoDto>> CrearInsumo(GuardarInsumoRequest request, CancellationToken ct)
    {
        var creado = await mediator.Send(new CrearInsumoCommand(request), ct);
        return CreatedAtRoute(nameof(ObtenerInsumo), new { id = creado.Id }, creado);
    }

    /// <summary>CU-70: edita la ficha. La unidad no cambia si ya tiene recetas o movimientos (422).</summary>
    [HttpPut("insumos/{id:guid}")]
    [Authorize(Policy = Permisos.InsumosGestionar)]
    [ProducesResponseType<InsumoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<InsumoDto> ActualizarInsumo(Guid id, ActualizarInsumoRequest request, CancellationToken ct) =>
        await mediator.Send(new ActualizarInsumoCommand(id, request), ct);

    /// <summary>CU-70: el stock mínimo y el costo en la sede de la sesión.</summary>
    [HttpPut("insumos/{id:guid}/local")]
    [Authorize(Policy = Permisos.InventarioOperar)]
    [ProducesResponseType<InsumoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<InsumoDto> ConfigurarInsumo(Guid id, ConfigurarInsumoRequest request, CancellationToken ct) =>
        await mediator.Send(new ConfigurarInsumoCommand(id, request), ct);

    /// <summary>CU-73: sube el stock y promedia el costo (RN-158). Todas las líneas o ninguna.</summary>
    [HttpPost("compras")]
    [Authorize(Policy = Permisos.InventarioOperar)]
    [ProducesResponseType<IReadOnlyList<MovimientoInventarioDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IReadOnlyList<MovimientoInventarioDto>> Comprar(RegistrarCompraRequest request, CancellationToken ct) =>
        await mediator.Send(new RegistrarCompraCommand(request), ct);

    /// <summary>CU-74: baja el stock por una pérdida. No puede ser más de lo que hay (422).</summary>
    [HttpPost("mermas")]
    [Authorize(Policy = Permisos.InventarioOperar)]
    [ProducesResponseType<IReadOnlyList<MovimientoInventarioDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IReadOnlyList<MovimientoInventarioDto>> Mermar(RegistrarMermaRequest request, CancellationToken ct) =>
        await mediator.Send(new RegistrarMermaCommand(request), ct);

    /// <summary>CU-75: conteo físico. Responde los ajustes hechos; si el stock cambió mientras se contaba, 409 (RN-159).</summary>
    [HttpPost("conteos")]
    [Authorize(Policy = Permisos.InventarioOperar)]
    [ProducesResponseType<IReadOnlyList<MovimientoInventarioDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IReadOnlyList<MovimientoInventarioDto>> Contar(RegistrarConteoRequest request, CancellationToken ct) =>
        await mediator.Send(new RegistrarConteoCommand(request), ct);

    /// <summary>CU-76: quién cambió el stock de la sede, cuándo y por qué.</summary>
    [HttpGet("movimientos")]
    [Authorize(Policy = Permisos.InventarioOperar)]
    [ProducesResponseType<ResultadoPaginado<MovimientoInventarioDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ResultadoPaginado<MovimientoInventarioDto>> ListarMovimientos(
        [FromQuery] ListarMovimientosQuery query, CancellationToken ct) => await mediator.Send(query, ct);
}
