using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence.Configurations;

internal sealed class InsumoConfiguration : IEntityTypeConfiguration<Insumo>
{
    public void Configure(EntityTypeBuilder<Insumo> builder)
    {
        builder.ToTable("insumos");
        builder.Property(i => i.Nombre).HasMaxLength(Insumo.NombreMaxLength);
        builder.HasIndex(i => i.Nombre).IsUnique();
        builder.Property(i => i.Unidad).HasConversion<string>().HasMaxLength(20);
        builder.Property<uint>("Version").IsRowVersion(); // xmin, como las demás fichas (RN-150)
    }
}

internal sealed class InsumoLocalConfiguration : IEntityTypeConfiguration<InsumoLocal>
{
    public void Configure(EntityTypeBuilder<InsumoLocal> builder)
    {
        // El stock no lleva CHECK >= 0: RN-157 permite que una venta lo deje en negativo.
        builder.ToTable("insumo_locales", t =>
        {
            t.HasCheckConstraint("ck_insumo_locales_minimo", "stock_minimo >= 0");
            t.HasCheckConstraint("ck_insumo_locales_costo", "costo >= 0");
        });
        builder.HasKey(il => new { il.InsumoId, il.LocalId });
        builder.Property(il => il.Stock).HasPrecision(14, 3);
        builder.Property(il => il.StockMinimo).HasPrecision(14, 3);
        builder.Property(il => il.Costo).HasPrecision(14, 6);

        // Restrict: su stock y sus movimientos son historia. Sin xmin: esta fila se cambia bloqueada (AlmacenDeExistencias).
        builder.HasOne(il => il.Insumo).WithMany(i => i.Locales).HasForeignKey(il => il.InsumoId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(il => il.Local).WithMany().HasForeignKey(il => il.LocalId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class RecetaItemConfiguration : IEntityTypeConfiguration<RecetaItem>
{
    public void Configure(EntityTypeBuilder<RecetaItem> builder)
    {
        builder.ToTable("receta_items", t => t.HasCheckConstraint("ck_receta_items_cantidad", "cantidad > 0"));
        builder.HasKey(r => new { r.ProductoId, r.InsumoId });
        builder.Property(r => r.Cantidad).HasPrecision(12, 3);
        builder.HasOne(r => r.Producto).WithMany().HasForeignKey(r => r.ProductoId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(r => r.Insumo).WithMany().HasForeignKey(r => r.InsumoId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class MovimientoInventarioConfiguration : IEntityTypeConfiguration<MovimientoInventario>
{
    public void Configure(EntityTypeBuilder<MovimientoInventario> builder)
    {
        builder.ToTable("movimientos_inventario", t => t.HasCheckConstraint("ck_movimientos_inventario_cantidad", "cantidad <> 0"));
        builder.Property(m => m.Tipo).HasConversion<string>().HasMaxLength(20);
        builder.Property(m => m.Cantidad).HasPrecision(14, 3);
        builder.Property(m => m.StockResultante).HasPrecision(14, 3);
        builder.Property(m => m.CostoUnitario).HasPrecision(14, 6);
        builder.Property(m => m.Motivo).HasMaxLength(MovimientoInventario.MotivoMaxLength);

        builder.HasOne<Local>().WithMany().HasForeignKey(m => m.LocalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(m => m.Insumo).WithMany().HasForeignKey(m => m.InsumoId).OnDelete(DeleteBehavior.Restrict);
        // Sin navegación: el inventario guarda qué plato lo causó, pero no conoce el pedido. EF le crea su índice.
        builder.HasOne<PedidoDetalle>().WithMany().HasForeignKey(m => m.PedidoDetalleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(m => m.Usuario).WithMany().HasForeignKey(m => m.UsuarioId).OnDelete(DeleteBehavior.Restrict);

        // Los movimientos de la sede, y los de un insumo suyo, por fecha (CU-76).
        builder.HasIndex(m => new { m.LocalId, m.CreadoEn });
        builder.HasIndex(m => new { m.LocalId, m.InsumoId, m.CreadoEn });
    }
}
