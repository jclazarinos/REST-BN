namespace RestSistem.Application.Common.Exceptions;

/// <summary>
/// Excepciones de negocio. Los servicios las lanzan y el manejador global de la API
/// las convierte en respuestas ProblemDetails con el código HTTP correcto.
/// Nunca devolver códigos HTTP desde los servicios.
/// </summary>
public abstract class AppException(string mensaje) : Exception(mensaje);

/// <summary>404: el recurso pedido no existe.</summary>
public sealed class NoEncontradoException(string recurso, object id)
    : AppException($"{recurso} con id '{id}' no existe.");

/// <summary>409: choca con el estado actual (p. ej. nombre duplicado).</summary>
public sealed class ConflictoException(string mensaje) : AppException(mensaje);

/// <summary>401: credenciales o token inválidos.</summary>
public sealed class NoAutorizadoException(string mensaje = "Credenciales inválidas.") : AppException(mensaje);

/// <summary>403: sabemos quién eres, pero no tienes acceso a esto (p. ej. un local que no es tuyo).</summary>
public sealed class AccesoDenegadoException(string mensaje) : AppException(mensaje);

/// <summary>422: la petición es válida en forma pero viola una regla de negocio.</summary>
public sealed class ReglaNegocioException(string mensaje) : AppException(mensaje);

/// <summary>503: un servicio externo (consulta DNI/RUC) no respondió y no hay con qué reemplazarlo; se puede reintentar.</summary>
public sealed class ServicioNoDisponibleException(string mensaje) : AppException(mensaje);
