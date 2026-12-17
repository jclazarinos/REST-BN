namespace RestSistem.Domain.Common;

/// <summary>
/// Una entidad se niega a quedar en un estado inválido (p. ej. agregar platos a un pedido ya cobrado).
/// Vive en Domain porque Domain no conoce las excepciones de Application; la API la traduce a 422,
/// igual que ReglaNegocioException.
/// </summary>
public sealed class ReglaDominioException(string mensaje) : Exception(mensaje);
