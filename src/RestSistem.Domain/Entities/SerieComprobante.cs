using System.Text.RegularExpressions;

using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// El talonario de un tipo de comprobante en un local (NV01, B001, F001). Agregado propio. UltimoCorrelativo solo lo
/// incrementa la BD con un UPDATE … RETURNING dentro de la transacción que guarda el comprobante (RN-47): la entidad
/// no tiene un método para eso, a propósito.
/// </summary>
public partial class SerieComprobante : Entidad
{
    public const int SerieLength = 4;

    /// <summary>Para EF.</summary>
    private SerieComprobante()
    {
    }

    /// <summary>RN-89: 4 caracteres (mayúsculas o dígitos); Boleta empieza con B y Factura con F.</summary>
    public static SerieComprobante Crear(Guid localId, TipoComprobante tipo, string serie, int ultimoCorrelativo)
    {
        var normalizada = (serie ?? string.Empty).Trim().ToUpperInvariant();
        if (!FormatoSerie().IsMatch(normalizada))
        {
            throw new ReglaDominioException("La serie son 4 caracteres: letras mayúsculas o dígitos (p. ej. B001).");
        }

        var prefijo = tipo switch
        {
            TipoComprobante.Boleta => 'B',
            TipoComprobante.Factura => 'F',
            _ => (char?)null,
        };
        if (prefijo is { } p && normalizada[0] != p)
        {
            throw new ReglaDominioException($"La serie de una {tipo} empieza con {p} (p. ej. {p}001).");
        }

        if (ultimoCorrelativo < 0)
        {
            throw new ReglaDominioException("El último correlativo no puede ser negativo.");
        }

        return new SerieComprobante { LocalId = localId, Tipo = tipo, Serie = normalizada, UltimoCorrelativo = ultimoCorrelativo };
    }

    public Guid LocalId { get; private set; }
    public Local Local { get; private set; } = null!;

    public TipoComprobante Tipo { get; private set; }

    public string Serie { get; private set; } = null!;

    /// <summary>El último número usado. El siguiente comprobante lleva UltimoCorrelativo + 1.</summary>
    public int UltimoCorrelativo { get; private set; }

    [GeneratedRegex("^[A-Z0-9]{4}$")]
    private static partial Regex FormatoSerie();
}
