using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options, TimeProvider reloj)
    : DbContext(options), IAppDbContext
{
    // Acceso
    public DbSet<Local> Locales => Set<Local>();
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Rol> Roles => Set<Rol>();
    public DbSet<Permiso> Permisos => Set<Permiso>();
    public DbSet<RolPermiso> RolPermisos => Set<RolPermiso>();
    public DbSet<UsuarioLocal> UsuarioLocales => Set<UsuarioLocal>();

    // Carta
    public DbSet<Categoria> Categorias => Set<Categoria>();
    public DbSet<Producto> Productos => Set<Producto>();
    public DbSet<ProductoLocal> ProductoLocales => Set<ProductoLocal>();

    // Salón y pedidos
    public DbSet<Mesa> Mesas => Set<Mesa>();
    public DbSet<Pedido> Pedidos => Set<Pedido>();
    public DbSet<PedidoDetalle> PedidoDetalles => Set<PedidoDetalle>();
    public DbSet<ContadorPedido> ContadoresPedido => Set<ContadorPedido>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Toma todas las clases IEntityTypeConfiguration<T> de Persistence/Configurations.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        // IAuditable (no Entidad): incluye las tablas puente con clave compuesta.
        foreach (var entry in ChangeTracker.Entries<IAuditable>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreadoEn = ahora;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.ActualizadoEn = ahora;
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }
}