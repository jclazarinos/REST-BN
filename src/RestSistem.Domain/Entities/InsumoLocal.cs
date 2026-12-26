using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// El stock de un insumo en una sede. RN-155: el stock no tiene setter público; solo cambia con un método que devuelve
/// el movimiento que lo explica, así no puede quedar un cambio sin su registro.
/// </summary>
public class InsumoLocal : IAuditable
{
    /// <summary>Para EF. La fila la crea el almacén de existencias la primera vez que se usa el insumo en la sede.</summary>
    private InsumoLocal()
    {
    }

    public InsumoLocal(Guid insumoId, Guid localId)
    {
        InsumoId = insumoId;
        LocalId = localId;
    }

    public Guid InsumoId { get; private set; }
    public Insumo Insumo { get; private set; } = null!;

    public Guid LocalId { get; private set; }
    public Local Local { get; private set; } = null!;

    /// <summary>Puede ser negativo (RN-157): una venta no se frena porque falte registrar una compra.</summary>
    public decimal Stock { get; private set; }

    /// <summary>Por debajo de este valor se avisa (CU-71). 0 = sin aviso, salvo que el stock quede en negativo.</summary>
    public decimal StockMinimo { get; private set; }

    /// <summary>Costo de una unidad (un gramo, un mililitro, una botella). RN-158: promedio ponderado de las compras.</summary>
    public decimal Costo { get; private set; }

    public DateTime CreadoEn { get; set; }

    public DateTime? ActualizadoEn { get; set; }

    /// <summary>Datos de la sede que no son stock. Sin costo, se conserva el que calcularon las compras.</summary>
    public void Configurar(decimal stockMinimo, decimal? costo)
    {
        if (stockMinimo < 0 || costo < 0)
        {
            throw new ReglaDominioException("El stock mínimo y el costo no pueden ser negativos.");
        }

        StockMinimo = stockMinimo;
        Costo = costo ?? Costo;
    }

    /// <summary>CU-73 y RN-158: sube el stock y promedia el costo. Sin stock previo (0 o negativo) vale el de la compra.</summary>
    public MovimientoInventario Comprar(decimal cantidad, decimal costoTotal, string motivo, Guid usuarioId)
    {
        ExigirPositiva(cantidad);
        if (costoTotal < 0)
        {
            throw new ReglaDominioException("El costo de la compra no puede ser negativo.");
        }

        var valorPrevio = Stock > 0 ? Stock * Costo : 0;
        var cantidadPrevia = Stock > 0 ? Stock : 0;
        Costo = decimal.Round((valorPrevio + costoTotal) / (cantidadPrevia + cantidad), 6, MidpointRounding.AwayFromZero);
        return Mover(TipoMovimiento.Compra, cantidad, decimal.Round(costoTotal / cantidad, 6, MidpointRounding.AwayFromZero), motivo, usuarioId);
    }

    /// <summary>RN-156: lo que gastó una venta. Nunca se niega (RN-157).</summary>
    public MovimientoInventario Vender(decimal cantidad, string motivo, Guid usuarioId, Guid? pedidoDetalleId = null)
    {
        ExigirPositiva(cantidad);
        return Mover(TipoMovimiento.Venta, -cantidad, Costo, motivo, usuarioId, pedidoDetalleId);
    }

    /// <summary>
    /// RN-161: deshace lo que gastó un plato anulado, al costo con que se vendió. Si ya estaba preparado, lo mismo sale
    /// como merma: el stock queda igual, pero deja de contar como venta. No aplica el tope de <see cref="Mermar"/>: esa
    /// comida ya salió del almacén, aunque el stock esté en negativo.
    /// </summary>
    public IReadOnlyList<MovimientoInventario> AnularVenta(
        decimal cantidad, decimal costoUnitario, bool preparado, string motivo, Guid usuarioId, Guid pedidoDetalleId)
    {
        ExigirPositiva(cantidad);
        var anulacion = Mover(TipoMovimiento.Anulacion, cantidad, costoUnitario, motivo, usuarioId, pedidoDetalleId);
        return preparado
            ? [anulacion, Mover(TipoMovimiento.Merma, -cantidad, costoUnitario, motivo, usuarioId, pedidoDetalleId)]
            : [anulacion];
    }

    /// <summary>CU-74: se perdió algo que estaba en el almacén, así que no puede ser más de lo que hay.</summary>
    public MovimientoInventario Mermar(decimal cantidad, string motivo, Guid usuarioId)
    {
        ExigirPositiva(cantidad);
        if (cantidad > Stock)
        {
            throw new ReglaDominioException(
                "La merma es mayor que el stock registrado. Si hay más de lo que dice el sistema, corrígelo primero con un conteo.");
        }

        return Mover(TipoMovimiento.Merma, -cantidad, Costo, motivo, usuarioId);
    }

    /// <summary>CU-75: el stock pasa a ser lo contado. Si coincide no hay nada que registrar (null).</summary>
    public MovimientoInventario? Contar(decimal contado, string motivo, Guid usuarioId)
    {
        if (contado < 0)
        {
            throw new ReglaDominioException("Lo contado no puede ser negativo.");
        }

        return contado == Stock ? null : Mover(TipoMovimiento.Ajuste, contado - Stock, Costo, motivo, usuarioId);
    }

    private MovimientoInventario Mover(TipoMovimiento tipo, decimal cantidad, decimal costoUnitario, string motivo, Guid usuarioId,
        Guid? pedidoDetalleId = null)
    {
        if (string.IsNullOrWhiteSpace(motivo))
        {
            throw new ReglaDominioException("Indica el motivo del cambio de stock.");
        }

        Stock += cantidad;
        return new MovimientoInventario(LocalId, InsumoId, tipo, cantidad, Stock, costoUnitario, motivo.Trim(), usuarioId, pedidoDetalleId);
    }

    private static void ExigirPositiva(decimal cantidad)
    {
        if (cantidad <= 0)
        {
            throw new ReglaDominioException("La cantidad debe ser mayor que cero.");
        }
    }
}
