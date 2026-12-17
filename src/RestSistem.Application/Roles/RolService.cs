using System.ComponentModel.DataAnnotations;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Roles;

public sealed record PermisoDto(string Codigo, string Modulo, string Descripcion);

/// <summary>
/// Un rol con sus permisos. Asignaciones = cuántas personas lo tienen en algún local. Codigo: la identidad estable de un
/// rol base ("cajero"), aunque lo renombren; null en los roles propios (RN-112).
/// </summary>
public sealed record RolDto(
    Guid Id,
    string Nombre,
    string? Descripcion,
    bool EsSistema,
    string? Codigo,
    IReadOnlyList<string> Permisos,
    int Asignaciones);

public sealed record GuardarRolRequest
{
    [Required, StringLength(Rol.NombreMaxLength, MinimumLength = 2)]
    public required string Nombre { get; init; }

    [StringLength(Rol.DescripcionMaxLength)]
    public string? Descripcion { get; init; }

    /// <summary>Códigos de permiso (ver GET /api/permisos). La lista reemplaza a la anterior.</summary>
    [Required]
    public required IReadOnlyList<string> Permisos { get; init; }
}

public interface IRolService
{
    Task<IReadOnlyList<PermisoDto>> CatalogoPermisosAsync(CancellationToken ct);
    Task<IReadOnlyList<RolDto>> ListarAsync(CancellationToken ct);
    Task<RolDto> ObtenerAsync(Guid id, CancellationToken ct);
    Task<RolDto> CrearAsync(GuardarRolRequest request, CancellationToken ct);
    Task<RolDto> ActualizarAsync(Guid id, GuardarRolRequest request, CancellationToken ct);
    Task EliminarAsync(Guid id, CancellationToken ct);
}

/// <summary>
/// Los roles son datos de los dueños: se crean, se renombran y se les cambian permisos.
/// Los permisos, en cambio, solo se ELIGEN del catálogo (no se inventan desde la API).
/// </summary>
internal sealed class RolService(IAppDbContext db) : IRolService
{
    public async Task<IReadOnlyList<PermisoDto>> CatalogoPermisosAsync(CancellationToken ct) =>
        await db.Permisos.AsNoTracking()
            .OrderBy(p => p.Modulo).ThenBy(p => p.Codigo)
            .Select(p => new PermisoDto(p.Codigo, p.Modulo, p.Descripcion))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<RolDto>> ListarAsync(CancellationToken ct) =>
        await Proyectar(db.Roles.AsNoTracking().OrderBy(r => r.Nombre)).ToListAsync(ct);

    public async Task<RolDto> ObtenerAsync(Guid id, CancellationToken ct) =>
        await Proyectar(db.Roles.AsNoTracking().Where(r => r.Id == id)).FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Rol", id);

    public async Task<RolDto> CrearAsync(GuardarRolRequest request, CancellationToken ct)
    {
        var rol = new Rol { Nombre = "" };
        await AplicarAsync(rol, request, ct);
        db.Roles.Add(rol);
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(rol.Id, ct);
    }

    public async Task<RolDto> ActualizarAsync(Guid id, GuardarRolRequest request, CancellationToken ct)
    {
        var rol = await db.Roles.Include(r => r.Permisos).FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new NoEncontradoException("Rol", id);
        await AplicarAsync(rol, request, ct);
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(rol.Id, ct);
    }

    public async Task EliminarAsync(Guid id, CancellationToken ct)
    {
        var rol = await db.Roles.FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new NoEncontradoException("Rol", id);

        if (rol.EsSistema)
        {
            throw new ReglaNegocioException($"El rol '{rol.Nombre}' es un rol base del sistema: se puede editar, pero no eliminar.");
        }

        var asignaciones = await db.UsuarioLocales.CountAsync(ul => ul.RolId == id, ct);
        if (asignaciones > 0)
        {
            throw new ConflictoException($"El rol '{rol.Nombre}' está asignado a {asignaciones} persona(s). Reasígnalas antes de eliminarlo.");
        }

        db.Roles.Remove(rol); // cascade borra sus rol_permisos
        await db.SaveChangesAsync(ct);
    }

    private async Task AplicarAsync(Rol rol, GuardarRolRequest request, CancellationToken ct)
    {
        var nombre = request.Nombre.Trim();
        var nombreLower = nombre.ToLower();
        if (await db.Roles.AnyAsync(r => r.Nombre.ToLower() == nombreLower && r.Id != rol.Id, ct))
        {
            throw new ConflictoException($"Ya existe un rol llamado '{nombre}'.");
        }

        var codigos = request.Permisos.Select(p => p.Trim()).Distinct().ToList();
        var permisos = await db.Permisos.Where(p => codigos.Contains(p.Codigo)).ToListAsync(ct);
        var desconocidos = codigos.Except(permisos.Select(p => p.Codigo)).ToList();
        if (desconocidos.Count > 0)
        {
            throw new ReglaNegocioException($"Permisos que no existen en el catálogo: {string.Join(", ", desconocidos)}.");
        }

        rol.Nombre = nombre;
        rol.Descripcion = string.IsNullOrWhiteSpace(request.Descripcion) ? null : request.Descripcion.Trim();

        // Sincroniza el conjunto: quita los que ya no van y agrega los nuevos (no borra y recrea todo).
        var nuevos = permisos.Select(p => p.Id).ToHashSet();
        foreach (var quitar in rol.Permisos.Where(rp => !nuevos.Contains(rp.PermisoId)).ToList())
        {
            rol.Permisos.Remove(quitar);
        }

        var actuales = rol.Permisos.Select(rp => rp.PermisoId).ToHashSet();
        foreach (var permiso in permisos.Where(p => !actuales.Contains(p.Id)))
        {
            rol.Permisos.Add(new RolPermiso { Rol = rol, Permiso = permiso });
        }
    }

    private IQueryable<RolDto> Proyectar(IQueryable<Rol> roles) =>
        roles.Select(r => new RolDto(
            r.Id,
            r.Nombre,
            r.Descripcion,
            r.EsSistema,
            r.Codigo,
            r.Permisos.Select(rp => rp.Permiso.Codigo).OrderBy(c => c).ToList(),
            db.UsuarioLocales.Count(ul => ul.RolId == r.Id)));
}