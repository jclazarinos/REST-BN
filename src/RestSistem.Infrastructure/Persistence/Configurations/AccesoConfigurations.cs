using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence.Configurations;

internal sealed class RolConfiguration : IEntityTypeConfiguration<Rol>
{
    /// <summary>RN-148: xmin de PostgreSQL como versión del rol. Propiedad sombra: el dominio no la conoce.</summary>
    internal const string VersionRol = "Version";

    public void Configure(EntityTypeBuilder<Rol> builder)
    {
        // RN-112: el código es solo de los roles base.
        builder.ToTable("roles", t => t.HasCheckConstraint("ck_roles_codigo_sistema", "codigo IS NULL OR es_sistema"));

        builder.Property(r => r.Nombre).HasMaxLength(Rol.NombreMaxLength).IsRequired();
        builder.HasIndex(r => r.Nombre).IsUnique();
        builder.Property(r => r.Descripcion).HasMaxLength(Rol.DescripcionMaxLength);

        builder.Property(r => r.Codigo).HasMaxLength(Rol.CodigoMaxLength);
        builder.HasIndex(r => r.Codigo).IsUnique().HasFilter("codigo IS NOT NULL").HasDatabaseName("ux_roles_codigo");

        builder.Property<uint>(VersionRol).IsRowVersion();
    }
}

internal sealed class PermisoConfiguration : IEntityTypeConfiguration<Permiso>
{
    public void Configure(EntityTypeBuilder<Permiso> builder)
    {
        builder.ToTable("permisos");

        builder.Property(p => p.Codigo).HasMaxLength(Permiso.CodigoMaxLength).IsRequired();
        builder.HasIndex(p => p.Codigo).IsUnique();
        builder.Property(p => p.Modulo).HasMaxLength(Permiso.ModuloMaxLength).IsRequired();
        builder.Property(p => p.Descripcion).HasMaxLength(Permiso.DescripcionMaxLength).IsRequired();
    }
}

internal sealed class RolPermisoConfiguration : IEntityTypeConfiguration<RolPermiso>
{
    public void Configure(EntityTypeBuilder<RolPermiso> builder)
    {
        builder.ToTable("rol_permisos");
        builder.HasKey(rp => new { rp.RolId, rp.PermisoId });

        // Borrar un rol o un permiso borra sus asignaciones: la fila puente no tiene sentido sola.
        builder.HasOne(rp => rp.Rol).WithMany(r => r.Permisos).HasForeignKey(rp => rp.RolId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(rp => rp.Permiso).WithMany().HasForeignKey(rp => rp.PermisoId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class UsuarioLocalConfiguration : IEntityTypeConfiguration<UsuarioLocal>
{
    public void Configure(EntityTypeBuilder<UsuarioLocal> builder)
    {
        builder.ToTable("usuario_locales");
        builder.HasKey(ul => new { ul.UsuarioId, ul.LocalId }); // un rol por local

        builder.HasOne(ul => ul.Usuario).WithMany(u => u.Locales).HasForeignKey(ul => ul.UsuarioId).OnDelete(DeleteBehavior.Cascade);
        // Restrict: no se puede borrar un local ni un rol que todavía tiene personal asignado.
        builder.HasOne(ul => ul.Local).WithMany().HasForeignKey(ul => ul.LocalId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(ul => ul.Rol).WithMany().HasForeignKey(ul => ul.RolId).OnDelete(DeleteBehavior.Restrict);

        // Para "¿quién trabaja en este local?" (la PK empieza por UsuarioId y no sirve para esa búsqueda).
        builder.HasIndex(ul => ul.LocalId);
    }
}