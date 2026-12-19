using System.Globalization;
using System.Threading.RateLimiting;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace RestSistem.Api.Infraestructura;

/// <summary>
/// RN-122: POST /api/auth/login admite LimiteLogin:PorMinuto intentos por minuto y por IP (10 por defecto; ventana fija,
/// cuentan todos, correctos o no). El siguiente responde 429 con ProblemDetails y Retry-After. Es un asunto de HTTP,
/// por eso vive en Api y no en Application. Sin tablas: el contador está en memoria (una sola instancia de la API).
/// Detrás de un proxy, RemoteIpAddress sería la del proxy: al definir el despliegue hará falta ForwardedHeaders.
/// </summary>
internal static class LimiteLogin
{
    public const string Politica = "login";
    public const string Seccion = "LimiteLogin";
    private const int PorMinutoPorDefecto = 10;

    public static IServiceCollection AddLimiteLogin(this IServiceCollection services)
    {
        return services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            // En TestServer RemoteIpAddress es null: todos caen en la misma partición, igual que un mismo origen.
            // El límite se lee de la configuración final del host (no al registrar: los tests la sobrescriben después).
            o.AddPolicy(Politica, http => RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "sin-ip",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = http.RequestServices.GetRequiredService<IConfiguration>()
                        .GetValue($"{Seccion}:PorMinuto", PorMinutoPorDefecto),
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0, // no se encola: se rechaza en el acto
                }));

            o.OnRejected = async (contexto, ct) =>
            {
                var http = contexto.HttpContext;
                if (contexto.Lease.TryGetMetadata(MetadataName.RetryAfter, out var espera))
                {
                    http.Response.Headers.RetryAfter = ((int)Math.Ceiling(espera.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                var problemDetails = http.RequestServices.GetRequiredService<IProblemDetailsService>();
                await problemDetails.WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = http,
                    ProblemDetails = new ProblemDetails
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Title = "Demasiados intentos",
                        Detail = "Hiciste demasiados intentos de inicio de sesión. Espera un minuto y vuelve a intentarlo.",
                    },
                });
            };
        });
    }
}
