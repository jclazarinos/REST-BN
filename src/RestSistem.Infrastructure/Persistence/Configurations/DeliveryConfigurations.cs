using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence.Configurations;

internal sealed class EntregaConfiguration : IEntityTypeConfiguration<Entrega>
{
    public void Configure(EntityTypeBuilder<Entrega> builder)
    {
        builder.ToTable("entregas", t =>
        {
            // RN-79 y RN-78: la BD también lo exige, por si algún día se escribe sin pasar por la entidad.
            t.HasCheckConstraint("ck_entregas_costo_envio", "costo_envio >= 0");
            t.HasCheckConstraint("ck_entregas_motivo_fallo", "estado <> 'Fallido' OR motivo_fallo IS NOT NULL");
        });

        builder.Property(e => e.Direccion).HasMaxLength(Entrega.DireccionMaxLength);
        builder.Property(e => e.Referencia).HasMaxLength(Entrega.ReferenciaMaxLength);
        builder.Property(e => e.NombreContacto).HasMaxLength(Entrega.NombreContactoMaxLength);
        builder.Property(e => e.TelefonoContacto).HasMaxLength(Entrega.TelefonoMaxLength);
        builder.Property(e => e.Proveedor).HasMaxLength(Entrega.ProveedorMaxLength);
        builder.Property(e => e.CostoEnvio).HasPrecision(10, 2);
        builder.Property(e => e.Estado).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.MotivoFallo).HasMaxLength(Entrega.MotivoMaxLength);

        // RN-36: 1:1. Una relación uno a uno hace que EF cree el índice de pedido_id como ÚNICO: una segunda entrega
        // para el mismo pedido es imposible aunque alguien se salte la entidad. Cascade: la entrega no existe sin su pedido.
        builder.HasOne(e => e.Pedido)
            .WithOne(p => p.Entrega)
            .HasForeignKey<Entrega>(e => e.PedidoId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
