using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence.Configurations;

internal sealed class MesaConfiguration : IEntityTypeConfiguration<Mesa>
{
    /// <summary>RN-150: xmin de PostgreSQL como versión de la mesa. Propiedad sombra: el dominio no la conoce.</summary>
    internal const string VersionMesa = "Version";

    public void Configure(EntityTypeBuilder<Mesa> builder)
    {
        builder.ToTable("mesas", t => t.HasCheckConstraint("ck_mesas_capacidad", "capacidad > 0"));

        builder.Property(m => m.Zona).HasMaxLength(Mesa.ZonaMaxLength);

        // RN-26: único dentro del local. El índice empieza por local_id, así que también sirve para listar las mesas de una sede.
        builder.HasIndex(m => new { m.LocalId, m.Numero }).IsUnique();

        // Restrict: un local con mesas no se borra (además, los locales solo se desactivan).
        builder.HasOne(m => m.Local).WithMany().HasForeignKey(m => m.LocalId).OnDelete(DeleteBehavior.Restrict);

        builder.Property<uint>(VersionMesa).IsRowVersion();
    }
}

internal sealed class PedidoConfiguration : IEntityTypeConfiguration<Pedido>
{
    /// <summary>Estados en que un pedido ocupa su mesa (RN-25, RN-64). Mismo texto que EstadoPedido guardado como string.</summary>
    internal const string FiltroActivo = "estado IN ('Abierto', 'PorCobrar')";

    /// <summary>Nombre de la propiedad sombra de concurrencia (RN-73).</summary>
    internal const string VersionPedido = "Version";

