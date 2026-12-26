using Microsoft.Extensions.DependencyInjection;

using RestSistem.Application.Auth;
using RestSistem.Application.Caja;
using RestSistem.Application.Clientes;
using RestSistem.Application.Carta;
using RestSistem.Application.Cocina;
using RestSistem.Application.Comprobantes;
using RestSistem.Application.Delivery;
using RestSistem.Application.Documentos;
using RestSistem.Application.Inventario;
using RestSistem.Application.Locales;
using RestSistem.Application.Mesas;
using RestSistem.Application.Pedidos;
using RestSistem.Application.Productos;
using RestSistem.Application.Promociones;
using RestSistem.Application.Reportes;
using RestSistem.Application.Reservas;
using RestSistem.Application.Roles;
using RestSistem.Application.Usuarios;

namespace RestSistem.Application;

public static class DependencyInjection
{
    /// <summary>Registra los servicios de aplicación. Cada módulo nuevo agrega su línea aquí.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);

        // CQRS (RN-113): el generador de Mediator escribe este AddMediator al compilar, con todos los handlers de este
        // proyecto. Scoped y no Singleton (su valor por defecto): los handlers dependen del AppDbContext de la petición.
        services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped);

        // Acceso
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUsuarioService, UsuarioService>();
        services.AddScoped<ILocalService, LocalService>();
        services.AddScoped<IRolService, RolService>();

        // Carta (las categorías ya no tienen servicio: sus handlers los registra AddMediator)
        services.AddScoped<IProductoService, ProductoService>();
        services.AddScoped<ICartaService, CartaService>();

        // Salón y pedidos
        services.AddScoped<IMesaService, MesaService>();
        services.AddScoped<PlatosDelPedido>(); // compartido por Salón y Delivery
        // Los pedidos ya no tienen servicio: sus queries y commands los registra AddMediator (RN-113, RN-117).

        // Cocina
        services.AddScoped<ICocinaService, CocinaService>();

        // Delivery
        services.AddScoped<IDeliveryService, DeliveryService>();

        // Caja
        services.AddScoped<CajaAbierta>(); // RN-152 y RN-153: compartida por Salón, Delivery y Reservas
        services.AddScoped<ITurnoService, TurnoService>();
        services.AddScoped<ICobroService, CobroService>();

        // Comprobantes
        services.AddScoped<ISerieService, SerieService>();
        services.AddScoped<IComprobanteService, ComprobanteService>();

        // Consulta DNI/RUC: el endpoint usa la interfaz y la emisión de comprobantes la clase (para autocompletar).
        services.AddScoped<ConsultaDocumentoService>();
        services.AddScoped<IConsultaDocumentoService>(sp => sp.GetRequiredService<ConsultaDocumentoService>());

        // Reportes (solo lectura)
        services.AddScoped<IReporteService, ReporteService>();

        // Clientes, promociones y reservas (Fase 2)
        services.AddScoped<IClienteService, ClienteService>();
        services.AddScoped<IPromocionService, PromocionService>();
        services.AddScoped<IPedidoPromocionService, PedidoPromocionService>();
        services.AddScoped<IReservaService, ReservaService>();

        // Inventario (sus queries y commands los registra AddMediator)
        services.AddScoped<DescontadorDeRecetas>(); // RN-156

        return services;
    }
}