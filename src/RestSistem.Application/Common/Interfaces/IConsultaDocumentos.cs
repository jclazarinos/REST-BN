using RestSistem.Domain.Entities;

namespace RestSistem.Application.Common.Interfaces;

public enum ResultadoConsultaTipo
{
    Encontrado,
    NoExiste,
    SinRespuesta,
}

/// <summary>Respuesta del proveedor. Datos solo si se encontró; Mensaje para depurar (sin respuesta, error del proveedor).</summary>
public sealed record ResultadoConsulta(ResultadoConsultaTipo Tipo, DatosDocumento? Datos, string? Mensaje = null)
{
    public static ResultadoConsulta Encontrado(DatosDocumento datos) => new(ResultadoConsultaTipo.Encontrado, datos);

    public static ResultadoConsulta NoExiste() => new(ResultadoConsultaTipo.NoExiste, null);

    public static ResultadoConsulta SinRespuesta(string mensaje) => new(ResultadoConsultaTipo.SinRespuesta, null, mensaje);
}

/// <summary>
/// Consulta de DNI (RENIEC) y RUC (SUNAT) a través de un proveedor. Application solo conoce esta interfaz; Infrastructure
/// trae la implementación (ConsultaDocumentosFalsa en desarrollo y tests; el proveedor real, cuando se elija). Contrato:
/// no lanza por fallas de comunicación (devuelve SinRespuesta) y descarta lo que no sea necesario (RN-53).
/// </summary>
public interface IConsultaDocumentos
{
    Task<ResultadoConsulta> ConsultarAsync(TipoDocumentoCliente tipo, string numero, CancellationToken ct);
}

/// <summary>
/// RN-51: guarda una consulta con un upsert atómico (INSERT … ON CONFLICT (tipo_doc, numero) DO UPDATE): si dos
/// cajeros consultan el mismo documento a la vez, el segundo actualiza la fila del primero en lugar de chocar con el
/// índice único. Vive en Infrastructure porque es SQL de PostgreSQL.
/// </summary>
public interface ICacheDocumentos
{
    Task GuardarAsync(DocumentoConsultado documento, CancellationToken ct);
}
