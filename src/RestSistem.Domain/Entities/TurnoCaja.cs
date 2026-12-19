using System.Globalization;

using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// El cajón de un cajero: se abre con el sencillo (monto inicial), recibe los pagos que él cobra (RN-43) y se cierra
/// cuadrando el efectivo (RN-44). Es un agregado propio: los pagos lo referencian solo por id. Abierto mientras
/// <see cref="CerradoEn"/> es null; un cajero tiene a lo sumo uno abierto (RN-42, lo garantiza un índice único parcial).
/// </summary>
public class TurnoCaja : Entidad
{
    public const int ObservacionesMaxLength = 300;

    private readonly List<AjusteCaja> _ajustes = [];

    /// <summary>Para EF.</summary>
    private TurnoCaja()
    {
    }

    public static TurnoCaja Abrir(Guid localId, Guid cajeroId, decimal montoInicial)
    {
        if (montoInicial < 0)
        {
            throw new ReglaDominioException("El monto inicial no puede ser negativo.");
        }

        return new TurnoCaja { LocalId = localId, CajeroId = cajeroId, MontoInicial = montoInicial };
    }

    public Guid LocalId { get; private set; }
    public Local Local { get; private set; } = null!;

    public Guid CajeroId { get; private set; }
    public Usuario Cajero { get; private set; } = null!;

    public decimal MontoInicial { get; private set; }

    public DateTime? CerradoEn { get; private set; }

    /// <summary>RN-44: snapshot al cerrar = monto inicial + pagos en efectivo del turno.</summary>
    public decimal? MontoEsperado { get; private set; }

    /// <summary>Lo que el cajero contó al cerrar.</summary>
    public decimal? MontoDeclarado { get; private set; }

    /// <summary>Declarado − esperado: negativa si falta dinero.</summary>
    public decimal? Diferencia { get; private set; }

    public string? Observaciones { get; private set; }

    public bool EstaAbierto => CerradoEn is null;

    /// <summary>
    /// CU-64: ajustes anotados en este turno (de pagos de turnos ya cerrados). No cambian su efectivo esperado ni sus
    /// totales (RN-132): hoy nadie movió dinero; corrigen el método en los reportes.
    /// </summary>
    public IReadOnlyCollection<AjusteCaja> Ajustes => _ajustes;

    /// <summary>
    /// CU-64. RN-132: se anota en un turno abierto. RN-129: el pago es de un turno ya cerrado (el servicio lo consulta: es
    /// otro agregado) y no está anulado. RN-131: solo cambia el método (destino distinto, 0 &lt; monto &lt;= pago) y lleva
    /// motivo. RN-130 (uno por pago) lo comprueba el servicio y lo garantiza el índice ux_ajustes_caja_pago.
    /// </summary>
    public AjusteCaja RegistrarAjuste(
        Pago pago, bool turnoDelPagoCerrado, MetodoPago metodoDestino, decimal monto, string motivo, Guid usuarioId)
    {
        if (!EstaAbierto)
        {
            throw new ReglaDominioException("El turno donde se anota el ajuste está cerrado: elige un turno abierto del local.");
        }

        if (pago.EstaAnulado)
        {
            throw new ReglaDominioException("El pago está anulado: no se ajusta.");
        }

        if (!turnoDelPagoCerrado)
        {
            throw new ReglaDominioException(
                "El turno de ese pago sigue abierto: anúlalo y regístralo de nuevo con el método correcto (no hace falta un ajuste).");
        }

        if (metodoDestino == pago.Metodo)
        {
            throw new ReglaDominioException($"El pago ya es {pago.Metodo}: el ajuste debe pasarlo a otro método.");
        }

        if (monto <= 0 || monto > pago.Monto)
        {
            throw new ReglaDominioException(
                $"El monto del ajuste va de 0.01 al monto del pago ({pago.Monto.ToString("0.00", CultureInfo.InvariantCulture)}).");
        }

        var texto = motivo?.Trim();
        if (string.IsNullOrEmpty(texto))
        {
            throw new ReglaDominioException("Indica el motivo del ajuste.");
        }

        if (texto.Length > AjusteCaja.MotivoMaxLength)
        {
            throw new ReglaDominioException($"El motivo admite hasta {AjusteCaja.MotivoMaxLength} caracteres.");
        }

        var ajuste = new AjusteCaja(pago.Id, pago.Metodo, metodoDestino, monto, texto, usuarioId);
        _ajustes.Add(ajuste);
        return ajuste;
    }

    /// <summary>
    /// RN-44. El esperado lo calcula quien tiene los pagos (el servicio, con una suma en la BD); el turno guarda el cuadre.
    /// </summary>
    public void Cerrar(decimal montoDeclarado, decimal montoEsperado, DateTime ahora, string? observaciones)
    {
        if (!EstaAbierto)
        {
            throw new ReglaDominioException("El turno ya está cerrado.");
        }

        if (montoDeclarado < 0)
        {
            throw new ReglaDominioException("El monto declarado no puede ser negativo.");
        }

        MontoEsperado = montoEsperado;
        MontoDeclarado = montoDeclarado;
        Diferencia = montoDeclarado - montoEsperado;
        Observaciones = string.IsNullOrWhiteSpace(observaciones) ? null : observaciones.Trim();
        CerradoEn = ahora;
    }
}