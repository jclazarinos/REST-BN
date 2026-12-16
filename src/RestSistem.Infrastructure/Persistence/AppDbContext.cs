using Microsoft.EntityFrameworkCore;

using Npgsql;

using RestSistem.Application.Common.Exceptions;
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

    // Delivery
    public DbSet<Entrega> Entregas => Set<Entrega>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Toma todas las clases IEntityTypeConfiguration<T> de Persistence/Configurations.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // El Id lo genera la entidad (Guid v7 en Entidad), nunca EF ni la BD. Sin esto, EF supone que una entidad
        // con Id ya asignado y descubierta por una navegación (un plato agregado a un pedido cargado) ya existe,
        // y hace UPDATE en lugar de INSERT.
        foreach (var tipo in modelBuilder.Model.GetEntityTypes().Where(t => typeof(Entidad).IsAssignableFrom(t.ClrType)))
        {
            modelBuilder.Entity(tipo.ClrType).Property(nameof(Entidad.Id)).ValueGeneratedNever();
        }
    }

    /// <summary>
    /// Índices únicos cuya violación significa algo para el negocio: se traducen a un 409 con un mensaje claro.
    /// Los demás siguen llegando al manejador global como "El registro ya existe.".
    /// </summary>
    private static readonly Dictionary<string, string> MensajesDeIndicesUnicos = new()
    {
        // RN-64: dos meseros abrieron la misma mesa a la vez; el servicio no pudo verlo, la BD sí.
        ["ux_pedidos_mesa_activa"] = "La mesa ya tiene un pedido abierto.",
    };

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        TocarPedidosConPartesModificadas();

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

        try
        {
            return await base.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // RN-73: otro guardó el pedido entre nuestra lectura y este guardado. No se guardó nada (todo va en una
            // transacción): hay que recargar y volver a decidir con los datos actuales.
            throw new ConflictoException(
                "Otra persona modificó este pedido al mismo tiempo. Vuelve a cargarlo e intenta de nuevo.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: { } indice,
        } && MensajesDeIndicesUnicos.TryGetValue(indice, out var mensaje))
        {
            throw new ConflictoException(mensaje);
        }
    }

    /// <summary>
    /// RN-73: Pedido es la raíz de su agregado (platos y entrega). Cambiar un plato o la entrega solo tocaría su propia
    /// tabla y el xmin de pedidos no se compararía; por eso se marca también el pedido como modificado (su actualizado_en),
    /// y su UPDATE lleva "AND xmin = @leido". Si el pedido no está cargado, la parte se modifica por fuera de su raíz: error.
    /// </summary>
    private void TocarPedidosConPartesModificadas()
    {
        static bool Cambio(EntityState s) => s is EntityState.Added or EntityState.Modified or EntityState.Deleted;

        var pedidoIds = ChangeTracker.Entries<PedidoDetalle>().Where(e => Cambio(e.State)).Select(e => e.Entity.PedidoId)
            .Concat(ChangeTracker.Entries<Entrega>().Where(e => Cambio(e.State)).Select(e => e.Entity.PedidoId))
            .ToHashSet();
        if (pedidoIds.Count == 0)
        {
            return;
        }

        var pedidos = ChangeTracker.Entries<Pedido>().ToDictionary(e => e.Entity.Id);
        foreach (var pedidoId in pedidoIds)
        {
            if (!pedidos.TryGetValue(pedidoId, out var pedido))
            {
                throw new InvalidOperationException(
                    "Un plato o una entrega se modifica a través de su pedido: carga el Pedido con sus Detalles y su Entrega antes de guardarlo (RN-73).");
            }

            if (pedido.State == EntityState.Unchanged)
            {
                pedido.Property(p => p.ActualizadoEn).IsModified = true;
            }
        }
    }
}
