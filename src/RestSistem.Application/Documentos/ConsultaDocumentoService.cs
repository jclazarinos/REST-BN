using System.ComponentModel.DataAnnotations;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Documentos;

/// <summary>
/// CU-38. Alertas: RUC no activo o no habido (RN-52, no bloquea). DesdeCache: no se llamó al proveedor.
/// Desactualizado: el proveedor no respondió y se devolvió una consulta vencida (RN-94).
/// </summary>
public sealed record DocumentoConsultadoDto(
    TipoDocumentoCliente Tipo,
    string Numero,
    string Nombre,
    string? Direccion,
    string? Estado,
    string? Condicion,
    IReadOnlyList<string> Alertas,
    bool DesdeCache,
    bool Desactualizado,
    DateTime ConsultadoEn);

/// <summary>
/// GET /api/documentos/{tipo}/{numero}. RN-92: el formato (y el verificador del RUC) se valida aquí, con 400, antes de
/// gastar una consulta pagada. Solo DNI y RUC se consultan.
/// </summary>
public sealed record ConsultarDocumentoRequest : IValidatableObject
{
    public TipoDocumentoCliente Tipo { get; init; }

    [Required]
    public required string Numero { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var valido = Tipo switch
        {
            TipoDocumentoCliente.DNI => FormatoDocumento.DniValido(Numero),
            TipoDocumentoCliente.RUC => FormatoDocumento.RucValido(Numero),
            _ => false,
        };
        if (!valido)
        {
            yield return new ValidationResult(Tipo is TipoDocumentoCliente.DNI or TipoDocumentoCliente.RUC
                ? $"{Numero} no es un {Tipo} válido."
                : "Solo se consultan DNI y RUC.", [nameof(Numero)]);
        }
    }
}

public interface IConsultaDocumentoService
{
    Task<DocumentoConsultadoDto> ConsultarAsync(ConsultarDocumentoRequest request, CancellationToken ct);
}

/// <summary>
/// La caché delante del proveedor pagado (RN-51): primero la caché; si no está o venció, el proveedor; lo encontrado se
/// guarda con un upsert. Si el proveedor no responde, mejor una consulta vencida que nada (RN-94). La usan el endpoint
/// (CU-38) y la emisión de comprobantes para autocompletar al cliente (RN-93). Nunca se llama dentro de una transacción.
/// </summary>
internal sealed class ConsultaDocumentoService(
    IAppDbContext db,
    IConsultaDocumentos proveedor,
    ICacheDocumentos cache,
    VigenciaCache vigencia,
    TimeProvider reloj) : IConsultaDocumentoService
{
    /// <summary>Resultado interno: Documento es null si no existe o si el proveedor cayó sin nada en la caché.</summary>
    internal sealed record Consulta(DocumentoConsultado? Documento, ResultadoConsultaTipo Resultado, bool DesdeCache, bool Desactualizado);

    public async Task<DocumentoConsultadoDto> ConsultarAsync(ConsultarDocumentoRequest request, CancellationToken ct)
    {
        var consulta = await BuscarAsync(request.Tipo, request.Numero, ct);
        var documento = consulta.Documento ?? throw (consulta.Resultado == ResultadoConsultaTipo.NoExiste
            ? new NoEncontradoException(request.Tipo.ToString(), request.Numero)
            : new ServicioNoDisponibleException("El servicio de consulta DNI/RUC no responde: ingresa los datos del cliente a mano."));

        return new DocumentoConsultadoDto(documento.TipoDoc, documento.Numero, documento.Nombre, documento.Direccion,
            documento.Estado, documento.Condicion, documento.Alertas(), consulta.DesdeCache, consulta.Desactualizado,
            documento.ConsultadoEn);
    }

    internal async Task<Consulta> BuscarAsync(TipoDocumentoCliente tipo, string numero, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var guardado = await db.DocumentosConsultados.AsNoTracking()
            .FirstOrDefaultAsync(d => d.TipoDoc == tipo && d.Numero == numero, ct);
        if (guardado is not null && guardado.EstaVigente(ahora, vigencia))
        {
            return new Consulta(guardado, ResultadoConsultaTipo.Encontrado, DesdeCache: true, Desactualizado: false);
        }

        ResultadoConsulta respuesta;
        try
        {
            respuesta = await proveedor.ConsultarAsync(tipo, numero, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            respuesta = ResultadoConsulta.SinRespuesta(ex.Message); // el contrato dice que no lanza; uno real puede
        }

        switch (respuesta.Tipo)
        {
            case ResultadoConsultaTipo.Encontrado:
                var documento = DocumentoConsultado.Registrar(tipo, numero, respuesta.Datos!, ahora);
                await cache.GuardarAsync(documento, ct);
                return new Consulta(documento, ResultadoConsultaTipo.Encontrado, DesdeCache: false, Desactualizado: false);
            case ResultadoConsultaTipo.NoExiste:
                return new Consulta(null, ResultadoConsultaTipo.NoExiste, false, false);
            default: // RN-94: el proveedor cayó; si había una consulta vencida, sirve más que nada.
                return guardado is not null
                    ? new Consulta(guardado, ResultadoConsultaTipo.Encontrado, DesdeCache: true, Desactualizado: true)
                    : new Consulta(null, ResultadoConsultaTipo.SinRespuesta, false, false);
        }
    }
}
