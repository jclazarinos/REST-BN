using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

using Npgsql;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Domain.Common;

namespace RestSistem.Api.Infraestructura;

/// <summary>
/// Convierte excepciones en respuestas ProblemDetails (RFC 9457).
/// Los controllers NO llevan try/catch: los servicios lanzan AppException y aquí se traduce.
/// </summary>
internal sealed class ManejadorExcepciones(
    IProblemDetailsService problemDetails,
    ILogger<ManejadorExcepciones> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        var (status, titulo, detalle) = exception switch
        {
            NoEncontradoException e => (StatusCodes.Status404NotFound, "Recurso no encontrado", e.Message),
            ConflictoException e => (StatusCodes.Status409Conflict, "Conflicto", e.Message),
            NoAutorizadoException e => (StatusCodes.Status401Unauthorized, "No autorizado", e.Message),
            AccesoDenegadoException e => (StatusCodes.Status403Forbidden, "Acceso denegado", e.Message),
            ReglaNegocioException e => (StatusCodes.Status422UnprocessableEntity, "Regla de negocio", e.Message),
            ReglaDominioException e => (StatusCodes.Status422UnprocessableEntity, "Regla de negocio", e.Message),
            ServicioNoDisponibleException e => (StatusCodes.Status503ServiceUnavailable, "Servicio no disponible", e.Message),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } } =>
                (StatusCodes.Status409Conflict, "Conflicto", "El registro ya existe."),
            _ => (StatusCodes.Status500InternalServerError, "Error interno", "Ocurrió un error inesperado."),
        };

        if (status == StatusCodes.Status500InternalServerError)
        {
            logger.LogError(exception, "Excepción no controlada en {Metodo} {Ruta}", http.Request.Method, http.Request.Path);
        }

        http.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            Exception = exception,
            ProblemDetails = new ProblemDetails { Status = status, Title = titulo, Detail = detalle },
        });
    }
}