using Microsoft.Extensions.DependencyInjection;
using RestSistem.Application.Auth;
using RestSistem.Application.Categorias;
using RestSistem.Application.Usuarios;

namespace RestSistem.Application;

public static class DependencyInjection
{
    /// <summary>Registra los servicios de aplicación. Cada módulo nuevo agrega su línea aquí.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);

        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUsuarioService, UsuarioService>();
        services.AddScoped<ICategoriaService, CategoriaService>();

        return services;
    }
}
