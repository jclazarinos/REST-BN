using Microsoft.EntityFrameworkCore;
using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Usuarios;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Auth;

public interface IAuthService
{
    Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct);
    Task<AuthResponse> RefrescarAsync(RefreshRequest request, CancellationToken ct);
    Task LogoutAsync(RefreshRequest request, CancellationToken ct);
}

internal sealed class AuthService(
    IAppDbContext db,
    IPasswordHasher passwordHasher,
    ITokenService tokenService,
    TimeProvider reloj) : IAuthService
{
    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var email = Usuario.NormalizarEmail(request.Email);
        var usuario = await db.Usuarios.FirstOrDefaultAsync(u => u.Email == email, ct);

        // Mismo mensaje para "no existe", "inactivo" y "contraseña mala": no revelar qué emails existen.
        if (usuario is null || !usuario.Activo || !passwordHasher.Verificar(usuario.PasswordHash, request.Password))
        {
            throw new NoAutorizadoException();
        }

        return await EmitirTokensAsync(usuario, ct);
    }

    public async Task<AuthResponse> RefrescarAsync(RefreshRequest request, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var hash = tokenService.HashRefreshToken(request.RefreshToken);

        var token = await db.RefreshTokens
            .Include(t => t.Usuario)
            .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (token is null || !token.EstaActivo(ahora) || !token.Usuario.Activo)
        {
            throw new NoAutorizadoException("Refresh token inválido o expirado.");
        }

        // Rotación: cada refresh token se usa una sola vez.
        token.RevocadoEn = ahora;
        return await EmitirTokensAsync(token.Usuario, ct);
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

    private async Task<AuthResponse> EmitirTokensAsync(Usuario usuario, CancellationToken ct)
    {
        var acceso = tokenService.GenerarAccessToken(usuario);
        var refresh = tokenService.GenerarRefreshToken();
        var refreshExpira = reloj.GetUtcNow().UtcDateTime.Add(tokenService.DuracionRefreshToken);

        db.RefreshTokens.Add(new RefreshToken
        {
            UsuarioId = usuario.Id,
            TokenHash = tokenService.HashRefreshToken(refresh),
            ExpiraEn = refreshExpira,
        });
        await db.SaveChangesAsync(ct);

        return new AuthResponse(acceso.Token, acceso.ExpiraEn, refresh, refreshExpira, UsuarioDto.Desde(usuario));
    }
}
