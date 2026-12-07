using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence.Configurations;

internal sealed class UsuarioConfiguration : IEntityTypeConfiguration<Usuario>
{
    public void Configure(EntityTypeBuilder<Usuario> builder)
    {
        builder.ToTable("usuarios");

        builder.Property(u => u.Nombre).HasMaxLength(Usuario.NombreMaxLength).IsRequired();
        builder.Property(u => u.Email).HasMaxLength(Usuario.EmailMaxLength).IsRequired();
        builder.HasIndex(u => u.Email).IsUnique();
        builder.Property(u => u.PasswordHash).IsRequired();

        // Enum como texto: legible en la BD y no se rompe si se reordena el enum.
        builder.Property(u => u.Rol).HasConversion<string>().HasMaxLength(20);

        builder.HasMany(u => u.RefreshTokens)
            .WithOne(t => t.Usuario)
            .HasForeignKey(t => t.UsuarioId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
