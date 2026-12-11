using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Usuarios;
using RestSistem.Domain.Entities;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Application.Auth;

public interface IAuthService
{
    Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct);
    Task<AuthResponse> RefrescarAsync(RefreshRequest request, CancellationToken ct);
    Task<AuthResponse> CambiarLocalAsync(CambiarLocalRequest request, CancellationToken ct);
    Task LogoutAsync(RefreshRequest request, CancellationToken ct);
}

internal sealed class AuthService(
    IAppDbContext db,
    IPasswordHasher passwordHasher,
    ITokenService tokenService,
    TimeProvider reloj) : IAuthService
{
    private const string SinLocales = "No tienes locales asignados. Pide a un administrador que te asigne a uno.";
    private const string LocalAjeno = "No tienes acceso a ese local.";

    /// <summary>Local en el que el usuario puede trabajar. RolId es null para super admin.</summary>
    private sealed record LocalDisponible(Guid Id, string Nombre, Guid? RolId, string? RolNombre);

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var email = Usuario.NormalizarEmail(request.Email);
        var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Email == email, ct);

        // Mismo mensaje para "no existe", "inactivo" y "contraseña mala": no revelar qué emails existen.
        if (usuario is null || !usuario.Activo || !passwordHasher.Verificar(usuario.PasswordHash, request.Password))
        {
            throw new NoAutorizadoException();
        }

        var disponibles = await LocalesDisponiblesAsync(usuario, ct);
        if (!usuario.EsSuperAdmin && disponibles.Count == 0)
        {
            throw new AccesoDenegadoException(SinLocales);
        }

        Guid? localId = null;
        if (request.LocalId is { } pedido)
        {
            localId = disponibles.Any(l => l.Id == pedido) ? pedido : throw new AccesoDenegadoException(LocalAjeno);
        }
        else if (disponibles.Count == 1)
        {
            localId = disponibles[0].Id; // un solo local: no tiene sentido preguntar
        }

        return await EmitirTokensAsync(usuario, localId, disponibles, ct);
    }

    public async Task<AuthResponse> RefrescarAsync(RefreshRequest request, CancellationToken ct)
    {
        var token = await ValidarRefreshAsync(request.RefreshToken, ct);
        var disponibles = await LocalesDisponiblesAsync(token.Usuario, ct);

        token.RevocadoEn = reloj.GetUtcNow().UtcDateTime; // rotación: cada refresh token se usa una sola vez

        if (!token.Usuario.EsSuperAdmin && disponibles.Count == 0)
        {
            await db.SaveChangesAsync(ct); // le quitaron todos sus locales: la sesión termina aquí
            throw new AccesoDenegadoException(SinLocales);
        }

        // Conserva el local de la sesión si TODAVÍA tiene acceso; si se lo quitaron, queda sin local.
        Guid? localId = token.LocalId is { } actual && disponibles.Any(l => l.Id == actual)
            ? actual
            : disponibles.Count == 1 ? disponibles[0].Id : null;

        return await EmitirTokensAsync(token.Usuario, localId, disponibles, ct);
    }

    public async Task<AuthResponse> CambiarLocalAsync(CambiarLocalRequest request, CancellationToken ct)
    {
        var token = await ValidarRefreshAsync(request.RefreshToken, ct);
        var disponibles = await LocalesDisponiblesAsync(token.Usuario, ct);

        if (!disponibles.Any(l => l.Id == request.LocalId))
        {
            throw new AccesoDenegadoException(LocalAjeno);
        }

        token.RevocadoEn = reloj.GetUtcNow().UtcDateTime;
        return await EmitirTokensAsync(token.Usuario, request.LocalId, disponibles, ct);
    }

    public async Task LogoutAsync(RefreshRequest request, CancellationToken ct)
    {
        var hash = tokenService.HashRefreshToken(request.RefreshToken);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

        // Idempotente: si no existe o ya estaba revocado, no es error.
        if (token is { RevocadoEn: null })
        {
            token.RevocadoEn = reloj.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
        }
    }

    private async Task<RefreshToken> ValidarRefreshAsync(string refreshToken, CancellationToken ct)
    {
        var hash = tokenService.HashRefreshToken(refreshToken);
        var token = await db.RefreshTokens
            .Include(t => t.Usuario)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (token is null || !token.EstaActivo(reloj.GetUtcNow().UtcDateTime) || !token.Usuario.Activo)
        {
            throw new NoAutorizadoException("Refresh token inválido o expirado.");
        }

        return token;
    }

    private async Task<List<LocalDisponible>> LocalesDisponiblesAsync(Usuario usuario, CancellationToken ct)
    {
        if (usuario.EsSuperAdmin)
        {
            return await db.Locales.AsNoTracking()
                .Where(l => l.Activo)
                .OrderBy(l => l.Nombre)
                .Select(l => new LocalDisponible(l.Id, l.Nombre, null, null))
                .ToListAsync(ct);
        }

        return await db.UsuarioLocales.AsNoTracking()
            .Where(ul => ul.UsuarioId == usuario.Id && ul.Activo && ul.Local.Activo)
            .OrderBy(ul => ul.Local.Nombre)
            .Select(ul => new LocalDisponible(ul.LocalId, ul.Local.Nombre, ul.RolId, ul.Rol.Nombre))
            .ToListAsync(ct);
    }

    private async Task<AuthResponse> EmitirTokensAsync(
        Usuario usuario, Guid? localId, List<LocalDisponible> disponibles, CancellationToken ct)
    {
        var local = disponibles.FirstOrDefault(l => l.Id == localId);

        // Super admin: no lleva permisos en el token (el claim "sa" los cubre todos).
        // Personal: solo los permisos del rol que tiene EN ESTE local; sin local, ninguno.
        List<string> permisos = local?.RolId is { } rolId
            ? await db.RolPermisos.AsNoTracking()
                .Where(rp => rp.RolId == rolId)
                .Select(rp => rp.Permiso.Codigo)
                .OrderBy(c => c)
                .ToListAsync(ct)
            : [];

        var sesion = new SesionUsuario(usuario.Id, usuario.Email, usuario.Nombre, usuario.EsSuperAdmin, local?.Id, permisos);
        var acceso = tokenService.GenerarAccessToken(sesion);
        var refresh = tokenService.GenerarRefreshToken();
        var refreshExpira = reloj.GetUtcNow().UtcDateTime.Add(tokenService.DuracionRefreshToken);

        db.RefreshTokens.Add(new RefreshToken
        {
            UsuarioId = usuario.Id,
            LocalId = local?.Id, // el próximo refresh recuerda en qué local estaba
            TokenHash = tokenService.HashRefreshToken(refresh),
            ExpiraEn = refreshExpira,
        });
        await db.SaveChangesAsync(ct);

        static LocalDisponibleDto Dto(LocalDisponible l) => new(l.Id, l.Nombre, l.RolNombre);

        return new AuthResponse(
            acceso.Token,
            acceso.ExpiraEn,
            refresh,
            refreshExpira,
            UsuarioDto.Desde(usuario),
            usuario.EsSuperAdmin,
            local is null ? null : Dto(local),
            disponibles.Select(Dto).ToList(),
            // Para el frontend (qué botones mostrar): el super admin los tiene todos.
            usuario.EsSuperAdmin ? Permisos.Catalogo.Select(p => p.Codigo).ToList() : permisos);
    }
}