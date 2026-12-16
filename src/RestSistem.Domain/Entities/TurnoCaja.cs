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
