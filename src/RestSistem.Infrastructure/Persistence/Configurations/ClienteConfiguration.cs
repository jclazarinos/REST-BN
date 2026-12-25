using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence.Configurations;

internal sealed class ClienteConfiguration : IEntityTypeConfiguration<Cliente>
{
    internal const string IndiceDocumento = "ux_clientes_documento";
    internal const string IndiceUsuario = "ux_clientes_usuario";

    /// <summary>Nombre de la propiedad sombra de concurrencia (RN-142), como en Pedido. ClienteService la lee por este nombre.</summary>
    internal const string VersionCliente = "Version";

    public void Configure(EntityTypeBuilder<Cliente> builder)
    {
        // Sin local_id: la cartera es global (el mismo cliente en todas las sedes).
        builder.ToTable("clientes", t =>
        {
            // RN-100: solo un colaborador se vincula a un usuario.
            t.HasCheckConstraint("ck_clientes_usuario_colaborador", "usuario_id IS NULL OR tipo = 'Colaborador'");

            // RN-99: aceptar promociones deja registrado cuándo; sin consentimiento no hay fecha de nacimiento.
            t.HasCheckConstraint("ck_clientes_consentimiento",
                "(acepta_promociones AND consentimiento_en IS NOT NULL) OR (NOT acepta_promociones AND fecha_nacimiento IS NULL)");

            // RN-54: tipo y número de documento van juntos.
            t.HasCheckConstraint("ck_clientes_documento", "(tipo_doc IS NULL) = (num_doc IS NULL)");
        });

        // RN-142: la ficha se guarda con la versión leída; si cambió, 409.
        builder.Property<uint>(VersionCliente).IsRowVersion();

        builder.Property(c => c.Tipo).HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.TipoDoc).HasConversion<string>().HasMaxLength(10);
        builder.Property(c => c.NumDoc).HasMaxLength(Cliente.NumDocMaxLength);
        builder.Property(c => c.Nombres).HasMaxLength(Cliente.NombresMaxLength);
        builder.Property(c => c.Telefono).HasMaxLength(Cliente.TelefonoMaxLength);
        builder.Property(c => c.Email).HasMaxLength(Cliente.EmailMaxLength);

        // RN-54: un documento, un cliente. Parcial: muchos clientes sin documento (y los anonimizados lo liberan).
        builder.HasIndex(c => new { c.TipoDoc, c.NumDoc })
            .IsUnique()
            .HasFilter("num_doc IS NOT NULL")
            .HasDatabaseName(IndiceDocumento);

        // RN-100: un usuario, a lo sumo un colaborador.
        builder.HasIndex(c => c.UsuarioId)
            .IsUnique()
            .HasFilter("usuario_id IS NOT NULL")
            .HasDatabaseName(IndiceUsuario);

        builder.HasOne<Usuario>()
            .WithMany()
            .HasForeignKey(c => c.UsuarioId)
            .OnDelete(DeleteBehavior.SetNull);

        // Búsqueda por nombre con ILIKE, sin índice por ahora: la tabla es chica. Si crece, pg_trgm.
    }
}
