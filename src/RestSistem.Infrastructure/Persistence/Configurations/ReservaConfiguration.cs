using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence.Configurations;

internal sealed class ReservaConfiguration : IEntityTypeConfiguration<Reserva>
{
    /// <summary>
    /// RN-108. La restricción de exclusión NO la declara EF (no sabe expresarla): la crea a mano la migración
    /// AgregarReservas. AppDbContext traduce su violación (23P01) a 409.
    /// </summary>
    internal const string ExclusionMesaHorario = "ex_reservas_mesa_horario";

    /// <summary>Nombre de la propiedad sombra de concurrencia (RN-109), como en Pedido y TurnoCaja.</summary>
    internal const string VersionReserva = "Version";

    public void Configure(EntityTypeBuilder<Reserva> builder)
    {
        builder.ToTable("reservas", t =>
        {
            t.HasCheckConstraint("ck_reservas_personas", $"personas BETWEEN 1 AND {Reserva.MaximoPersonas}");
            t.HasCheckConstraint("ck_reservas_rango", "fin > inicio");
            t.HasCheckConstraint("ck_reservas_motivo", "motivo_cancelacion IS NULL OR estado = 'Cancelada'");

            // RN-111: una reserva atendida siempre tiene el pedido que abrió su llegada, y solo ella.
            t.HasCheckConstraint("ck_reservas_atendida_con_pedido", "(estado = 'Atendida') = (pedido_id IS NOT NULL)");
        });

        // RN-109: dos personas cambian la misma reserva a la vez → la segunda recibe 409.
        builder.Property<uint>(VersionReserva).IsRowVersion();

        builder.Property(r => r.Estado).HasConversion<string>().HasMaxLength(20);
        builder.Property(r => r.Nota).HasMaxLength(Reserva.NotaMaxLength);
        builder.Property(r => r.MotivoCancelacion).HasMaxLength(Reserva.MotivoMaxLength);

        // La agenda del día: reservas de un local por hora.
        builder.HasIndex(r => new { r.LocalId, r.Inicio });

        // Nada de esto se borra (locales, clientes, mesas y pedidos tienen historia): Restrict.
        builder.HasOne<Local>().WithMany().HasForeignKey(r => r.LocalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.Cliente).WithMany().HasForeignKey(r => r.ClienteId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.Mesa).WithMany().HasForeignKey(r => r.MesaId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Pedido>().WithMany().HasForeignKey(r => r.PedidoId).OnDelete(DeleteBehavior.Restrict);
    }
}
