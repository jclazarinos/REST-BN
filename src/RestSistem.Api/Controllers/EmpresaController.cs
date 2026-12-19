using Mediator;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Empresas;
using RestSistem.Application.Empresas.Comandos;
using RestSistem.Application.Empresas.Consultas;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// CU-63: la empresa que emite los comprobantes (una sola, RN-128). Solo los dueños (locales.gestionar). Sus datos se
/// copian en cada comprobante al emitirlo (RN-127), para la representación impresa.
/// </summary>
[ApiController]
[Route("api/empresa")]
[Authorize(Policy = Permisos.LocalesGestionar)]
[Produces("application/json")]
public sealed class EmpresaController(IMediator mediator) : ControllerBase
{
    /// <summary>Los datos de la empresa. Aún sin configurar: 404.</summary>
    [HttpGet]
    [ProducesResponseType<EmpresaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<EmpresaDto> Obtener(CancellationToken ct) => await mediator.Send(new ObtenerEmpresaQuery(), ct);

    /// <summary>La crea la primera vez y después la actualiza. RUC sin su verificador o longitudes: 400.</summary>
    [HttpPut]
    [ProducesResponseType<EmpresaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<EmpresaDto> Guardar(GuardarEmpresaRequest request, CancellationToken ct) =>
        await mediator.Send(new GuardarEmpresaCommand(request), ct);
}
