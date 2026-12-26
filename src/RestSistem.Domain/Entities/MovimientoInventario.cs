using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// RN-155: un cambio de stock, con quién y por qué. Inmutable: un error se corrige con otro movimiento, no editando la
/// historia. Solo lo crea <see cref="InsumoLocal"/>, al cambiar su stock.
/// </summary>
public class MovimientoInventario : Entidad
{
    public const int MotivoMaxLength = 200;

    /// <summary>Para EF.</summary>
    private MovimientoInventario()
    {
    }

    internal MovimientoInventario(Guid localId, Guid insumoId, TipoMovimiento tipo, decimal cantidad, decimal stockResultante,
        decimal costoUnitario, string motivo, Guid usuarioId, Guid? pedidoDetalleId)
    {
        LocalId = localId;
        InsumoId = insumoId;
        Tipo = tipo;
        Cantidad = cantidad;
        StockResultante = stockResultante;
        CostoUnitario = costoUnitario;
        Motivo = motivo;
        UsuarioId = usuarioId;
        PedidoDetalleId = pedidoDetalleId;
    }

    public Guid LocalId { get; private set; }

    public Guid InsumoId { get; private set; }
    public Insumo Insumo { get; private set; } = null!;

    public TipoMovimiento Tipo { get; private set; }

    /// <summary>Con signo: positivo entra, negativo sale.</summary>
    public decimal Cantidad { get; private set; }

    public decimal StockResultante { get; private set; }

    /// <summary>En una compra, lo que costó esa compra; en lo demás, el costo promedio de ese momento.</summary>
    public decimal CostoUnitario { get; private set; }

    public string Motivo { get; private set; } = string.Empty;

    public Guid UsuarioId { get; private set; }
    public Usuario Usuario { get; private set; } = null!;

    /// <summary>
    /// El plato que lo causó (RN-160 y RN-161). Al anularlo se deshace lo que ese plato gastó de verdad, aunque su receta
    /// haya cambiado después. Null en compras, conteos y mermas sueltas.
    /// </summary>
    public Guid? PedidoDetalleId { get; private set; }
}
