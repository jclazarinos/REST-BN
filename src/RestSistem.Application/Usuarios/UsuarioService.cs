using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Auth;
using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Models;
using RestSistem.Domain.Entities;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Application.Usuarios;

public interface IUsuarioService
{
    Task<ResultadoPaginado<UsuarioDetalleDto>> ListarAsync(ListarUsuariosQuery query, CancellationToken ct);
    Task<IReadOnlyList<RolAsignableDto>> RolesAsignablesAsync(CancellationToken ct);
    Task<UsuarioDetalleDto> ObtenerAsync(Guid id, CancellationToken ct);
    Task<UsuarioDetalleDto> ObtenerPropioAsync(CancellationToken ct);
    Task<UsuarioDetalleDto> CrearAsync(CrearUsuarioRequest request, CancellationToken ct);
    Task<UsuarioDetalleDto> AsignarLocalAsync(Guid usuarioId, Guid localId, AsignarLocalRequest request, CancellationToken ct);
    Task QuitarLocalAsync(Guid usuarioId, Guid localId, CancellationToken ct);
    Task<UsuarioDetalleDto> ActualizarAsync(Guid id, ActualizarUsuarioRequest request, CancellationToken ct);
    Task RestablecerPasswordAsync(Guid id, RestablecerPasswordRequest request, CancellationToken ct);
}

