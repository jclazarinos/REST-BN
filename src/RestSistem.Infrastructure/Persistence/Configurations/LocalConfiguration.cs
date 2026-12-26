using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence.Configurations;

internal sealed class LocalConfiguration : IEntityTypeConfiguration<Local>
{
    /// <summary>RN-150: xmin de PostgreSQL como versión del local. Propiedad sombra: el dominio no la conoce.</summary>
    internal const string VersionLocal = "Version";

    public void Configure(EntityTypeBuilder<Local> builder)
    {
        builder.ToTable("locales");

        builder.Property(l => l.Nombre).HasMaxLength(Local.NombreMaxLength).IsRequired();
        builder.HasIndex(l => l.Nombre).IsUnique();

        builder.Property(l => l.Direccion).HasMaxLength(Local.DireccionMaxLength).IsRequired();
        builder.Property(l => l.Telefono).HasMaxLength(Local.TelefonoMaxLength);
        builder.Property(l => l.CodigoSunat).HasMaxLength(Local.CodigoSunatMaxLength);

        builder.Property(l => l.PantallaCocina).HasDefaultValue(false); // RN-162: apagada también en los locales que ya existen

        builder.Property<uint>(VersionLocal).IsRowVersion();
    }
}