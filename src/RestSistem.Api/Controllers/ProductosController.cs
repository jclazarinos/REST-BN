using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Productos;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// Catálogo maestro de productos (CU-11). Todo, incluida la lectura, exige carta.gestionar:
/// es la vista de los dueños (precio base, en qué sedes está). El personal usa GET /api/carta.
/// No hay DELETE: un producto se desactiva con PUT (activo = false).
/// </summary>
[ApiController]
[Route("api/productos")]
[Authorize(Policy = Permisos.CartaGestionar)]
[Produces("application/json")]
public sealed class ProductosController(IProductoService productos) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ResultadoPaginado<ProductoDto>>(StatusCodes.Status200OK)]
    public async Task<ResultadoPaginado<ProductoDto>> Listar([FromQuery] ListarProductosQuery query, CancellationToken ct) =>
        await productos.ListarAsync(query, ct);

    [HttpGet("{id:guid}", Name = nameof(ObtenerProducto))]
    [ProducesResponseType<ProductoDetalleDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ProductoDetalleDto> ObtenerProducto(Guid id, CancellationToken ct) =>
        await productos.ObtenerAsync(id, ct);

    [HttpPost]
    [ProducesResponseType<ProductoDetalleDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ProductoDetalleDto>> Crear(GuardarProductoRequest request, CancellationToken ct)
    {
        var creado = await productos.CrearAsync(request, ct);
        return CreatedAtRoute(nameof(ObtenerProducto), new { id = creado.Id }, creado);
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType<ProductoDetalleDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ProductoDetalleDto> Actualizar(Guid id, ActualizarProductoRequest request, CancellationToken ct) =>
        await productos.ActualizarAsync(id, request, ct);

    /// <summary>CU-12: ofrece el producto en una sede, o reemplaza su precio y visibilidad. Sin precio, toma el precio base.</summary>
    [HttpPut("{id:guid}/locales/{localId:guid}")]
    [ProducesResponseType<ProductoDetalleDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ProductoDetalleDto> Publicar(Guid id, Guid localId, PublicarProductoRequest request, CancellationToken ct) =>
        await productos.PublicarAsync(id, localId, request, ct);

    /// <summary>
    /// CU-65: publica en la sede, al precio base, todos los productos activos que le faltan (o los de una categoría).
    /// No toca lo ya publicado (RN-137).
    /// </summary>
    [HttpPost("locales/{localId:guid}/completar")]
    [ProducesResponseType<CartaCompletadaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<CartaCompletadaDto> CompletarCarta(Guid localId, CompletarCartaRequest request, CancellationToken ct) =>
        await productos.CompletarCartaAsync(localId, request, ct);

    /// <summary>CU-12: retira el producto de esa sede (deja de existir allí; el catálogo maestro no cambia).</summary>
    [HttpDelete("{id:guid}/locales/{localId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Retirar(Guid id, Guid localId, CancellationToken ct)
    {
        await productos.RetirarAsync(id, localId, ct);
        return NoContent();
    }
}
