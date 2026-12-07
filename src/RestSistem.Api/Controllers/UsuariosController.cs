using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RestSistem.Api.Infraestructura;
using RestSistem.Application.Common.Models;
using RestSistem.Application.Usuarios;

namespace RestSistem.Api.Controllers;

/// <summary>Gestión del personal. Solo Admin.</summary>
[ApiController]
[Route("api/usuarios")]
[Authorize(Roles = Roles.Admin)]
[Produces("application/json")]
public sealed class UsuariosController(IUsuarioService usuarios) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ResultadoPaginado<UsuarioDto>>(StatusCodes.Status200OK)]
    public async Task<ResultadoPaginado<UsuarioDto>> Listar([FromQuery] ListarUsuariosQuery query, CancellationToken ct) =>
        await usuarios.ListarAsync(query, ct);

    [HttpGet("{id:guid}", Name = nameof(ObtenerUsuario))]
    [ProducesResponseType<UsuarioDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<UsuarioDto> ObtenerUsuario(Guid id, CancellationToken ct) =>
        await usuarios.ObtenerAsync(id, ct);

    [HttpPost]
    [ProducesResponseType<UsuarioDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<UsuarioDto>> Crear(CrearUsuarioRequest request, CancellationToken ct)
    {
        var creado = await usuarios.CrearAsync(request, ct);
        return CreatedAtRoute(nameof(ObtenerUsuario), new { id = creado.Id }, creado);
    }
}