/// <summary>
/// Gestión del personal. Reglas de seguridad para quien NO es super admin:
/// 1) alcance: solo el personal de su local; 2) no escalar: solo asigna roles cuyos permisos él tiene;
/// 3) no a sí mismo: no cambia su propia asignación.
/// </summary>
internal sealed class UsuarioService(
    IAppDbContext db,
    IPasswordHasher passwordHasher,
    IUsuarioActual actual,
    TimeProvider reloj) : IUsuarioService
{
    public async Task<ResultadoPaginado<UsuarioDetalleDto>> ListarAsync(ListarUsuariosQuery query, CancellationToken ct)
    {
        var alcance = Alcance();
        var q = db.Usuarios.AsNoTracking();

        if (alcance is { } local)
        {
            q = q.Where(u => u.Locales.Any(ul => ul.LocalId == local));
        }

        if (query.LocalId is { } filtro)
        {
            q = q.Where(u => u.Locales.Any(ul => ul.LocalId == filtro));
        }

        if (!string.IsNullOrWhiteSpace(query.Buscar))
        {
            var texto = query.Buscar.Trim().ToLower();
            q = q.Where(u => u.Nombre.ToLower().Contains(texto) || u.Email.Contains(texto));
        }

        return await q
            .OrderBy(u => u.Nombre)
            .Select(u => new UsuarioDetalleDto(u.Id, u.Nombre, u.Email, u.EsSuperAdmin, u.Activo, u.CreadoEn,
                u.Locales
                    .Where(ul => alcance == null || ul.LocalId == alcance) // no revela dónde más trabaja
                    .OrderBy(ul => ul.Local.Nombre)
                    .Select(ul => new AsignacionDto(ul.LocalId, ul.Local.Nombre, ul.RolId, ul.Rol.Nombre, ul.Activo))
                    .ToList()))
            .PaginarAsync(query, ct);
    }

    /// <summary>
    /// CU-66: los roles que quien pregunta puede dar, con la misma regla que ValidarAsignacionAsync (RN-07). GET /api/roles
    /// sigue siendo de los dueños: aquí no se ven ni los permisos ni los roles que no puede asignar.
    /// </summary>
    public async Task<IReadOnlyList<RolAsignableDto>> RolesAsignablesAsync(CancellationToken ct)
    {
        var roles = await db.Roles.AsNoTracking()
            .OrderBy(r => r.Nombre)
            .Select(r => new { r.Id, r.Nombre, r.Descripcion, Permisos = r.Permisos.Select(p => p.Permiso.Codigo).ToList() })
            .ToListAsync(ct);

        return roles
            .Where(r => r.Permisos.TrueForAll(actual.TienePermiso))
            .Select(r => new RolAsignableDto(r.Id, r.Nombre, r.Descripcion))
            .ToList();
    }

    public Task<UsuarioDetalleDto> ObtenerAsync(Guid id, CancellationToken ct) => ObtenerConAlcanceAsync(id, Alcance(), ct);

    /// <summary>El propio perfil (GET /api/auth/me): sin reglas de alcance, con todos sus locales.</summary>
    public Task<UsuarioDetalleDto> ObtenerPropioAsync(CancellationToken ct) => ObtenerConAlcanceAsync(actual.Id, null, ct);

    private async Task<UsuarioDetalleDto> ObtenerConAlcanceAsync(Guid id, Guid? alcance, CancellationToken ct)
    {
        var usuario = await db.Usuarios.AsNoTracking()
            .Where(u => u.Id == id)
            .Select(u => new
            {
                u.Id,
                u.Nombre,
                u.Email,
                u.EsSuperAdmin,
                u.Activo,
                u.CreadoEn,
                Locales = u.Locales
                    .Where(ul => alcance == null || ul.LocalId == alcance) // no revela dónde más trabaja
                    .OrderBy(ul => ul.Local.Nombre)
                    .Select(ul => new AsignacionDto(ul.LocalId, ul.Local.Nombre, ul.RolId, ul.Rol.Nombre, ul.Activo))
                    .ToList(),
            })
            .FirstOrDefaultAsync(ct);

        // Fuera de su alcance responde 404, no 403: no confirma que el usuario exista.
        if (usuario is null || (alcance is not null && usuario.Locales.Count == 0))
        {
            throw new NoEncontradoException("Usuario", id);
        }

        return new UsuarioDetalleDto(usuario.Id, usuario.Nombre, usuario.Email, usuario.EsSuperAdmin,
            usuario.Activo, usuario.CreadoEn, usuario.Locales);
    }

    public async Task<UsuarioDetalleDto> CrearAsync(CrearUsuarioRequest request, CancellationToken ct)
    {
        var email = Usuario.NormalizarEmail(request.Email);
        if (await db.Usuarios.AnyAsync(u => u.Email == email, ct))
        {
            throw new ConflictoException($"Ya existe un usuario con el email '{email}'.");
        }

        // El administrador de un local crea personal directamente en su local.
        var localId = actual.EsSuperAdmin ? request.LocalId : request.LocalId ?? Alcance();
        if (!actual.EsSuperAdmin && request.RolId is null)
        {
            throw new ReglaNegocioException("Indica el rol que tendrá en tu local.");
        }
        if (localId.HasValue != request.RolId.HasValue)
        {
            throw new ReglaNegocioException("Indica el local y el rol juntos (o ninguno de los dos).");
        }

        var usuario = new Usuario
        {
            Nombre = request.Nombre.Trim(),
            Email = email,
            PasswordHash = passwordHasher.Hash(request.Password),
        };

        if (localId is { } local && request.RolId is { } rolId)
        {
            ValidarAlcance(local);
            await ValidarAsignacionAsync(local, rolId, ct);
            usuario.Locales.Add(new UsuarioLocal { LocalId = local, RolId = rolId });
        }

        db.Usuarios.Add(usuario);
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(usuario.Id, ct);
    }

    public async Task<UsuarioDetalleDto> AsignarLocalAsync(
        Guid usuarioId, Guid localId, AsignarLocalRequest request, CancellationToken ct)
    {
        ValidarAlcance(localId);
        var usuario = await ObtenerObjetivoAsync(usuarioId, ct);
        await ValidarAsignacionAsync(localId, request.RolId, ct);

        var asignacion = await db.UsuarioLocales.FirstOrDefaultAsync(ul => ul.UsuarioId == usuario.Id && ul.LocalId == localId, ct);
        if (asignacion is null)
        {
            db.UsuarioLocales.Add(new UsuarioLocal { UsuarioId = usuario.Id, LocalId = localId, RolId = request.RolId, Activo = request.Activo });
        }
        else
        {
            // RN-139: si deja de poder operar la caja de este local, nadie cerraría su turno.
            if (!request.Activo || !await PuedeOperarCajaAsync(request.RolId, ct))
            {
                await ExigirCajaCerradaAsync(usuario, localId, ct);
            }

            asignacion.RolId = request.RolId;
            asignacion.Activo = request.Activo;
        }

        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(usuario.Id, ct);
    }

    public async Task QuitarLocalAsync(Guid usuarioId, Guid localId, CancellationToken ct)
    {
        ValidarAlcance(localId);
        var usuario = await ObtenerObjetivoAsync(usuarioId, ct);

        var asignacion = await db.UsuarioLocales.FirstOrDefaultAsync(ul => ul.UsuarioId == usuario.Id && ul.LocalId == localId, ct)
            ?? throw new NoEncontradoException("Asignación al local", localId);
        await ExigirCajaCerradaAsync(usuario, localId, ct);

        db.UsuarioLocales.Remove(asignacion);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>CU-57: nombre y activo. Desactivar corta sus sesiones (RN-120); el login ya rechaza a un inactivo (RN-01).</summary>
    public async Task<UsuarioDetalleDto> ActualizarAsync(Guid id, ActualizarUsuarioRequest request, CancellationToken ct)
    {
        var usuario = await ObtenerGestionableAsync(id, ct);
        var desactivar = usuario.Activo && request.Activo == false;

        // RN-126, en los dos sentidos: así un administrador tampoco deshace una desactivación del super admin.
        if (usuario.Activo != request.Activo)
        {
            await ExigirSoloDeMiLocalAsync(usuario, "activarla o desactivarla", ct);
        }

        if (desactivar)
        {
            await ExigirCajaCerradaAsync(usuario, null, ct);
        }

        usuario.Nombre = request.Nombre.Trim();
        usuario.Activo = request.Activo!.Value;
        if (desactivar)
        {
            await SesionesUsuario.RevocarTodasAsync(db, usuario.Id, reloj.GetUtcNow().UtcDateTime, ct);
        }

        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(usuario.Id, ct);
    }

    /// <summary>CU-59: contraseña temporal; corta sus sesiones (RN-120). La propia se cambia con CU-58, sabiendo la actual.</summary>
    public async Task RestablecerPasswordAsync(Guid id, RestablecerPasswordRequest request, CancellationToken ct)
    {
        var usuario = await ObtenerGestionableAsync(id, ct);
        await ExigirSoloDeMiLocalAsync(usuario, "restablecer su contraseña", ct); // RN-126: la contraseña vale en todos sus locales

        usuario.PasswordHash = passwordHasher.Hash(request.Nueva);
        await SesionesUsuario.RevocarTodasAsync(db, usuario.Id, reloj.GetUtcNow().UtcDateTime, ct);
        await db.SaveChangesAsync(ct);
    }

    // ---------- Reglas de seguridad ----------

    /// <summary>
    /// RN-126: activo y la contraseña son globales (valen en todos los locales de la persona). Si también trabaja en otro
    /// local además del de la sesión, solo el super admin los cambia (403). Con quien trabaja solo en su local, el
    /// administrador sí puede.
    /// </summary>
    private async Task ExigirSoloDeMiLocalAsync(Usuario usuario, string accion, CancellationToken ct)
    {
        if (!actual.EsSuperAdmin
            && await db.UsuarioLocales.AnyAsync(ul => ul.UsuarioId == usuario.Id && ul.LocalId != actual.LocalId, ct))
        {
            throw new AccesoDenegadoException($"Esta persona también trabaja en otros locales: solo un super admin puede {accion}.");
        }
    }

    /// <summary>
    /// RN-139: solo el cajero cierra su turno (CU-30). Retirarlo con la caja abierta la dejaría abierta para siempre, y ese
    /// turno frenaría desactivar el local (RN-136). Con localId, solo cuenta el turno de ese local.
    /// </summary>
    private async Task ExigirCajaCerradaAsync(Usuario usuario, Guid? localId, CancellationToken ct)
    {
        var local = await db.TurnosCaja.AsNoTracking()
            .Where(t => t.CajeroId == usuario.Id && t.CerradoEn == null && (localId == null || t.LocalId == localId))
            .Select(t => t.Local.Nombre)
            .FirstOrDefaultAsync(ct);
        if (local is not null)
        {
            throw new ReglaNegocioException(
                $"{usuario.Nombre} tiene la caja abierta en '{local}' y nadie más puede cerrarla. Primero debe cerrar su turno.");
        }
    }

    private Task<bool> PuedeOperarCajaAsync(Guid rolId, CancellationToken ct) =>
        db.RolPermisos.AnyAsync(rp => rp.RolId == rolId && rp.Permiso.Codigo == Permisos.CajaOperar, ct);

    /// <summary>Null para super admin (ve todo); si no, el local de su sesión.</summary>
    private Guid? Alcance()
    {
        if (actual.EsSuperAdmin)
        {
            return null;
        }

        return actual.LocalId ?? throw new AccesoDenegadoException("Elige un local para gestionar su personal.");
    }

    private void ValidarAlcance(Guid localId)
    {
        if (Alcance() is { } propio && propio != localId)
        {
            throw new AccesoDenegadoException("Solo puedes gestionar el personal de tu local.");
        }
    }

    /// <summary>Usuario sobre el que se actúa: debe existir, no ser super admin y no ser uno mismo (salvo super admin).</summary>
    private async Task<Usuario> ObtenerObjetivoAsync(Guid usuarioId, CancellationToken ct)
    {
        var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Id == usuarioId, ct)
            ?? throw new NoEncontradoException("Usuario", usuarioId);

        if (usuario.EsSuperAdmin)
        {
            throw new ReglaNegocioException("Un super admin tiene acceso a todos los locales: no necesita asignaciones.");
        }

        if (!actual.EsSuperAdmin && usuario.Id == actual.Id)
        {
            throw new AccesoDenegadoException("No puedes cambiar tu propia asignación.");
        }

        return usuario;
    }

    /// <summary>
    /// La persona sobre la que actúan CU-57 y CU-59, cargada con tracking. RN-08: quien no es super admin solo gestiona
    /// a quien tiene asignación en el local de su sesión (si no, 404: no confirma que exista); un super admin no tiene
    /// asignaciones, así que solo otro super admin lo gestiona. RN-09: nadie se edita ni se restablece a sí mismo (403),
    /// tampoco el super admin: desactivarse lo dejaría fuera y su contraseña se cambia con CU-58.
    /// </summary>
    private async Task<Usuario> ObtenerGestionableAsync(Guid usuarioId, CancellationToken ct)
    {
        var alcance = Alcance();
        var usuario = await db.Usuarios
            .Where(u => u.Id == usuarioId && (alcance == null || u.Locales.Any(ul => ul.LocalId == alcance)))
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Usuario", usuarioId);

        if (usuario.Id == actual.Id)
        {
            throw new AccesoDenegadoException("No puedes editarte ni restablecer tu contraseña desde la gestión de personal.");
        }

        return usuario;
    }

    private async Task ValidarAsignacionAsync(Guid localId, Guid rolId, CancellationToken ct)
    {
        var local = await db.Locales.AsNoTracking().FirstOrDefaultAsync(l => l.Id == localId, ct)
            ?? throw new NoEncontradoException("Local", localId);
        if (!local.Activo)
        {
            throw new ReglaNegocioException($"El local '{local.Nombre}' está inactivo.");
        }

        var permisosDelRol = await db.Roles.AsNoTracking()
            .Where(r => r.Id == rolId)
            .Select(r => r.Permisos.Select(p => p.Permiso.Codigo).ToList())
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Rol", rolId);

        // Anti-escalada: nadie entrega una llave que él mismo no tiene.
        var ajenos = permisosDelRol.Where(p => !actual.TienePermiso(p)).ToList();
        if (ajenos.Count > 0)
        {
            throw new AccesoDenegadoException(
                $"No puedes asignar un rol con permisos que tú no tienes: {string.Join(", ", ajenos)}.");
        }
    }
}