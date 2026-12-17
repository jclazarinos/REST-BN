using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>Lo que devuelve una consulta de DNI o RUC. Para un DNI solo cuenta el nombre (RN-53).</summary>
public sealed record DatosDocumento(string Nombre, string? Direccion, string? Estado, string? Condicion);

/// <summary>Cuántos días vale una consulta guardada (RN-51). Configurable.</summary>
public sealed record VigenciaCache(int DiasDni, int DiasRuc);

/// <summary>Reglas de formato de los documentos peruanos que el sistema consulta.</summary>
public static class FormatoDocumento
{
    private static readonly int[] PesosRuc = [5, 4, 3, 2, 7, 6, 5, 4, 3, 2];

    /// <summary>DNI: 8 dígitos (no tiene dígito verificador).</summary>
    public static bool DniValido(string? numero) => numero is { Length: 8 } && numero.All(char.IsAsciiDigit);

    /// <summary>Carné de extranjería: hasta 12 letras o dígitos (no se consulta, solo se valida la forma).</summary>
    public static bool CeValido(string? numero) => numero is { Length: >= 1 and <= 12 } && numero.All(char.IsAsciiLetterOrDigit);

    /// <summary>El número tiene la forma de su tipo. Ninguno no es un documento: siempre falso.</summary>
    public static bool Valido(TipoDocumentoCliente tipo, string? numero) => tipo switch
    {
        TipoDocumentoCliente.DNI => DniValido(numero),
        TipoDocumentoCliente.RUC => RucValido(numero),
        TipoDocumentoCliente.CE => CeValido(numero),
        _ => false,
    };

    /// <summary>
    /// RN-92: 11 dígitos, empieza con 10, 15, 17 o 20, y el último es el verificador de SUNAT (módulo 11):
    /// suma de los 10 primeros por los pesos 5,4,3,2,7,6,5,4,3,2; verificador = 11 − (suma mod 11), con 10 → 0 y 11 → 1.
    /// Así un RUC mal tipeado se rechaza antes de gastar una consulta pagada.
    /// </summary>
    public static bool RucValido(string? numero)
    {
        if (numero is not { Length: 11 } || !numero.All(char.IsAsciiDigit) || numero[..2] is not ("10" or "15" or "17" or "20"))
        {
            return false;
        }

        var suma = 0;
        for (var i = 0; i < 10; i++)
        {
            suma += (numero[i] - '0') * PesosRuc[i];
        }

        var verificador = (11 - (suma % 11)) switch { 10 => 0, 11 => 1, var d => d };
        return numero[10] - '0' == verificador;
    }
}

/// <summary>
/// La caché de consultas DNI/RUC (RN-51): una fila por documento, compartida por todos los locales, que se actualiza en
/// lugar de duplicarse. Guarda solo lo necesario para emitir comprobantes (RN-53, Ley 29733). Agregado propio; se escribe
/// con un upsert atómico (ICacheDocumentos), no con Add, para que dos consultas simultáneas no choquen.
/// </summary>
public class DocumentoConsultado : Entidad
{
    public const int NumeroMaxLength = 15;
    public const int NombreMaxLength = 200;
    public const int DireccionMaxLength = 250;
    public const int EstadoMaxLength = 20;

    /// <summary>RN-52: lo que SUNAT llama un contribuyente en regla.</summary>
    public const string Activo = "ACTIVO";
    public const string Habido = "HABIDO";

    /// <summary>Para EF.</summary>
    private DocumentoConsultado()
    {
    }

    /// <summary>RN-53: de un DNI solo se guarda el nombre, aunque el proveedor devuelva más.</summary>
    public static DocumentoConsultado Registrar(TipoDocumentoCliente tipo, string numero, DatosDocumento datos, DateTime ahora)
    {
        var valido = tipo switch
        {
            TipoDocumentoCliente.DNI => FormatoDocumento.DniValido(numero),
            TipoDocumentoCliente.RUC => FormatoDocumento.RucValido(numero),
            _ => throw new ReglaDominioException("Solo se consultan DNI y RUC."),
        };
        if (!valido)
        {
            throw new ReglaDominioException($"{numero} no es un {tipo} válido.");
        }

        if (string.IsNullOrWhiteSpace(datos.Nombre))
        {
            throw new ReglaDominioException("La consulta no trajo un nombre.");
        }

        var esRuc = tipo == TipoDocumentoCliente.RUC;
        return new DocumentoConsultado
        {
            TipoDoc = tipo,
            Numero = numero,
            Nombre = Recortar(datos.Nombre, NombreMaxLength)!,
            Direccion = esRuc ? Recortar(datos.Direccion, DireccionMaxLength) : null,
            Estado = esRuc ? Recortar(datos.Estado?.ToUpperInvariant(), EstadoMaxLength) : null,
            Condicion = esRuc ? Recortar(datos.Condicion?.ToUpperInvariant(), EstadoMaxLength) : null,
            ConsultadoEn = ahora,
        };
    }

    public TipoDocumentoCliente TipoDoc { get; private set; }

    public string Numero { get; private set; } = null!;

    /// <summary>Nombre completo (DNI) o razón social (RUC).</summary>
    public string Nombre { get; private set; } = null!;

    /// <summary>Domicilio fiscal; solo RUC.</summary>
    public string? Direccion { get; private set; }

    /// <summary>RUC: ACTIVO, BAJA DE OFICIO…</summary>
    public string? Estado { get; private set; }

    /// <summary>RUC: HABIDO, NO HABIDO…</summary>
    public string? Condicion { get; private set; }

    public DateTime ConsultadoEn { get; private set; }

    /// <summary>RN-51: un DNI casi no cambia; el estado de un RUC sí.</summary>
    public bool EstaVigente(DateTime ahora, VigenciaCache vigencia) =>
        ahora - ConsultadoEn <= TimeSpan.FromDays(TipoDoc == TipoDocumentoCliente.RUC ? vigencia.DiasRuc : vigencia.DiasDni);

    /// <summary>RN-52: avisa, no bloquea. Una factura a un RUC no habido se emite; el problema tributario es del cliente.</summary>
    public IReadOnlyList<string> Alertas()
    {
        if (TipoDoc != TipoDocumentoCliente.RUC)
        {
            return [];
        }

        var alertas = new List<string>();
        if (Estado is not null && Estado != Activo)
        {
            alertas.Add($"RUC {Estado}: no está activo ante SUNAT.");
        }

        if (Condicion is not null && Condicion != Habido)
        {
            alertas.Add($"RUC {Condicion}: el cliente no podrá usar el crédito fiscal de esta factura.");
        }

        return alertas;
    }

    private static string? Recortar(string? texto, int maximo)
    {
        var limpio = texto?.Trim();
        return string.IsNullOrEmpty(limpio) ? null : limpio.Length <= maximo ? limpio : limpio[..maximo];
    }
}
