using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// CU-64: corrige el MÉTODO de un pago de un turno ya cerrado (RN-129), sin tocar ese turno (RN-44) ni lo cobrado
/// (RN-131). Parte del agregado <see cref="TurnoCaja"/> donde se anota (RN-132: protegido por su xmin, RN-86); al pago lo
/// referencia solo por id porque es de otro agregado (Pedido). Inmutable: no se edita ni se borra.
/// </summary>
public class AjusteCaja : Entidad
{
    public const int MotivoMaxLength = 200;

    /// <summary>Para EF.</summary>
    private AjusteCaja()
    {
    }

    internal AjusteCaja(Guid pagoId, MetodoPago metodoOrigen, MetodoPago metodoDestino, decimal monto, string motivo, Guid registradoPorId)
    {
        PagoId = pagoId;
        MetodoOrigen = metodoOrigen;
        MetodoDestino = metodoDestino;
        Monto = monto;
        Motivo = motivo;
        RegistradoPorId = registradoPorId;
    }

    /// <summary>El turno ABIERTO donde se anotó (no el del pago).</summary>
    public Guid TurnoCajaId { get; private set; }

    public Guid PagoId { get; private set; }

    /// <summary>Copia del método del pago al ajustar.</summary>
    public MetodoPago MetodoOrigen { get; private set; }

    public MetodoPago MetodoDestino { get; private set; }

    /// <summary>Lo que se mueve de origen a destino: todo el pago o una parte.</summary>
    public decimal Monto { get; private set; }

    public string Motivo { get; private set; } = string.Empty;

    public Guid RegistradoPorId { get; private set; }
}