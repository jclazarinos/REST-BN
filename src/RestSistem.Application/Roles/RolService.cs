using System.ComponentModel.DataAnnotations;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Application.Roles;

public sealed record PermisoDto(string Codigo, string Modulo, string Descripcion);

/// <summary>
/// Un rol con sus permisos. Asignaciones = cuántas personas lo tienen en algún local. Codigo: la identidad estable de un
/// rol base ("cajero"), aunque lo renombren; null en los roles propios (RN-112). Version: se devuelve tal cual al guardar
/// (RN-148).
/// </summary>
public sealed record RolDto(
    Guid Id,
    string Nombre,
    string? Descripcion,
    bool EsSistema,
    string? Codigo,
    IReadOnlyList<string> Permisos,
    int Asignaciones,
    uint Version);

public record GuardarRolRequest
{
    [Required, StringLength(Rol.NombreMaxLength, MinimumLength = 2)]
    public required string Nombre { get; init; }

    [StringLength(Rol.DescripcionMaxLength)]
    public string? Descripcion { get; init; }

    /// <summary>Códigos de permiso (ver GET /api/permisos). La lista reemplaza a la anterior.</summary>
    [Required]
    public required IReadOnlyList<string> Permisos { get; init; }
}

public sealed record ActualizarRolRequest : GuardarRolRequest
{
    /// <summary>La versión que devolvió el rol al abrirlo (RN-148). Si alguien lo cambió después, 409.</summary>
    [Required]
    public uint? Version { get; init; }
}

public interface IRolService
{
    Task<IReadOnlyList<PermisoDto>> CatalogoPermisosAsync(CancellationToken ct);
    Task<IReadOnlyList<RolDto>> ListarAsync(CancellationToken ct);
    Task<RolDto> ObtenerAsync(Guid id, CancellationToken ct);
    Task<RolDto> CrearAsync(GuardarRolRequest request, CancellationToken ct);
    Task<RolDto> ActualizarAsync(Guid id, ActualizarRolRequest request, CancellationToken ct);
    Task EliminarAsync(Guid id, CancellationToken ct);
}

/// <summary>
/// Los roles son datos de los dueños: se crean, se renombran y se les cambian permisos.
/// Los permisos, en cambio, solo se ELIGEN del catálogo (no se inventan desde la API), y nadie gestiona un rol con más
/// permisos que los suyos (RN-147).
/// </summary>
internal sealed class RolService(IAppDbContext db, IUsuarioActual actual) : IRolService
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
        ExigirPermisosPropios("crear", request.Permisos);

        var rol = new Rol { Nombre = "" };
        await AplicarAsync(rol, request, ct);
        db.Roles.Add(rol);
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(rol.Id, ct);
    }

    public async Task<RolDto> ActualizarAsync(Guid id, ActualizarRolRequest request, CancellationToken ct)
    {
        var leido = await db.Roles.Include(r => r.Permisos).ThenInclude(rp => rp.Permiso)
            .Where(r => r.Id == id)
            .Select(r => new { Rol = r, Version = EF.Property<uint>(r, PropiedadVersion) })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Rol", id);
        var rol = leido.Rol;
        var anteriores = rol.Permisos.Select(rp => rp.Permiso.Codigo).ToList();
        ExigirPermisosPropios("editar", anteriores.Union(request.Permisos));

        // RN-148: la versión viajó hasta la pantalla y volvió. Si alguien guarda después de esta lectura, lo ataja el
        // UPDATE con "AND xmin = @leido" (también 409).
        if (leido.Version != request.Version)
        {
            throw new ConflictoException(
                "Otra persona modificó este rol después de que lo abriste. Vuelve a cargarlo e intenta de nuevo.");
        }

        await AplicarAsync(rol, request, ct);
        if (anteriores.Contains(Permisos.CajaOperar) && !rol.Permisos.Any(rp => rp.Permiso.Codigo == Permisos.CajaOperar))
        {
            await ExigirCajasCerradasAsync(rol, ct);
        }

        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(rol.Id, ct);
    }

    public async Task EliminarAsync(Guid id, CancellationToken ct)
    {
        var rol = await db.Roles.Include(r => r.Permisos).ThenInclude(rp => rp.Permiso).FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new NoEncontradoException("Rol", id);
        ExigirPermisosPropios("eliminar", rol.Permisos.Select(rp => rp.Permiso.Codigo));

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

    /// <summary>
    /// RN-147, anti-escalada: la misma regla que al asignar un rol. Sin ella, quien solo gestiona roles se daría
    /// cualquier permiso editando el suyo. Al editar cuentan los que tenía y los que tendrá.
    /// </summary>
    private void ExigirPermisosPropios(string accion, IEnumerable<string> permisos)
    {
        var ajenos = permisos.Where(p => !actual.TienePermiso(p)).Distinct().Order().ToList();
        if (ajenos.Count > 0)
        {
            throw new AccesoDenegadoException(
                $"No puedes {accion} un rol con permisos que tú no tienes: {string.Join(", ", ajenos)}.");
        }
    }

    /// <summary>
    /// RN-149: el mismo cuidado que RN-139 al cambiarle el rol a una persona. Solo el cajero cierra su turno: si su rol
    /// pierde caja.operar con la caja abierta, quedaría abierta para siempre.
    /// </summary>
    private async Task ExigirCajasCerradasAsync(Rol rol, CancellationToken ct)
    {
        var abierto = await db.TurnosCaja.AsNoTracking()
            .Where(t => t.CerradoEn == null
                && db.UsuarioLocales.Any(ul => ul.RolId == rol.Id && ul.UsuarioId == t.CajeroId && ul.LocalId == t.LocalId))
            .OrderBy(t => t.CreadoEn)
            .Select(t => new { Cajero = t.Cajero.Nombre, Local = t.Local.Nombre })
            .FirstOrDefaultAsync(ct);
        if (abierto is not null)
        {
            throw new ReglaNegocioException(
                $"{abierto.Cajero} tiene la caja abierta en '{abierto.Local}' con este rol y nadie más puede cerrarla. " +
                "Primero debe cerrar su turno.");
        }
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

    /// <summary>La versión (xmin) es una propiedad sombra: el dominio no sabe de persistencia. La configura RolConfiguration.</summary>
    private const string PropiedadVersion = "Version";

    private IQueryable<RolDto> Proyectar(IQueryable<Rol> roles) =>
        roles.Select(r => new RolDto(
            r.Id,
            r.Nombre,
            r.Descripcion,
            r.EsSistema,
            r.Codigo,
            r.Permisos.Select(rp => rp.Permiso.Codigo).OrderBy(c => c).ToList(),
            db.UsuarioLocales.Count(ul => ul.RolId == r.Id),
            EF.Property<uint>(r, PropiedadVersion)));
}