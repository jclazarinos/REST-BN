using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence;

/// <summary>
/// RN-157: SELECT … FOR UPDATE sobre insumo_locales, siempre en orden de insumo. Sin ese orden, un plato con carne y papa
/// y otro con papa y carne se esperarían entre sí (deadlock).
/// </summary>
internal sealed class AlmacenDeExistencias(AppDbContext db, TimeProvider reloj) : IAlmacenDeExistencias
{
    public async Task<IReadOnlyList<MovimientoInventario>> CambiarAsync(
        Guid localId,
        IReadOnlyCollection<Guid> insumoIds,
        Func<IReadOnlyDictionary<Guid, InsumoLocal>, IEnumerable<MovimientoInventario?>> accion,
        CancellationToken ct)
    {
        await using var transaccion = db.Database.CurrentTransaction is null
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        var ids = insumoIds.Distinct().ToArray();
        var ahora = reloj.GetUtcNow().UtcDateTime;
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO insumo_locales (insumo_id, local_id, stock, stock_minimo, costo, creado_en)
            SELECT id, {localId}, 0, 0, 0, {ahora} FROM unnest({ids}) AS id ORDER BY id
            ON CONFLICT (insumo_id, local_id) DO NOTHING
            """, ct);
        var existencias = await db.InsumoLocales.FromSql($"""
            SELECT * FROM insumo_locales WHERE local_id = {localId} AND insumo_id = ANY({ids}) ORDER BY insumo_id FOR UPDATE
            """).ToListAsync(ct);

        var movimientos = accion(existencias.ToDictionary(e => e.InsumoId)).OfType<MovimientoInventario>().ToList();
        db.MovimientosInventario.AddRange(movimientos);
        await db.SaveChangesAsync(ct);

        if (transaccion is not null)
        {
            await transaccion.CommitAsync(ct);
        }

        return movimientos;
    }
}
