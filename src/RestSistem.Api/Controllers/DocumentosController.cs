using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Documentos;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>CU-38: consulta de DNI o RUC para emitir comprobantes (comprobantes.emitir), con caché delante del proveedor.</summary>
[ApiController]
[Route("api/documentos")]
[Authorize(Policy = Permisos.ComprobantesEmitir)]
[Produces("application/json")]
public sealed class DocumentosController(IConsultaDocumentoService documentos) : ControllerBase
{
    /// <summary>
    /// GET /api/documentos/RUC/20131312955. Formato inválido (o verificador del RUC incorrecto) o tipo que no es DNI ni
    /// RUC: 400. No existe: 404. El proveedor no responde y no hay nada guardado: 503 (si hay una consulta vencida, se
    /// devuelve con desactualizado = true).
    /// </summary>
    [HttpGet("{tipo}/{numero}")]
    [ProducesResponseType<DocumentoConsultadoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<DocumentoConsultadoDto> Consultar([FromRoute] ConsultarDocumentoRequest request, CancellationToken ct) =>
        await documentos.ConsultarAsync(request, ct);
}
