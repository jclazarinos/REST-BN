using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence.Configurations;

internal sealed class ProductoConfiguration : IEntityTypeConfiguration<Producto>
{
    /// <summary>RN-150: xmin de PostgreSQL como versión del producto. Propiedad sombra: el dominio no la conoce.</summary>
    internal const string VersionProducto = "Version";

    public void Configure(EntityTypeBuilder<Producto> builder)
    {
        builder.ToTable("productos");

        builder.Property(p => p.Nombre).HasMaxLength(Producto.NombreMaxLength).IsRequired();
        builder.HasIndex(p => p.Nombre).IsUnique();
        builder.Property(p => p.Descripcion).HasMaxLength(Producto.DescripcionMaxLength);
        builder.Property(p => p.PrecioBase).HasPrecision(10, 2);

        // Restrict: una categoría con productos no se borra (el servicio responde 409 antes de llegar aquí).
        // EF crea el índice de categoria_id por ser FK.
        builder.HasOne(p => p.Categoria).WithMany().HasForeignKey(p => p.CategoriaId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>(VersionProducto).IsRowVersion();
    }
}

internal sealed class ProductoLocalConfiguration : IEntityTypeConfiguration<ProductoLocal>
{
    public void Configure(EntityTypeBuilder<ProductoLocal> builder)
    {
        builder.ToTable("producto_locales");
        builder.HasKey(pl => new { pl.ProductoId, pl.LocalId });

        // RN-151: dos cambios de precio en el mismo instante chocan. Sin xmin: "agotado hoy" vive en esta fila y lo marca la cocina.
        builder.Property(pl => pl.Precio).HasPrecision(10, 2).IsConcurrencyToken();
        builder.Property(pl => pl.Visible).IsConcurrencyToken();

        // La oferta no tiene sentido sin el producto o sin la sede.
        builder.HasOne(pl => pl.Producto).WithMany(p => p.Locales).HasForeignKey(pl => pl.ProductoId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(pl => pl.Local).WithMany().HasForeignKey(pl => pl.LocalId).OnDelete(DeleteBehavior.Cascade);

        // Para "la carta de esta sede" (la PK empieza por ProductoId y no sirve para esa búsqueda).
        builder.HasIndex(pl => pl.LocalId);
    }
}
