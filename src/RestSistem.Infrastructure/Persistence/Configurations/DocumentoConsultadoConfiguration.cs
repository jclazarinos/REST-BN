using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence.Configurations;

internal sealed class DocumentoConsultadoConfiguration : IEntityTypeConfiguration<DocumentoConsultado>
{
    /// <summary>Nombre del índice único: lo usa el ON CONFLICT del upsert (CacheDocumentos).</summary>
    internal const string IndiceDocumento = "ux_documentos_consultados_documento";

    public void Configure(EntityTypeBuilder<DocumentoConsultado> builder)
    {
        builder.ToTable("documentos_consultados", t => t.HasCheckConstraint("ck_documentos_consultados_tipo_doc", "tipo_doc IN ('DNI', 'RUC')"));

        builder.Property(d => d.TipoDoc).HasConversion<string>().HasMaxLength(10);
        builder.Property(d => d.Numero).HasMaxLength(DocumentoConsultado.NumeroMaxLength);
        builder.Property(d => d.Nombre).HasMaxLength(DocumentoConsultado.NombreMaxLength);
        builder.Property(d => d.Direccion).HasMaxLength(DocumentoConsultado.DireccionMaxLength);
        builder.Property(d => d.Estado).HasMaxLength(DocumentoConsultado.EstadoMaxLength);
        builder.Property(d => d.Condicion).HasMaxLength(DocumentoConsultado.EstadoMaxLength);

        // RN-51: una fila por documento. Es también la búsqueda de la caché y el blanco del ON CONFLICT.
        // Sin FK a locales: la caché es global (el mismo RUC sirve a todas las sedes).
        builder.HasIndex(d => new { d.TipoDoc, d.Numero }).IsUnique().HasDatabaseName(IndiceDocumento);
    }
}
