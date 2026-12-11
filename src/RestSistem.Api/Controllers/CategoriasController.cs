using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RestSistem.Application.Categorias;
using RestSistem.Application.Common.Models;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// Categorías del menú. MÓDULO DE REFERENCIA para nuevos controllers:
/// controller delgado (sin lógica ni try/catch), DTOs, CancellationToken, códigos HTTP documentados.
/// </summary>
[ApiController]
[Route("api/categorias")]
[Authorize] // Cualquier usuario autenticado puede leer.
[Produces("application/json")]
public sealed class CategoriasController(ICategoriaService categorias) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ResultadoPaginado<CategoriaDto>>(StatusCodes.Status200OK)]
    public async Task<ResultadoPaginado<CategoriaDto>> Listar([FromQuery] ListarCategoriasQuery query, CancellationToken ct) =>
        await categorias.ListarAsync(query, ct);

    [HttpGet("{id:guid}", Name = nameof(ObtenerCategoria))]
    [ProducesResponseType<CategoriaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<CategoriaDto> ObtenerCategoria(Guid id, CancellationToken ct) =>
        await categorias.ObtenerAsync(id, ct);

    [HttpPost]
    [Authorize(Policy = Permisos.CartaGestionar)]
    [ProducesResponseType<CategoriaDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CategoriaDto>> Crear(CrearCategoriaRequest request, CancellationToken ct)
    {
        var creada = await categorias.CrearAsync(request, ct);
        return CreatedAtRoute(nameof(ObtenerCategoria), new { id = creada.Id }, creada);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = Permisos.CartaGestionar)]
    [ProducesResponseType<CategoriaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<CategoriaDto> Actualizar(Guid id, ActualizarCategoriaRequest request, CancellationToken ct) =>
        await categorias.ActualizarAsync(id, request, ct);

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = Permisos.CartaGestionar)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Eliminar(Guid id, CancellationToken ct)
    {
        await categorias.EliminarAsync(id, ct);
        return NoContent();
    }
}
