using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Caja;
using RestSistem.Application.Common.Models;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// Turnos de caja. El cajero abre, ve y cierra SU turno (caja.operar); quien supervisa ve los cierres del local
/// (caja.ver_cierres). Un turno de otro local responde 404.
/// </summary>
[ApiController]
[Route("api/caja/turnos")]
[Authorize]
[Produces("application/json")]
public sealed class CajaController(ITurnoService turnos) : ControllerBase
{
    /// <summary>CU-29: abre el turno del cajero en el local de la sesión. Ya tiene uno abierto: 409.</summary>
    [HttpPost]
    [Authorize(Policy = Permisos.CajaOperar)]
    [ProducesResponseType<TurnoDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TurnoDto>> Abrir(AbrirTurnoRequest request, CancellationToken ct)
    {
        var turno = await turnos.AbrirAsync(request, ct);
        return CreatedAtRoute(nameof(ObtenerTurno), new { id = turno.Id }, turno);
    }

    /// <summary>
    /// CU-68: si el local de la sesión tiene alguna caja abierta (RN-152: sin ella no se abren pedidos nuevos). Lo consulta
    /// cualquier sesión: el mesero no tiene caja.operar. No dice de quién es la caja ni cuánto hay.
    /// </summary>
    [HttpGet("/api/caja/estado")]
    [ProducesResponseType<EstadoCajaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<EstadoCajaDto> Estado(CancellationToken ct) => await turnos.EstadoAsync(ct);

    /// <summary>CU-46: mi turno abierto, con lo cobrado por método y el efectivo esperado hasta ahora. Sin turno: 404.</summary>
    [HttpGet("actual")]
    [Authorize(Policy = Permisos.CajaOperar)]
    [ProducesResponseType<TurnoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<TurnoDto> MiTurno(CancellationToken ct) => await turnos.ObtenerActualAsync(ct);

    /// <summary>
    /// CU-30: cierra mi turno con el efectivo contado; guarda esperado (inicial + efectivo), declarado y diferencia.
    /// Sin turno abierto: 404. Si se guarda un cobro a la vez: 409.
    /// Si es la última caja abierta del local y quedan pedidos sin cobrar: 422 (RN-154).
    /// </summary>
    [HttpPost("actual/cerrar")]
    [Authorize(Policy = Permisos.CajaOperar)]
    [ProducesResponseType<TurnoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<TurnoDto> Cerrar(CerrarTurnoRequest request, CancellationToken ct) => await turnos.CerrarAsync(request, ct);

    /// <summary>CU-31: turnos del local, del más reciente al más antiguo (filtros: fecha de Lima, cajeroId, abiertos).</summary>
    [HttpGet]
    [Authorize(Policy = Permisos.CajaVerCierres)]
    [ProducesResponseType<ResultadoPaginado<TurnoResumenDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ResultadoPaginado<TurnoResumenDto>> Listar([FromQuery] ListarTurnosQuery query, CancellationToken ct) =>
        await turnos.ListarAsync(query, ct);

    /// <summary>CU-31: los cajeros con turnos en el local, por nombre (para filtrar los cierres).</summary>
    [HttpGet("cajeros")]
    [Authorize(Policy = Permisos.CajaVerCierres)]
    [ProducesResponseType<IReadOnlyList<CajeroDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IReadOnlyList<CajeroDto>> Cajeros(CancellationToken ct) => await turnos.CajerosAsync(ct);

    /// <summary>CU-31: un turno del local con lo cobrado por método.</summary>
    [HttpGet("{id:guid}", Name = nameof(ObtenerTurno))]
    [Authorize(Policy = Permisos.CajaVerCierres)]
    [ProducesResponseType<TurnoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<TurnoDto> ObtenerTurno(Guid id, CancellationToken ct) => await turnos.ObtenerAsync(id, ct);
}
