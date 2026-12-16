using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence;

/// <summary>
/// RN-47. A diferencia del número de pedido (RN-70, que tolera huecos), un correlativo fiscal no puede perderse:
/// el UPDATE de la serie y el INSERT del comprobante van en la MISMA transacción. El UPDATE bloquea la fila de la serie
/// hasta el COMMIT, así que dos emisiones simultáneas se ordenan (la segunda espera y recibe el siguiente número).
/// </summary>
internal sealed class NumeradorComprobantes(AppDbContext db) : INumeradorComprobantes
{
    private sealed record Siguiente(string Serie, int Correlativo);

    public async Task<Comprobante?> EmitirAsync(
        Guid localId, TipoComprobante tipo, Func<string, int, Comprobante> crear, CancellationToken ct)
    {
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);

        // ToListAsync y no FirstAsync: componer envolvería el UPDATE en un SELECT … FROM (…), que PostgreSQL no admite.
        // Los valores interpolados viajan como parámetros SQL. El tipo se guarda como texto (HasConversion<string>).
        var tipoTexto = tipo.ToString();
        var filas = await db.Database.SqlQuery<Siguiente>($"""
            UPDATE series_comprobante SET ultimo_correlativo = ultimo_correlativo + 1
            WHERE local_id = {localId} AND tipo = {tipoTexto}
            RETURNING serie AS "Serie", ultimo_correlativo AS "Correlativo"
            """).ToListAsync(ct);

        if (filas.Count == 0)
        {
            return null; // sin serie para ese tipo: no se tomó nada y la transacción se descarta
        }

        var comprobante = crear(filas[0].Serie, filas[0].Correlativo); // si la entidad lanza, se revierte el UPDATE
        db.Comprobantes.Add(comprobante);
        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);
        return comprobante;
    }
}
