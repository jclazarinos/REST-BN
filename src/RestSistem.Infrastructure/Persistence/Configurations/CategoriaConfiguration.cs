using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence.Configurations;

internal sealed class CategoriaConfiguration : IEntityTypeConfiguration<Categoria>
{
    public void Configure(EntityTypeBuilder<Categoria> builder)
    {
        builder.ToTable("categorias");

        builder.Property(c => c.Nombre).HasMaxLength(Categoria.NombreMaxLength).IsRequired();
        builder.HasIndex(c => c.Nombre).IsUnique();

        builder.Property(c => c.Descripcion).HasMaxLength(Categoria.DescripcionMaxLength);

        // Índice para el listado ordenado de la carta.
        builder.HasIndex(c => new { c.Activa, c.Orden });
    }
}
