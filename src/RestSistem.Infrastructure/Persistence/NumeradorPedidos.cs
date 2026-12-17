using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Infrastructure.Persistence;

/// <summary>
/// RN-70 con un upsert atómico. ¿Por qué no MAX(numero) + 1? Porque dos meseros que confirman a la vez
/// leerían el mismo MAX y los dos obtendrían el mismo número. Aquí PostgreSQL bloquea la fila
/// (local_id, fecha) durante el UPDATE: el segundo espera al primero y recibe el siguiente.
/// </summary>
internal sealed class NumeradorPedidos(AppDbContext db) : INumeradorPedidos
{
    public async Task<int> SiguienteAsync(Guid localId, DateOnly fecha, CancellationToken ct)
    {
        // ToListAsync y no SingleAsync: SingleAsync envolvería el SQL en un SELECT … FROM (…), y PostgreSQL
        // no admite un INSERT dentro de una subconsulta. Los parámetros van interpolados: EF los envía como
        // parámetros SQL ($1, $2), no como texto, así que no hay inyección.
        var numeros = await db.Database.SqlQuery<int>($"""
            INSERT INTO contadores_pedido (local_id, fecha, ultimo)
            VALUES ({localId}, {fecha}, 1)
            ON CONFLICT (local_id, fecha) DO UPDATE SET ultimo = contadores_pedido.ultimo + 1
            RETURNING ultimo
            """).ToListAsync(ct);
        return numeros.Single();
    }
}
