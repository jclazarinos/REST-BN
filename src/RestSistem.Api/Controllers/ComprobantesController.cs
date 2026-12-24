using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Comprobantes;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// Comprobantes del local de la sesión: emitir y reenviar exigen comprobantes.emitir (Cajero); anular,
/// comprobantes.anular (Administrador de local); ver, cualquiera de los dos. Lo de otro local responde 404.
/// </summary>
[ApiController]
[Route("api/comprobantes")]
[Authorize]
[Produces("application/json")]
public sealed class ComprobantesController(IComprobanteService comprobantes) : ControllerBase
{
    /// <summary>
    /// CU-33: emite una nota de venta, boleta o factura para una cuenta PAGADA, con el siguiente correlativo de la serie
    /// del local (sin huecos). Boleta y factura se envían a SUNAT; si no responde, quedan Pendiente y la venta se guarda.
    /// Documento mal formado o factura sin RUC: 400. Cuenta no pagada, local sin serie, factura a un DNI o boleta de
    /// S/ 700 sin documento: 422. Ya tiene boleta o factura vigente: 409.
    /// </summary>
    [HttpPost("~/api/pedidos/{pedidoId:guid}/cuentas/{numero:int}/comprobantes")]
    [Authorize(Policy = Permisos.ComprobantesEmitir)]
    [ProducesResponseType<ComprobanteDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ComprobanteDto>> Emitir(Guid pedidoId, short numero, EmitirComprobanteRequest request, CancellationToken ct)
    {
        var emitido = await comprobantes.EmitirAsync(pedidoId, numero, request, ct);
        return CreatedAtRoute(nameof(ObtenerComprobante), new { id = emitido.Id }, emitido);
    }

    /// <summary>CU-49: comprobantes del local, del más reciente al más antiguo (filtros: fecha, tipo, estado, estadoSunat, bajaPendiente, numero).</summary>
    [HttpGet]
    [Authorize(Policy = Politicas.ComprobantesVer)]
    [ProducesResponseType<ResultadoPaginado<ComprobanteResumenDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ResultadoPaginado<ComprobanteResumenDto>> Listar([FromQuery] ListarComprobantesQuery query, CancellationToken ct) =>
        await comprobantes.ListarAsync(query, ct);

    /// <summary>CU-49: el comprobante con sus líneas y la bitácora de SUNAT (reimprimir es volver a pedirlo).</summary>
    [HttpGet("{id:guid}", Name = nameof(ObtenerComprobante))]
    [Authorize(Policy = Politicas.ComprobantesVer)]
    [ProducesResponseType<ComprobanteDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ComprobanteDto> ObtenerComprobante(Guid id, CancellationToken ct) => await comprobantes.ObtenerAsync(id, ct);

    /// <summary>CU-34: Emitido → Anulado con motivo; si SUNAT lo había aceptado, se comunica la baja (sin respuesta, queda pendiente, RN-140). Ya anulado: 422.</summary>
    [HttpPost("{id:guid}/anular")]
    [Authorize(Policy = Permisos.ComprobantesAnular)]
    [ProducesResponseType<ComprobanteDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ComprobanteDto> Anular(Guid id, AnularComprobanteRequest request, CancellationToken ct) =>
        await comprobantes.AnularAsync(id, request, ct);

    /// <summary>
    /// CU-37 y CU-67: reenvía a SUNAT una boleta o factura Pendiente, o la baja pendiente de una anulada. Nada que
    /// reenviar (aceptada, rechazada, baja ya aceptada o nota de venta): 422.
    /// </summary>
    [HttpPost("{id:guid}/reenviar")]
    [Authorize(Policy = Permisos.ComprobantesEmitir)]
    [ProducesResponseType<ComprobanteDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ComprobanteDto> Reenviar(Guid id, CancellationToken ct) => await comprobantes.ReenviarAsync(id, ct);
}
