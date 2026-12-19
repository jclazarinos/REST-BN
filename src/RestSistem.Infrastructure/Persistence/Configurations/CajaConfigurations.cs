using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence.Configurations;

internal sealed class TurnoCajaConfiguration : IEntityTypeConfiguration<TurnoCaja>
{
    /// <summary>Nombre de la propiedad sombra de concurrencia (RN-86), igual que en Pedido.</summary>
    internal const string VersionTurno = "Version";

    public void Configure(EntityTypeBuilder<TurnoCaja> builder)
    {
        builder.ToTable("turnos_caja", t => t.HasCheckConstraint("ck_turnos_caja_monto_inicial", "monto_inicial >= 0"));

        // RN-86: concurrencia optimista sobre el turno (xmin), como RN-73 en Pedido. AppDbContext toca el turno cuando
        // se le agrega un pago: cerrar y cobrar a la vez choca y uno responde 409, así el cuadre nunca omite un pago.
        builder.Property<uint>(VersionTurno).IsRowVersion();

        builder.Property(t => t.MontoInicial).HasPrecision(10, 2);
        builder.Property(t => t.MontoEsperado).HasPrecision(10, 2);
        builder.Property(t => t.MontoDeclarado).HasPrecision(10, 2);
        builder.Property(t => t.Diferencia).HasPrecision(10, 2);
        builder.Property(t => t.Observaciones).HasMaxLength(TurnoCaja.ObservacionesMaxLength);

        // RN-42: un turno abierto por cajero. El servicio lo comprueba; solo este índice lo GARANTIZA si abre dos a la vez.
        builder.HasIndex(t => t.CajeroId).IsUnique().HasFilter("cerrado_en IS NULL").HasDatabaseName("ux_turnos_caja_cajero_abierto");

        // CU-31: los cierres del local, del más reciente al más antiguo.
        builder.HasIndex(t => new { t.LocalId, t.CreadoEn });

        // Restrict: un turno es historia de caja; ni el local ni el cajero se borran (se desactivan).
        builder.HasOne(t => t.Local).WithMany().HasForeignKey(t => t.LocalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(t => t.Cajero).WithMany().HasForeignKey(t => t.CajeroId).OnDelete(DeleteBehavior.Restrict);

        // CU-64: los ajustes son parte del agregado del turno donde se anotan. Restrict: un turno no se borra.
        builder.HasMany(t => t.Ajustes).WithOne().HasForeignKey(a => a.TurnoCajaId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(t => t.Ajustes).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class AjusteCajaConfiguration : IEntityTypeConfiguration<AjusteCaja>
{
    public void Configure(EntityTypeBuilder<AjusteCaja> builder)
    {
        builder.ToTable("ajustes_caja", t =>
        {
            t.HasCheckConstraint("ck_ajustes_caja_monto", "monto > 0");
            t.HasCheckConstraint("ck_ajustes_caja_metodos", "metodo_origen <> metodo_destino"); // RN-131
        });

        builder.Property(a => a.MetodoOrigen).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.MetodoDestino).HasConversion<string>().HasMaxLength(20);
        builder.Property(a => a.Monto).HasPrecision(10, 2);
        builder.Property(a => a.Motivo).HasMaxLength(AjusteCaja.MotivoMaxLength).IsRequired();

        // RN-130: un ajuste por pago. El servicio lo comprueba; el índice lo GARANTIZA si dos lo ajustan a la vez.
        builder.HasIndex(a => a.PagoId).IsUnique().HasDatabaseName("ux_ajustes_caja_pago");

        // El pago es de otro agregado (Pedido): solo por id. Restrict: ni el pago ni el usuario desaparecen por debajo.
        builder.HasOne<Pago>().WithMany().HasForeignKey(a => a.PagoId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Usuario>().WithMany().HasForeignKey(a => a.RegistradoPorId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class CuentaConfiguration : IEntityTypeConfiguration<Cuenta>
{
    public void Configure(EntityTypeBuilder<Cuenta> builder)
    {
        builder.ToTable("cuentas", t => t.HasCheckConstraint("ck_cuentas_monto", "monto >= 0"));

        builder.Property(c => c.Etiqueta).HasMaxLength(Cuenta.EtiquetaMaxLength);
        builder.Property(c => c.Monto).HasPrecision(10, 2);
        builder.Property(c => c.Estado).HasConversion<string>().HasMaxLength(20);

        // Cuenta 1, 2, 3… dentro del pedido. Empieza por pedido_id: sirve también para cargar las cuentas de un pedido.
        builder.HasIndex(c => new { c.PedidoId, c.Numero }).IsUnique();

        // Parte del agregado Pedido: Cascade, como los platos. Pedido.Cuentas se escribe en el campo _cuentas.
        builder.HasOne(c => c.Pedido).WithMany(p => p.Cuentas).HasForeignKey(c => c.PedidoId).OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(c => c.Items).WithOne().HasForeignKey(i => i.CuentaId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(c => c.Items).UsePropertyAccessMode(PropertyAccessMode.Field);

        // Restrict: un pago es dinero cobrado; la entidad nunca borra una cuenta con pagos (RN-37) y la BD tampoco lo permite.
        builder.HasMany(c => c.Pagos).WithOne().HasForeignKey(p => p.CuentaId).OnDelete(DeleteBehavior.Restrict);
        builder.Navigation(c => c.Pagos).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class CuentaItemConfiguration : IEntityTypeConfiguration<CuentaItem>
{
    public void Configure(EntityTypeBuilder<CuentaItem> builder)
    {
        builder.ToTable("cuenta_items", t => t.HasCheckConstraint("ck_cuenta_items_cantidad", "cantidad > 0"));
        builder.HasKey(i => new { i.CuentaId, i.PedidoDetalleId });

        // Restrict: un plato repartido en una cuenta no desaparece por debajo (los platos se cancelan, no se borran).
        builder.HasOne(i => i.PedidoDetalle).WithMany().HasForeignKey(i => i.PedidoDetalleId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class PagoConfiguration : IEntityTypeConfiguration<Pago>
{
    public void Configure(EntityTypeBuilder<Pago> builder)
    {
        builder.ToTable("pagos", t =>
        {
            t.HasCheckConstraint("ck_pagos_monto", "monto > 0");
            // RN-125: la anulación es un solo hecho (cuándo, quién y por qué): o están las tres o ninguna.
            t.HasCheckConstraint("ck_pagos_anulacion",
                "(anulado_en IS NULL AND anulado_por_id IS NULL AND motivo_anulacion IS NULL) OR " +
                "(anulado_en IS NOT NULL AND anulado_por_id IS NOT NULL AND motivo_anulacion IS NOT NULL)");
        });

        builder.Property(p => p.Metodo).HasConversion<string>().HasMaxLength(20);
        builder.Property(p => p.Monto).HasPrecision(10, 2);
        builder.Property(p => p.Referencia).HasMaxLength(Pago.ReferenciaMaxLength);
        builder.Property(p => p.MotivoAnulacion).HasMaxLength(Pago.MotivoAnulacionMaxLength);

        // Quién anuló: Restrict, el rastro no desaparece si se intenta borrar al usuario (los usuarios se desactivan).
        builder.HasOne<Usuario>().WithMany().HasForeignKey(p => p.AnuladoPorId).OnDelete(DeleteBehavior.Restrict);

        // Sin navegación: el turno es otro agregado; se referencia solo por id. EF crea el índice de turno_caja_id
        // (lo usan el esperado del cierre y los totales por método).
        builder.HasOne<TurnoCaja>().WithMany().HasForeignKey(p => p.TurnoCajaId).OnDelete(DeleteBehavior.Restrict);
    }
}