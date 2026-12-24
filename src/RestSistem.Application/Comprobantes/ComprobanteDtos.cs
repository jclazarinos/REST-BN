using System.ComponentModel.DataAnnotations;

using RestSistem.Application.Common.Models;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Comprobantes;

// ---------- Series ----------

public sealed record SerieDto(Guid Id, TipoComprobante Tipo, string Serie, int UltimoCorrelativo)
{
    public static SerieDto Desde(SerieComprobante s) => new(s.Id, s.Tipo, s.Serie, s.UltimoCorrelativo);
}

/// <summary>
/// CU-48 y RN-89. El formato y el prefijo (B para Boleta, F para Factura) son de forma: 400. Que la serie o el tipo ya
/// existan es un conflicto: 409. UltimoCorrelativo: para continuar la numeración de otro sistema (0 por defecto).
/// </summary>
public sealed record CrearSerieRequest : IValidatableObject
{
    [Required]
    public required TipoComprobante? Tipo { get; init; }

    [Required, RegularExpression("^[A-Za-z0-9]{4}$", ErrorMessage = "La serie son 4 letras o dígitos (p. ej. B001).")]
    public required string Serie { get; init; }

    [Range(0, int.MaxValue)]
    public int UltimoCorrelativo { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var prefijo = Tipo switch { TipoComprobante.Boleta => 'B', TipoComprobante.Factura => 'F', _ => (char?)null };
        if (prefijo is { } p && !string.IsNullOrEmpty(Serie) && char.ToUpperInvariant(Serie[0]) != p)
        {
            yield return new ValidationResult($"La serie de una {Tipo} empieza con {p}.", [nameof(Serie)]);
        }
    }
}

// ---------- Comprobantes ----------

public sealed record LineaComprobanteDto(string Descripcion, int Cantidad, decimal PrecioUnitario, decimal Total);

public sealed record EnvioSunatDto(
    short Intento, OperacionSunat Operacion, string Entorno, EstadoSunat? Resultado, string? Codigo, string? Mensaje, DateTime EnviadoEn);

/// <summary>Una fila del listado (CU-49). BajaPendiente: anulado aquí, pero SUNAT aún no aceptó la baja (RN-140).</summary>
public sealed record ComprobanteResumenDto(
    Guid Id,
    TipoComprobante Tipo,
    string Numero,
    TipoDocumentoCliente ClienteTipoDoc,
    string? ClienteNumDoc,
    string? ClienteNombre,
    decimal Total,
    EstadoComprobante Estado,
    EstadoSunat? EstadoSunat,
    bool BajaPendiente,
    DateTime CreadoEn);

/// <summary>
/// RN-127: quién emitió, copiado al emitir (para la representación impresa). La empresa (RUC, razón social, nombre
/// comercial, domicilio fiscal) y el establecimiento (dirección y código SUNAT del local).
/// </summary>
public sealed record EmisorDto(
    string Ruc,
    string RazonSocial,
    string? NombreComercial,
    string DomicilioFiscal,
    string? DireccionEstablecimiento,
    string? CodigoEstablecimiento);

/// <summary>
/// El comprobante completo: lo que se imprime y la bitácora de SUNAT. Total = OpGravada + Igv (RN-38). Emisor null:
/// emitido sin empresa configurada (o antes de RN-127).
/// </summary>
public sealed record ComprobanteDto(
    Guid Id,
    TipoComprobante Tipo,
    string Serie,
    int Correlativo,
    string Numero,
    Guid PedidoId,
    short CuentaNumero,
    TipoDocumentoCliente ClienteTipoDoc,
    string? ClienteNumDoc,
    string? ClienteNombre,
    string? ClienteDireccion,
    decimal Descuento,
    decimal OpGravada,
    decimal Igv,
    decimal Total,
    EstadoComprobante Estado,
    string? MotivoAnulacion,
    EstadoSunat? EstadoSunat,
    bool BajaPendiente,
    string? EntornoSunat,
    string? EnlacePdf,
    string? Hash,
    DateTime CreadoEn,
    EmisorDto? Emisor,
    IReadOnlyList<LineaComprobanteDto> Lineas,
    IReadOnlyList<EnvioSunatDto> Envios);

/// <summary>
/// CU-33. El formato del documento es de forma (400): DNI 8 dígitos, RUC 11 con su dígito verificador (RN-92), CE hasta
/// 12 letras o dígitos; sin documento no se envía número. Con DNI o RUC y sin nombre, el servicio lo autocompleta (RN-93). Una Factura sin documento también es 400. Que una Factura tenga
/// DNI, o una boleta de S/ 700 vaya sin documento, son reglas de negocio (RN-46, RN-88: 422).
/// </summary>
public sealed record EmitirComprobanteRequest : IValidatableObject
{
    [Required]
    public required TipoComprobante? Tipo { get; init; }

    public TipoDocumentoCliente ClienteTipoDoc { get; init; } = TipoDocumentoCliente.Ninguno;

    [StringLength(Comprobante.NumDocMaxLength)]
    public string? ClienteNumDoc { get; init; }

    [StringLength(Comprobante.NombreMaxLength)]
    public string? ClienteNombre { get; init; }

    [StringLength(Comprobante.DireccionMaxLength)]
    public string? ClienteDireccion { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var numero = ClienteNumDoc?.Trim();
        var valido = ClienteTipoDoc switch
        {
            TipoDocumentoCliente.Ninguno => string.IsNullOrEmpty(numero),
            var documento => FormatoDocumento.Valido(documento, numero),
        };
        if (!valido)
        {
            yield return new ValidationResult(ClienteTipoDoc == TipoDocumentoCliente.Ninguno
                ? "Sin documento no se indica número."
                : $"El número no es un {ClienteTipoDoc} válido.", [nameof(ClienteNumDoc)]);
        }

        if (Tipo == TipoComprobante.Factura && ClienteTipoDoc == TipoDocumentoCliente.Ninguno)
        {
            yield return new ValidationResult("Una factura exige el RUC del cliente.", [nameof(ClienteTipoDoc)]);
        }
    }
}

/// <summary>CU-34: motivo obligatorio (400 si falta o está en blanco; la BD lo exige además con un CHECK).</summary>
public sealed record AnularComprobanteRequest
{
    [Required, StringLength(Comprobante.MotivoMaxLength)]
    public required string Motivo { get; init; }
}

/// <summary>CU-49: filtros opcionales. Numero: "B001-124". Fecha: la de Lima en que se emitió.</summary>
public sealed record ListarComprobantesQuery : PaginacionQuery
{
    public DateOnly? Fecha { get; init; }

    public TipoComprobante? Tipo { get; init; }

    public EstadoComprobante? Estado { get; init; }

    public EstadoSunat? EstadoSunat { get; init; }

    /// <summary>RN-140: true, solo los anulados cuya baja SUNAT todavía no aceptó.</summary>
    public bool? BajaPendiente { get; init; }

    [RegularExpression(@"^[A-Za-z0-9]{4}-\d{1,9}$", ErrorMessage = "El número va como SERIE-CORRELATIVO (p. ej. B001-124).")]
    public string? Numero { get; init; }
}
