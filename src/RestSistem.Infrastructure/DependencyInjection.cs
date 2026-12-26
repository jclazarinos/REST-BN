using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;
using RestSistem.Infrastructure.Documentos;
using RestSistem.Infrastructure.Persistence;
using RestSistem.Infrastructure.Sunat;
using RestSistem.Infrastructure.Seguridad;

namespace RestSistem.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        // --- Base de datos ---
        // La cadena se lee al resolver (no al registrar) para que los tests puedan sobrescribirla.
        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            var cadena = sp.GetRequiredService<IConfiguration>().GetConnectionString("Default")
                ?? throw new InvalidOperationException("Falta ConnectionStrings:Default.");
            options.UseNpgsql(cadena).UseSnakeCaseNamingConvention();
        });
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<ILecturaDb, LecturaDb>(); // RN-114: el lado de lectura de CQRS, sobre el mismo contexto
        // RN-118: el mismo AppDbContext de la petición, para que repositorio y guardado compartan el ChangeTracker.
        services.AddScoped<IUnidadDeTrabajo>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<IPedidoRepositorio, PedidoRepositorio>(); // RN-117: el agregado Pedido, siempre completo

        services.AddScoped<IAlmacenDeExistencias, AlmacenDeExistencias>(); // RN-157: el stock cambia con su fila bloqueada

        services.AddOptions<BaseDatosOptions>().BindConfiguration(BaseDatosOptions.Seccion);
        services.AddScoped<ICandadoCaja, CandadoCaja>(); // RN-152 y RN-154
        services.AddScoped<INumeradorPedidos, NumeradorPedidos>();
        services.AddScoped<INumeradorComprobantes, NumeradorComprobantes>();

        // --- SUNAT (RN-90): por ahora solo existe la facturación falsa; el proveedor OSE/PSE real se elegirá después ---
        services.AddOptions<SunatOptions>().BindConfiguration(SunatOptions.Seccion);
        services.AddSingleton<IFacturacionElectronica>(sp =>
        {
            var sunat = sp.GetRequiredService<IOptions<SunatOptions>>();
            return sunat.Value.Proveedor == SunatOptions.ProveedorFalso
                ? new FacturacionFalsa(sunat)
                : throw new InvalidOperationException($"El proveedor SUNAT \"{sunat.Value.Proveedor}\" no está implementado.");
        });

        // --- Consulta DNI/RUC (RN-51): por ahora solo la consulta falsa; el proveedor real se elegirá después ---
        services.AddOptions<ConsultaDocumentosOptions>().BindConfiguration(ConsultaDocumentosOptions.Seccion);
        services.AddSingleton<IConsultaDocumentos>(sp =>
        {
            var opciones = sp.GetRequiredService<IOptions<ConsultaDocumentosOptions>>().Value;
            return opciones.Proveedor == ConsultaDocumentosOptions.ProveedorFalso
                ? new ConsultaDocumentosFalsa()
                : throw new InvalidOperationException($"El proveedor de consulta DNI/RUC \"{opciones.Proveedor}\" no está implementado.");
        });
        services.AddSingleton(sp =>
        {
            var opciones = sp.GetRequiredService<IOptions<ConsultaDocumentosOptions>>().Value;
            return new VigenciaCache(opciones.DiasVigenciaDni, opciones.DiasVigenciaRuc);
        });
        services.AddScoped<ICacheDocumentos, CacheDocumentos>();

        // --- Reservas (RN-108): duración por defecto ---
        services.AddOptions<ReservasOptions>().BindConfiguration(ReservasOptions.Seccion);
        services.AddSingleton(sp =>
        {
            var minutos = sp.GetRequiredService<IOptions<ReservasOptions>>().Value.DuracionMinutos;
            return minutos is >= Reserva.DuracionMinima and <= Reserva.DuracionMaxima
                ? new ConfiguracionReservas(minutos)
                : throw new InvalidOperationException(
                    $"Reservas:DuracionMinutos debe estar entre {Reserva.DuracionMinima} y {Reserva.DuracionMaxima}.");
        });

        // --- Seguridad ---
        services.AddOptions<JwtOptions>()
            .BindConfiguration(JwtOptions.Seccion)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<ITokenService, TokenService>();
        services.AddSingleton<IPasswordHasher, PasswordHasher>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                bearer.MapInboundClaims = false; // conservar nombres cortos: sub, email, local, perm
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = TokenService.ClaveDeFirma(jwt.Key),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = ClaimsApp.Nombre,
                };
            });

        // Autorización por permisos (no por roles): ver Seguridad/Autorizacion.cs.
        services.AddPoliticasDePermisos();

        // --- Salud ---
        services.AddHealthChecks().AddDbContextCheck<AppDbContext>("postgres");

        return services;
    }
}