using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Infrastructure.Persistence;

/// <summary>
/// El candado es la fila del local, bloqueada hasta el COMMIT. FOR SHARE es compatible consigo mismo; FOR NO KEY UPDATE
/// no lo es con ninguno de los dos. No se usa FOR UPDATE porque frenaría también cualquier INSERT con FK al local.
/// En READ COMMITTED cada consulta ve lo confirmado hasta ese momento: lo que se lee después del candado está al día.
/// </summary>
internal sealed class CandadoCaja(AppDbContext db) : ICandadoCaja
{
    public Task<T> CompartidoAsync<T>(Guid localId, Func<Task<T>> accion, CancellationToken ct) =>
        ConCandadoAsync($"SELECT 1 FROM locales WHERE id = {localId} FOR SHARE", accion, ct);

    public Task<T> ExclusivoAsync<T>(Guid localId, Func<Task<T>> accion, CancellationToken ct) =>
        ConCandadoAsync($"SELECT 1 FROM locales WHERE id = {localId} FOR NO KEY UPDATE", accion, ct);

    private async Task<T> ConCandadoAsync<T>(FormattableString candado, Func<Task<T>> accion, CancellationToken ct)
    {
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync(candado, ct); // el id viaja como parámetro SQL
        var resultado = await accion();
        await transaccion.CommitAsync(ct);
        return resultado;
    }
}
