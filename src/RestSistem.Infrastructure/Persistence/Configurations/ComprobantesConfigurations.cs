using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence.Configurations;

internal sealed class SerieComprobanteConfiguration : IEntityTypeConfiguration<SerieComprobante>
{
    public void Configure(EntityTypeBuilder<SerieComprobante> builder)
    {
        builder.ToTable("series_comprobante", t => t.HasCheckConstraint("ck_series_comprobante_ultimo_correlativo", "ultimo_correlativo >= 0"));

        builder.Property(s => s.Tipo).HasConversion<string>().HasMaxLength(20);
        builder.Property(s => s.Serie).HasMaxLength(SerieComprobante.SerieLength).IsFixedLength(false);

        // RN-89: la serie no se repite en la empresa (SUNAT las registra por RUC), y hay una por local y tipo.
        // El segundo índice también es el que usa el UPDATE … WHERE local_id AND tipo del numerador (RN-47).
        builder.HasIndex(s => s.Serie).IsUnique();
        builder.HasIndex(s => new { s.LocalId, s.Tipo }).IsUnique();

        builder.HasOne(s => s.Local).WithMany().HasForeignKey(s => s.LocalId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ComprobanteConfiguration : IEntityTypeConfiguration<Comprobante>
{
    public void Configure(EntityTypeBuilder<Comprobante> builder)
    {
        builder.ToTable("comprobantes", t =>
        {
            // RN-46, RN-48 y montos: la BD también los exige, por si algún día se escribe sin pasar por la entidad.
            t.HasCheckConstraint("ck_comprobantes_factura_ruc",
                "tipo <> 'Factura' OR (cliente_tipo_doc = 'RUC' AND cliente_num_doc IS NOT NULL)");
            t.HasCheckConstraint("ck_comprobantes_montos", "total >= 0 AND descuento >= 0 AND op_gravada >= 0 AND igv >= 0");
            t.HasCheckConstraint("ck_comprobantes_motivo_anulacion", "estado <> 'Anulado' OR motivo_anulacion IS NOT NULL");
        });

        builder.Property(c => c.Tipo).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.Serie).HasMaxLength(SerieComprobante.SerieLength);
        builder.Property(c => c.ClienteTipoDoc).HasConversion<string>().HasMaxLength(10);
        builder.Property(c => c.ClienteNumDoc).HasMaxLength(Comprobante.NumDocMaxLength);
        builder.Property(c => c.ClienteNombre).HasMaxLength(Comprobante.NombreMaxLength);
        builder.Property(c => c.ClienteDireccion).HasMaxLength(Comprobante.DireccionMaxLength);

        // RN-127: copia del emisor y del establecimiento al emitir (null en los emitidos sin empresa o antes de la regla).
        builder.Property(c => c.EmisorRuc).HasMaxLength(Empresa.RucLength);
        builder.Property(c => c.EmisorRazonSocial).HasMaxLength(Empresa.RazonSocialMaxLength);
        builder.Property(c => c.EmisorNombreComercial).HasMaxLength(Empresa.NombreComercialMaxLength);
        builder.Property(c => c.EmisorDomicilioFiscal).HasMaxLength(Empresa.DomicilioFiscalMaxLength);
        builder.Property(c => c.EstablecimientoDireccion).HasMaxLength(Local.DireccionMaxLength);
        builder.Property(c => c.EstablecimientoCodigo).HasMaxLength(Local.CodigoSunatMaxLength);
        builder.Property(c => c.Descuento).HasPrecision(10, 2);
        builder.Property(c => c.OpGravada).HasPrecision(10, 2);
        builder.Property(c => c.Igv).HasPrecision(10, 2);
        builder.Property(c => c.Total).HasPrecision(10, 2);
        builder.Property(c => c.Estado).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.MotivoAnulacion).HasMaxLength(Comprobante.MotivoMaxLength);
        builder.Property(c => c.EstadoSunat).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.EntornoSunat).HasMaxLength(Comprobante.EntornoMaxLength);
        builder.Property(c => c.EnlacePdf).HasMaxLength(Comprobante.EnlacePdfMaxLength);
        builder.Property(c => c.Hash).HasMaxLength(Comprobante.HashMaxLength);

        // RN-47: un número fiscal no se repite (el numerador lo garantiza; el índice lo hace imposible).
        builder.HasIndex(c => new { c.Serie, c.Correlativo }).IsUnique();

        // RN-45: una boleta o factura vigente por cuenta, también si dos cajeros emiten a la vez. Las notas de venta y
        // los anulados no cuentan.
        builder.HasIndex(c => c.CuentaId).IsUnique()
            .HasFilter("tipo IN ('Boleta', 'Factura') AND estado = 'Emitido'")
            .HasDatabaseName("ux_comprobantes_cuenta_vigente");

        // CU-49: los comprobantes del local, del más reciente al más antiguo.
        builder.HasIndex(c => new { c.LocalId, c.CreadoEn });

        // Restrict: un comprobante es un documento fiscal; ni su local ni su cuenta desaparecen por debajo.
        builder.HasOne<Local>().WithMany().HasForeignKey(c => c.LocalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Cuenta>().WithMany().HasForeignKey(c => c.CuentaId).OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(c => c.Detalles).WithOne().HasForeignKey(d => d.ComprobanteId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(c => c.Detalles).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasMany(c => c.Envios).WithOne().HasForeignKey(e => e.ComprobanteId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(c => c.Envios).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class ComprobanteDetalleConfiguration : IEntityTypeConfiguration<ComprobanteDetalle>
{
    public void Configure(EntityTypeBuilder<ComprobanteDetalle> builder)
    {
        builder.ToTable("comprobante_detalles", t => t.HasCheckConstraint("ck_comprobante_detalles_cantidad", "cantidad > 0"));
        builder.Property(d => d.Descripcion).HasMaxLength(ComprobanteDetalle.DescripcionMaxLength);
        builder.Property(d => d.PrecioUnitario).HasPrecision(10, 2);
        builder.Property(d => d.Total).HasPrecision(10, 2);
    }
}

internal sealed class ComprobanteEnvioConfiguration : IEntityTypeConfiguration<ComprobanteEnvio>
{
    public void Configure(EntityTypeBuilder<ComprobanteEnvio> builder)
    {
        builder.ToTable("comprobante_envios");
        builder.Property(e => e.Operacion).HasConversion<string>().HasMaxLength(10);
        builder.Property(e => e.Entorno).HasMaxLength(Comprobante.EntornoMaxLength);
        builder.Property(e => e.Resultado).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.CodigoRespuesta).HasMaxLength(ComprobanteEnvio.CodigoMaxLength);
        builder.Property(e => e.Mensaje).HasMaxLength(ComprobanteEnvio.MensajeMaxLength);

        // RN-50: se guardan tal cual para depurar rechazos; jsonb las valida como JSON y permite consultarlas.
        builder.Property(e => e.Solicitud).HasColumnType("jsonb");
        builder.Property(e => e.Respuesta).HasColumnType("jsonb");

        builder.HasIndex(e => new { e.ComprobanteId, e.Intento }).IsUnique();
    }
}
