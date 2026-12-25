using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Locales;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>Sedes del restaurante (permiso locales.gestionar: por defecto, solo los dueños).</summary>
[ApiController]
[Route("api/locales")]
[Authorize(Policy = Permisos.LocalesGestionar)]
[Produces("application/json")]
public sealed class LocalesController(ILocalService locales) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ResultadoPaginado<LocalDto>>(StatusCodes.Status200OK)]
    public async Task<ResultadoPaginado<LocalDto>> Listar([FromQuery] ListarLocalesQuery query, CancellationToken ct) =>
        await locales.ListarAsync(query, ct);

    [HttpGet("{id:guid}", Name = nameof(ObtenerLocal))]
    [ProducesResponseType<LocalDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<LocalDto> ObtenerLocal(Guid id, CancellationToken ct) =>
        await locales.ObtenerAsync(id, ct);

    [HttpPost]
    [ProducesResponseType<LocalDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<LocalDto>> Crear(GuardarLocalRequest request, CancellationToken ct)
    {
        var creado = await locales.CrearAsync(request, ct);
        return CreatedAtRoute(nameof(ObtenerLocal), new { id = creado.Id }, creado);
    }

    /// <summary>
    /// Actualiza todos los datos del local. Para "cerrarlo", envía activo: false (no hay borrado): 422 si es el único
    /// activo o si tiene turnos de caja o pedidos abiertos (RN-136).
    /// </summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType<LocalDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<LocalDto> Actualizar(Guid id, ActualizarLocalRequest request, CancellationToken ct) =>
        await locales.ActualizarAsync(id, request, ct);
}