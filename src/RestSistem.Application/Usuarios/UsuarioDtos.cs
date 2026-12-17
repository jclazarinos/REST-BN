using System.ComponentModel.DataAnnotations;

using RestSistem.Application.Common.Models;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Usuarios;

/// <summary>Usuario visible por la API. NUNCA incluye PasswordHash.</summary>
public sealed record UsuarioDto(Guid Id, string Nombre, string Email, bool EsSuperAdmin, bool Activo, DateTime CreadoEn)
{
    public static UsuarioDto Desde(Usuario u) => new(u.Id, u.Nombre, u.Email, u.EsSuperAdmin, u.Activo, u.CreadoEn);
}

/// <summary>Un local donde trabaja el usuario y con qué rol.</summary>
public sealed record AsignacionDto(Guid LocalId, string Local, Guid RolId, string Rol, bool Activo);

public sealed record UsuarioDetalleDto(
    Guid Id,
    string Nombre,
    string Email,
    bool EsSuperAdmin,
    bool Activo,
    DateTime CreadoEn,
    IReadOnlyList<AsignacionDto> Locales);

public sealed record CrearUsuarioRequest
{
    [Required, StringLength(Usuario.NombreMaxLength, MinimumLength = 2)]
    public required string Nombre { get; init; }

    [Required, EmailAddress, StringLength(Usuario.EmailMaxLength)]
    public required string Email { get; init; }

    [Required, StringLength(100, MinimumLength = 8)]
    public required string Password { get; init; }

    /// <summary>Local donde trabajará. El administrador de un local solo puede usar el suyo (o dejarlo vacío).</summary>
    public Guid? LocalId { get; init; }

    /// <summary>Rol en ese local. Obligatorio salvo para super admin creando un usuario sin asignación.</summary>
    public Guid? RolId { get; init; }
}

public sealed record AsignarLocalRequest
{
    public required Guid RolId { get; init; }

    public bool Activo { get; init; } = true;
}

public sealed record ListarUsuariosQuery : PaginacionQuery
{
    [StringLength(100)]
    public string? Buscar { get; init; }

    /// <summary>Solo el personal de este local.</summary>
    public Guid? LocalId { get; init; }
}