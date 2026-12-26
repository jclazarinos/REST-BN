using Microsoft.EntityFrameworkCore;

using RestSistem.Domain.Entities;

namespace RestSistem.Application.Common.Interfaces;

/// <summary>
/// Acceso a datos para los servicios. Lo implementa AppDbContext (Infrastructure).
/// Al crear una entidad nueva: agregar su DbSet aquí Y en AppDbContext.
/// </summary>
public interface IAppDbContext
{
    // Acceso
    DbSet<Local> Locales { get; }
    DbSet<Usuario> Usuarios { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<Rol> Roles { get; }
    DbSet<Permiso> Permisos { get; }
    DbSet<RolPermiso> RolPermisos { get; }
    DbSet<UsuarioLocal> UsuarioLocales { get; }

    // Carta
    DbSet<Categoria> Categorias { get; }
    DbSet<Producto> Productos { get; }
    DbSet<ProductoLocal> ProductoLocales { get; }

    // Salón y pedidos
    DbSet<Mesa> Mesas { get; }
    DbSet<Pedido> Pedidos { get; }
    DbSet<PedidoDetalle> PedidoDetalles { get; }
    DbSet<ContadorPedido> ContadoresPedido { get; }

    // Delivery
    DbSet<Entrega> Entregas { get; }

    // Caja
    DbSet<TurnoCaja> TurnosCaja { get; }
    DbSet<Cuenta> Cuentas { get; }
    DbSet<CuentaItem> CuentaItems { get; }
    DbSet<Pago> Pagos { get; }
    DbSet<AjusteCaja> AjustesCaja { get; }

    // Comprobantes
    DbSet<SerieComprobante> SeriesComprobante { get; }
    DbSet<Comprobante> Comprobantes { get; }
    DbSet<Empresa> Empresas { get; }
    DbSet<ComprobanteDetalle> ComprobanteDetalles { get; }
    DbSet<ComprobanteEnvio> ComprobanteEnvios { get; }

    // Servicios externos
    DbSet<DocumentoConsultado> DocumentosConsultados { get; }

    // Fase 2: clientes, promociones y reservas
    DbSet<Cliente> Clientes { get; }
    DbSet<Promocion> Promociones { get; }
    DbSet<PromocionLocal> PromocionLocales { get; }
    DbSet<Reserva> Reservas { get; }

    // Inventario
    DbSet<Insumo> Insumos { get; }
    DbSet<InsumoLocal> InsumoLocales { get; }
    DbSet<RecetaItem> RecetaItems { get; }
    DbSet<MovimientoInventario> MovimientosInventario { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}