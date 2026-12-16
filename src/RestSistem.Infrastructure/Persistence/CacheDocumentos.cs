using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence;

/// <summary>
/// RN-51 con un upsert atómico. ¿Por qué no "buscar y, si no está, Add"? Porque dos cajeros que consultan el mismo RUC
/// a la vez no lo encontrarían ninguno, los dos harían INSERT y el segundo chocaría con el índice único. Con
/// ON CONFLICT, PostgreSQL resuelve el choque: el segundo actualiza la fila del primero.
/// </summary>
internal sealed class CacheDocumentos(AppDbContext db) : ICacheDocumentos
{
    public async Task GuardarAsync(DocumentoConsultado documento, CancellationToken ct)
    {
        // Los valores interpolados viajan como parámetros SQL. creado_en = consultado_en al insertar; al actualizar,
        // actualizado_en = la nueva consulta (y se conservan id y creado_en de la fila original).
        var tipo = documento.TipoDoc.ToString();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO documentos_consultados
                (id, tipo_doc, numero, nombre, direccion, estado, condicion, consultado_en, creado_en)
            VALUES ({documento.Id}, {tipo}, {documento.Numero}, {documento.Nombre}, {documento.Direccion},
                    {documento.Estado}, {documento.Condicion}, {documento.ConsultadoEn}, {documento.ConsultadoEn})
            ON CONFLICT (tipo_doc, numero) DO UPDATE SET
                nombre = EXCLUDED.nombre,
                direccion = EXCLUDED.direccion,
                estado = EXCLUDED.estado,
                condicion = EXCLUDED.condicion,
                consultado_en = EXCLUDED.consultado_en,
                actualizado_en = EXCLUDED.consultado_en
            """, ct);
    }
}