    public void Configure(EntityTypeBuilder<Pedido> builder)
    {
        builder.ToTable("pedidos", t =>
        {
            // RN-27: la BD también lo exige, por si algún día se inserta sin pasar por Pedido.Abrir.
            t.HasCheckConstraint("ck_pedidos_salon_con_mesa", "tipo <> 'Salon' OR mesa_id IS NOT NULL");
            t.HasCheckConstraint("ck_pedidos_motivo_cancelacion", "estado <> 'Cancelado' OR motivo_cancelacion IS NOT NULL");
            t.HasCheckConstraint("ck_pedidos_descuento", "descuento >= 0");

            // RN-105 (Fase 2): la copia de la promoción va completa o no va.
            t.HasCheckConstraint("ck_pedidos_promocion",
                "(promocion_id IS NULL AND promocion_tipo IS NULL AND promocion_valor IS NULL AND promocion_publico IS NULL) OR "
                + "(promocion_id IS NOT NULL AND promocion_tipo IS NOT NULL AND promocion_valor IS NOT NULL AND promocion_publico IS NOT NULL)");
        });

        // RN-73: concurrencia optimista sobre la raíz del agregado. "Version" es una propiedad sombra (no existe en
        // Pedido: el dominio no sabe de persistencia) mapeada a xmin, la columna de sistema que PostgreSQL cambia en
        // cada UPDATE. EF agrega "AND xmin = @leido" al UPDATE; si otro guardó antes, afecta 0 filas y lanza
        // DbUpdateConcurrencyException. AppDbContext toca la raíz cuando cambia un plato, para que también cuente.
        builder.Property<uint>(VersionPedido).IsRowVersion();

        builder.Property(p => p.Tipo).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.Estado).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.ModoDivision).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.Descuento).HasPrecision(10, 2);
        builder.Property(p => p.Observaciones).HasMaxLength(Pedido.ObservacionesMaxLength);
        builder.Property(p => p.MotivoCancelacion).HasMaxLength(Pedido.MotivoMaxLength);
        builder.Property(p => p.PromocionTipo).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.PromocionValor).HasPrecision(10, 2);
        builder.Property(p => p.PromocionPublico).HasConversion<string>().HasMaxLength(20);

        // RN-70: "#12 de hoy en esta sede". Empieza por (local_id, fecha): sirve también para "los pedidos de hoy".
        builder.HasIndex(p => new { p.LocalId, p.Fecha, p.Numero }).IsUnique();

        // RN-64: una mesa, un pedido activo. El servicio lo comprueba antes, pero solo este índice lo GARANTIZA
        // cuando dos meseros abren la misma mesa en el mismo instante. Es parcial: los pedidos pagados o cancelados no cuentan.
        builder.HasIndex(p => p.MesaId).IsUnique().HasFilter(FiltroActivo).HasDatabaseName("ux_pedidos_mesa_activa");

        // Sin pedidos.ver_todos se listan "mis pedidos" (RN-32).
        builder.HasIndex(p => p.MeseroId);

        builder.HasOne(p => p.Local).WithMany().HasForeignKey(p => p.LocalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(p => p.Mesa).WithMany().HasForeignKey(p => p.MesaId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(p => p.Mesero).WithMany().HasForeignKey(p => p.MeseroId).OnDelete(DeleteBehavior.Restrict);

        // RN-153: la caja de referencia. Sin navegación: TurnoCaja es otro agregado y solo se referencia por id. El índice
        // de la FK (lo crea EF) sirve para "lo atendido en este turno".
        builder.HasOne<TurnoCaja>().WithMany().HasForeignKey(p => p.TurnoAperturaId).OnDelete(DeleteBehavior.Restrict);

        // Fase 2. Un cliente no se borra (se anonimiza, RN-101) y una promoción usada tampoco (RN-107): Restrict.
        builder.HasOne(p => p.Cliente).WithMany().HasForeignKey(p => p.ClienteId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(p => p.Promocion).WithMany().HasForeignKey(p => p.PromocionId).OnDelete(DeleteBehavior.Restrict);

        // Los platos solo se tocan vía Pedido: EF escribe en el campo _detalles, no en la propiedad de solo lectura.
        builder.HasMany(p => p.Detalles).WithOne(d => d.Pedido).HasForeignKey(d => d.PedidoId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(p => p.Detalles).UsePropertyAccessMode(PropertyAccessMode.Field);

        // Las cuentas (Caja) también son parte del agregado: la relación se configura en CuentaConfiguration.
        builder.Navigation(p => p.Cuentas).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class PedidoDetalleConfiguration : IEntityTypeConfiguration<PedidoDetalle>
{
    public void Configure(EntityTypeBuilder<PedidoDetalle> builder)
    {
        builder.ToTable("pedido_detalles", t => t.HasCheckConstraint("ck_pedido_detalles_cantidad", "cantidad > 0"));

        builder.Property(d => d.PrecioUnitario).HasPrecision(10, 2);
        builder.Property(d => d.Nota).HasMaxLength(PedidoDetalle.NotaMaxLength);
        builder.Property(d => d.EstadoCocina).HasConversion<string>().HasMaxLength(20);
        builder.Property(d => d.MotivoCancelacion).HasMaxLength(PedidoDetalle.MotivoMaxLength);

        // CU-23: la cola y el pase leen solo los platos vivos, en orden de llegada. La tabla crece cada día y casi todo
        // queda Entregado o Cancelado: el índice parcial solo guarda las pocas filas que la cocina consulta.
        builder.HasIndex(d => new { d.EstadoCocina, d.CreadoEn })
            .HasFilter("estado_cocina IN ('Pendiente', 'EnPreparacion', 'Listo')")
            .HasDatabaseName("ix_pedido_detalles_en_curso");

        // Restrict: un producto con ventas no se borra (los productos solo se desactivan).
        builder.HasOne(d => d.Producto).WithMany().HasForeignKey(d => d.ProductoId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ContadorPedidoConfiguration : IEntityTypeConfiguration<ContadorPedido>
{
    public void Configure(EntityTypeBuilder<ContadorPedido> builder)
    {
        builder.ToTable("contadores_pedido");
        builder.HasKey(c => new { c.LocalId, c.Fecha });

        // Sin navegación: nadie recorre local → contadores. Cascade: el contador no tiene sentido sin su local.
        builder.HasOne<Local>().WithMany().HasForeignKey(c => c.LocalId).OnDelete(DeleteBehavior.Cascade);
    }
}
