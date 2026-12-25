using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence.Configurations;

internal sealed class PromocionConfiguration : IEntityTypeConfiguration<Promocion>
{
    /// <summary>RN-150: xmin de PostgreSQL como versión de la promoción. Propiedad sombra: el dominio no la conoce.</summary>
    internal const string VersionPromocion = "Version";

    public void Configure(EntityTypeBuilder<Promocion> builder)
    {
        // Sin local_id: el catálogo es global y las sedes van en promocion_locales.
        builder.ToTable("promociones", t =>
        {
            // RN-103: la BD también lo exige.
            t.HasCheckConstraint("ck_promociones_valor", "valor > 0 AND (tipo_descuento <> 'Porcentaje' OR valor <= 100)");
            t.HasCheckConstraint("ck_promociones_vigencia", "vigente_hasta IS NULL OR vigente_hasta >= vigente_desde");
        });

        builder.Property(p => p.Nombre).HasMaxLength(Promocion.NombreMaxLength);
        builder.Property(p => p.Descripcion).HasMaxLength(Promocion.DescripcionMaxLength);
        builder.Property(p => p.TipoDescuento).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.Valor).HasPrecision(10, 2);
        builder.Property(p => p.DirigidaA).HasConversion<string>().HasMaxLength(20);

        builder.Property<uint>(VersionPromocion).IsRowVersion();

        // "Las vigentes hoy": activa y vigente_desde <= hoy.
        builder.HasIndex(p => new { p.Activa, p.VigenteDesde });

        // Las sedes solo se tocan vía Promocion: EF escribe en el campo _locales.
        builder.HasMany(p => p.Locales).WithOne().HasForeignKey(l => l.PromocionId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(p => p.Locales).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class PromocionLocalConfiguration : IEntityTypeConfiguration<PromocionLocal>
{
    public void Configure(EntityTypeBuilder<PromocionLocal> builder)
    {
        builder.ToTable("promocion_locales");
        builder.HasKey(pl => new { pl.PromocionId, pl.LocalId });

        // Un local no se borra (RN-04): Restrict. La promoción sin uso sí, con sus sedes (Cascade, arriba).
        builder.HasOne(pl => pl.Local).WithMany().HasForeignKey(pl => pl.LocalId).OnDelete(DeleteBehavior.Restrict);
    }
}
