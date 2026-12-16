using System.Globalization;

using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>Un plato (o parte de su cantidad) que paga una cuenta en el modo PorItems.</summary>
public sealed record ItemDeCuenta(Guid DetalleId, int Cantidad);

/// <summary>
/// Lo que paga una persona (o "todo junto", si hay una sola). Parte del agregado <see cref="Pedido"/>, como los platos:
/// nace con Pedido.Dividir* o con el primer pago (RN-39) y solo cambia a través del pedido (RN-73).
/// El monto se congela al dividir (RN-40).
/// </summary>
public class Cuenta : Entidad
{
    public const int EtiquetaMaxLength = 50;

    private readonly List<CuentaItem> _items = [];
    private readonly List<Pago> _pagos = [];

    /// <summary>Para EF.</summary>
    private Cuenta()
    {
    }

    internal Cuenta(short numero, string? etiqueta, decimal monto, IEnumerable<ItemDeCuenta>? items = null)
    {
        if (monto < 0)
        {
            throw new ReglaDominioException("El monto de una cuenta no puede ser negativo.");
        }

        Numero = numero;
        Etiqueta = string.IsNullOrWhiteSpace(etiqueta) ? null : etiqueta.Trim();
        Monto = monto;
        foreach (var item in items ?? [])
        {
            _items.Add(new CuentaItem(item.DetalleId, item.Cantidad));
        }

        // RN-83: una cuenta de monto 0 (descuento total) no tiene nada que cobrar.
        Estado = monto == 0 ? EstadoCuenta.Pagada : EstadoCuenta.Pendiente;
    }

    public Guid PedidoId { get; private set; }
    public Pedido Pedido { get; private set; } = null!;

    /// <summary>1, 2, 3… dentro del pedido (único).</summary>
    public short Numero { get; private set; }

    /// <summary>"Ana", "Empresa".</summary>
    public string? Etiqueta { get; private set; }

    public decimal Monto { get; private set; }

    public EstadoCuenta Estado { get; private set; }

    public IReadOnlyCollection<CuentaItem> Items => _items;

    public IReadOnlyCollection<Pago> Pagos => _pagos;

    public decimal Pagado() => _pagos.Sum(p => p.Monto);

    public decimal Saldo() => Monto - Pagado();

    /// <summary>RN-82: nunca más que el saldo. RN-83: saldada, pasa a Pagada.</summary>
    internal Pago RegistrarPago(MetodoPago metodo, decimal monto, string? referencia, Guid turnoCajaId)
    {
        if (Estado == EstadoCuenta.Pagada)
        {
            throw new ReglaDominioException($"La cuenta {Numero} ya está pagada.");
        }

        if (monto <= 0)
        {
            throw new ReglaDominioException("El monto del pago debe ser mayor que cero.");
        }

        if (monto > Saldo())
        {
            throw new ReglaDominioException(
                $"El pago ({Soles(monto)}) supera el saldo de la cuenta {Numero} ({Soles(Saldo())}).");
        }

        var pago = new Pago(metodo, monto, referencia, turnoCajaId);
        _pagos.Add(pago);

        if (Saldo() == 0)
        {
            Estado = EstadoCuenta.Pagada;
        }

        return pago;
    }

    private static string Soles(decimal monto) => monto.ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>
/// Qué parte de un plato paga una cuenta (modo PorItems). Sin Id propio, como las tablas puente: PK (CuentaId, PedidoDetalleId).
/// </summary>
public class CuentaItem : IAuditable
{
    /// <summary>Para EF.</summary>
    private CuentaItem()
    {
    }

    internal CuentaItem(Guid pedidoDetalleId, int cantidad)
    {
        if (cantidad <= 0)
        {
            throw new ReglaDominioException("La cantidad repartida debe ser mayor que cero.");
        }

        PedidoDetalleId = pedidoDetalleId;
        Cantidad = cantidad;
    }

    public Guid CuentaId { get; private set; }

    public Guid PedidoDetalleId { get; private set; }
    public PedidoDetalle PedidoDetalle { get; private set; } = null!;

    public int Cantidad { get; private set; }

    public DateTime CreadoEn { get; set; }

    public DateTime? ActualizadoEn { get; set; }
}

/// <summary>
/// Un cobro a una cuenta, con un método. Parte del agregado Pedido (dentro de su cuenta); al turno lo referencia solo
/// por id (RN-43). Inmutable: en esta fase un pago no se anula.
/// </summary>
public class Pago : Entidad
{
    public const int ReferenciaMaxLength = 100;

    /// <summary>Para EF.</summary>
    private Pago()
    {
    }

    internal Pago(MetodoPago metodo, decimal monto, string? referencia, Guid turnoCajaId)
    {
        Metodo = metodo;
        Monto = monto;
        Referencia = string.IsNullOrWhiteSpace(referencia) ? null : referencia.Trim();
        TurnoCajaId = turnoCajaId;
    }

    public Guid CuentaId { get; private set; }

    public Guid TurnoCajaId { get; private set; }

    public MetodoPago Metodo { get; private set; }

    public decimal Monto { get; private set; }

    /// <summary>Número de operación (Yape, tarjeta, transferencia).</summary>
    public string? Referencia { get; private set; }
}
