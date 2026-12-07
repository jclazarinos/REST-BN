using System.ComponentModel.DataAnnotations;
using RestSistem.Application.Common.Models;
using RestSistem.Domain.Entities;
using RestSistem.Domain.Enums;

namespace RestSistem.Application.Usuarios;

/// <summary>Usuario visible por la API. NUNCA incluye PasswordHash.</summary>
public sealed record UsuarioDto(Guid Id, string Nombre, string Email, RolLegacy Rol, bool Activo, DateTime CreadoEn)
{
    public static UsuarioDto Desde(Usuario u) => new(u.Id, u.Nombre, u.Email, u.Rol, u.Activo, u.CreadoEn);
}

public sealed record CrearUsuarioRequest
{
    [Required, StringLength(Usuario.NombreMaxLength, MinimumLength = 2)]
    public required string Nombre { get; init; }

    [Required, EmailAddress, StringLength(Usuario.EmailMaxLength)]
    public required string Email { get; init; }

    [Required, StringLength(100, MinimumLength = 8)]
    public required string Password { get; init; }

    [Required, EnumDataType(typeof(RolLegacy))]
    public required RolLegacy Rol { get; init; }
}

public sealed record ListarUsuariosQuery : PaginacionQuery
{
    public RolLegacy? Rol { get; init; }
}
