using Microsoft.EntityFrameworkCore;

using Npgsql;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;
using RestSistem.Infrastructure.Persistence.Configurations;

namespace RestSistem.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options, TimeProvider reloj)
    : DbContext(options), IAppDbContext, IUnidadDeTrabajo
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

    // Caja
    public DbSet<TurnoCaja> TurnosCaja => Set<TurnoCaja>();
    public DbSet<Cuenta> Cuentas => Set<Cuenta>();
    public DbSet<CuentaItem> CuentaItems => Set<CuentaItem>();
    public DbSet<Pago> Pagos => Set<Pago>();
    public DbSet<AjusteCaja> AjustesCaja => Set<AjusteCaja>();

    // Comprobantes
    public DbSet<SerieComprobante> SeriesComprobante => Set<SerieComprobante>();
    public DbSet<Comprobante> Comprobantes => Set<Comprobante>();
    public DbSet<Empresa> Empresas => Set<Empresa>();
    public DbSet<ComprobanteDetalle> ComprobanteDetalles => Set<ComprobanteDetalle>();
    public DbSet<ComprobanteEnvio> ComprobanteEnvios => Set<ComprobanteEnvio>();

    // Servicios externos
    public DbSet<DocumentoConsultado> DocumentosConsultados => Set<DocumentoConsultado>();

    // Fase 2: clientes, promociones y reservas
    public DbSet<Cliente> Clientes => Set<Cliente>();
    public DbSet<Promocion> Promociones => Set<Promocion>();
    public DbSet<PromocionLocal> PromocionLocales => Set<PromocionLocal>();
    public DbSet<Reserva> Reservas => Set<Reserva>();

    // Inventario
    public DbSet<Insumo> Insumos => Set<Insumo>();
    public DbSet<InsumoLocal> InsumoLocales => Set<InsumoLocal>();
    public DbSet<RecetaItem> RecetaItems => Set<RecetaItem>();
    public DbSet<MovimientoInventario> MovimientosInventario => Set<MovimientoInventario>();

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

        // RN-42: el mismo cajero abrió dos turnos a la vez (dos pestañas).
        ["ux_turnos_caja_cajero_abierto"] = "Ya tienes un turno de caja abierto.",

        // RN-73: dos personas crearon a la vez la cuenta 1 del mismo pedido (dos primeros pagos simultáneos sin dividir).
        // El INSERT choca antes de que se compare el xmin del pedido, pero es el mismo choque: mismo 409 y mismo consejo.
        ["ix_cuentas_pedido_id_numero"] = "Otra persona modificó este pedido al mismo tiempo. Vuelve a cargarlo e intenta de nuevo.",

        // RN-130: dos administradores ajustaron a la vez el mismo pago.
        ["ux_ajustes_caja_pago"] = "Ese pago ya tiene un ajuste: un pago se ajusta una sola vez.",

        // RN-45: dos cajeros emitieron a la vez una boleta o factura para la misma cuenta.
        ["ux_comprobantes_cuenta_vigente"] = "La cuenta ya tiene una boleta o factura vigente: anúlala para emitir otra.",

        // RN-137: dos dueños publicaron a la vez el mismo producto en el mismo local.
        ["pk_producto_locales"] = "Otra persona publicó productos en ese local al mismo tiempo. Inténtalo de nuevo.",

        // RN-89: dos dueños registraron a la vez la misma serie, o el mismo tipo en un local.
        ["ix_series_comprobante_serie"] = "Esa serie ya está registrada.",
        ["ix_series_comprobante_local_id_tipo"] = "El local ya tiene una serie de ese tipo.",

        // RN-54 y RN-100: dos personas registraron a la vez el mismo documento, o vincularon el mismo usuario.
        [ClienteConfiguration.IndiceDocumento] = "Ya hay un cliente registrado con ese documento.",
        [ClienteConfiguration.IndiceUsuario] = "Ese usuario ya está vinculado a otro colaborador.",

        // RN-108: dos reservas activas de la misma mesa se cruzan (restricción de exclusión, no índice único).
        [ReservaConfiguration.ExclusionMesaHorario] = "La mesa ya está reservada en ese horario.",
    };

    /// <summary>RN-118: la unidad de trabajo es este mismo guardado (toca las raíces, compara xmin y traduce a 409).</summary>
    Task IUnidadDeTrabajo.GuardarAsync(CancellationToken ct) => SaveChangesAsync(ct);

    async Task IUnidadDeTrabajo.EnTransaccionAsync(Func<Task> accion, CancellationToken ct)
    {
        await using var transaccion = await Database.BeginTransactionAsync(ct);
        await accion();
        await transaccion.CommitAsync(ct);
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        TocarPedidosConPartesModificadas();
        TocarTurnosConPagosNuevos();
        TocarRolesConPermisosModificados();
        TocarPromocionesConSedesModificadas();
        TocarProductosConRecetaModificada();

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
        catch (DbUpdateConcurrencyException ex)
        {
            // RN-73 (y RN-86, RN-109, RN-142, RN-148, RN-150, RN-151): otro guardó entre nuestra lectura y este guardado. No se guardó nada (todo va en
            // una transacción): hay que recargar y volver a decidir con los datos actuales.
            var que = ex.Entries.Any(e => e.Entity is Reserva) ? "esta reserva"
                : ex.Entries.Any(e => e.Entity is Cliente) ? "este cliente"
                : ex.Entries.Any(e => e.Entity is Rol or RolPermiso) ? "este rol"
                : ex.Entries.Any(e => e.Entity is Producto or RecetaItem) ? "este producto"
                : ex.Entries.Any(e => e.Entity is Insumo) ? "este insumo"
                : ex.Entries.Any(e => e.Entity is ProductoLocal) ? "el precio de este producto"
                : ex.Entries.Any(e => e.Entity is Mesa) ? "esta mesa"
                : ex.Entries.Any(e => e.Entity is Local) ? "este local"
                : ex.Entries.Any(e => e.Entity is Promocion or PromocionLocal) ? "esta promoción"
                : "este pedido";
            throw new ConflictoException(
                $"Otra persona modificó {que} al mismo tiempo. Vuelve a cargar e intenta de nuevo.");
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ExclusionViolation, ConstraintName: { } indice,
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

        // Ítems y pagos cuelgan de una cuenta: su pedido sale de la cuenta (cargada, porque se llega a ellos a través de ella).
        var pedidoDeCuenta = ChangeTracker.Entries<Cuenta>().ToDictionary(e => e.Entity.Id, e => e.Entity.PedidoId);
        Guid PedidoDe(Guid cuentaId) => pedidoDeCuenta.TryGetValue(cuentaId, out var pedidoId)
            ? pedidoId
            : throw new InvalidOperationException(
                "Un ítem o un pago de cuenta se modifica a través de su pedido: carga el Pedido con sus Cuentas (RN-73).");

        var pedidoIds = ChangeTracker.Entries<PedidoDetalle>().Where(e => Cambio(e.State)).Select(e => e.Entity.PedidoId)
            .Concat(ChangeTracker.Entries<Entrega>().Where(e => Cambio(e.State)).Select(e => e.Entity.PedidoId))
            .Concat(ChangeTracker.Entries<Cuenta>().Where(e => Cambio(e.State)).Select(e => e.Entity.PedidoId))
            .Concat(ChangeTracker.Entries<CuentaItem>().Where(e => Cambio(e.State)).Select(e => PedidoDe(e.Entity.CuentaId)))
            .Concat(ChangeTracker.Entries<Pago>().Where(e => Cambio(e.State)).Select(e => PedidoDe(e.Entity.CuentaId)))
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
                    "Un plato, una entrega o una cuenta se modifica a través de su pedido: carga el Pedido con su agregado completo antes de guardarlo (RN-73).");
            }

            if (pedido.State == EntityState.Unchanged)
            {
                pedido.Property(p => p.ActualizadoEn).IsModified = true;
            }
        }
    }

    /// <summary>
    /// RN-148: los permisos viven en rol_permisos. Agregar o quitar uno no tocaría la fila del rol, su xmin seguiría igual
    /// y la pantalla de otra persona pisaría el cambio sin enterarse.
    /// </summary>
    private void TocarRolesConPermisosModificados()
    {
        var rolIds = ChangeTracker.Entries<RolPermiso>().Where(e => e.State is EntityState.Added or EntityState.Deleted)
            .Select(e => e.Entity.RolId).ToHashSet();
        foreach (var rol in ChangeTracker.Entries<Rol>().Where(e => e.State == EntityState.Unchanged && rolIds.Contains(e.Entity.Id)))
        {
            rol.Property(r => r.ActualizadoEn).IsModified = true;
        }
    }

    /// <summary>RN-150: lo mismo con las sedes de una promoción, que viven en promocion_locales.</summary>
    private void TocarPromocionesConSedesModificadas()
    {
        var promocionIds = ChangeTracker.Entries<PromocionLocal>().Where(e => e.State is EntityState.Added or EntityState.Deleted)
            .Select(e => e.Entity.PromocionId).ToHashSet();
        foreach (var promocion in ChangeTracker.Entries<Promocion>()
            .Where(e => e.State == EntityState.Unchanged && promocionIds.Contains(e.Entity.Id)))
        {
            promocion.Property(p => p.ActualizadoEn).IsModified = true;
        }
    }

    /// <summary>CU-72: lo mismo con la receta de un producto, que vive en receta_items.</summary>
    private void TocarProductosConRecetaModificada()
    {
        var productoIds = ChangeTracker.Entries<RecetaItem>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => e.Entity.ProductoId).ToHashSet();
        foreach (var producto in ChangeTracker.Entries<Producto>()
            .Where(e => e.State == EntityState.Unchanged && productoIds.Contains(e.Entity.Id)))
        {
            producto.Property(p => p.ActualizadoEn).IsModified = true;
        }
    }

    /// <summary>
    /// RN-86: un pago nuevo (o anulado, CU-62) también cuenta como cambio de su turno, así el UPDATE del turno lleva
    /// "AND xmin = @leido". Si el cajero cerró el turno mientras tanto, este guardado afecta 0 filas → 409: ni entra un
    /// pago a un turno cerrado, ni se anula uno que ya cuadró. El turno debe estar cargado: es la prueba de que el
    /// servicio comprobó que estaba abierto.
    /// </summary>
    private void TocarTurnosConPagosNuevos()
    {
        // También un ajuste nuevo (CU-64): anotarlo y cerrar ese turno a la vez debe chocar (RN-132).
        var turnoIds = ChangeTracker.Entries<Pago>().Where(e => e.State is EntityState.Added or EntityState.Modified)
            .Select(e => e.Entity.TurnoCajaId)
            .Concat(ChangeTracker.Entries<AjusteCaja>().Where(e => e.State == EntityState.Added).Select(e => e.Entity.TurnoCajaId))
            .ToHashSet();
        if (turnoIds.Count == 0)
        {
            return;
        }

        var turnos = ChangeTracker.Entries<TurnoCaja>().ToDictionary(e => e.Entity.Id);
        foreach (var turnoId in turnoIds)
        {
            if (!turnos.TryGetValue(turnoId, out var turno))
            {
                throw new InvalidOperationException("Un pago se registra o se anula con su turno de caja cargado (RN-86).");
            }

            if (turno.State == EntityState.Unchanged)
            {
                turno.Property(t => t.ActualizadoEn).IsModified = true;
            }
        }
    }
}