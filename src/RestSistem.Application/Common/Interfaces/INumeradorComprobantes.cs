using RestSistem.Domain.Entities;

namespace RestSistem.Application.Common.Interfaces;

/// <summary>
/// RN-47: emite con el siguiente correlativo de la serie SIN HUECOS. En una sola transacción: incrementa la serie
/// (UPDATE … RETURNING, que bloquea su fila hasta el COMMIT: dos cajeros se ordenan), construye el comprobante con la
/// función "crear", lo guarda y confirma. Si algo falla (una regla de la entidad, la BD), todo se revierte y
/// el número no se pierde. Vive en Infrastructure porque Application no maneja transacciones.
/// </summary>
public interface INumeradorComprobantes
{
    /// <returns>El comprobante guardado, o null si el local no tiene serie para ese tipo.</returns>
    Task<Comprobante?> EmitirAsync(Guid localId, TipoComprobante tipo, Func<string, int, Comprobante> crear, CancellationToken ct);
}
