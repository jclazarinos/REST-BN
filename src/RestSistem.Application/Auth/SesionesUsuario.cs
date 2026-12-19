using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Application.Auth;

/// <summary>
/// RN-120: desactivar a una persona (CU-57), cambiar su contraseña (CU-58) o restablecerla (CU-59) corta sus sesiones.
/// Marca revocados sus refresh tokens activos en el ChangeTracker, sin guardar: el caso de uso guarda todo junto en un
/// solo SaveChangesAsync (no ExecuteUpdate, que iría fuera de esa transacción y exigiría EF Relational en Application).
/// El access token que ya tenga sigue vivo hasta vencer (15 min como máximo): se acepta antes que consultar
/// usuarios.activo en cada petición.
/// </summary>
internal static class SesionesUsuario
{
    internal static async Task RevocarTodasAsync(IAppDbContext db, Guid usuarioId, DateTime ahoraUtc, CancellationToken ct)
    {
        var activos = await db.RefreshTokens
            .Where(t => t.UsuarioId == usuarioId && t.RevocadoEn == null && t.ExpiraEn > ahoraUtc)
            .ToListAsync(ct);

        foreach (var token in activos)
        {
            token.RevocadoEn = ahoraUtc;
        }
    }
}
