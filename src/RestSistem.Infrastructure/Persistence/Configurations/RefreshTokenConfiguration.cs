using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence.Configurations;

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("refresh_tokens");

        builder.Property(t => t.TokenHash).HasMaxLength(64).IsRequired(); // SHA-256 en hex
        builder.HasIndex(t => t.TokenHash).IsUnique();

        // SetNull: si se borra un local, las sesiones no se pierden; al refrescar se pide elegir local otra vez.
        builder.HasOne(t => t.Local).WithMany().HasForeignKey(t => t.LocalId).OnDelete(DeleteBehavior.SetNull);
    }
}