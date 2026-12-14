using System.Globalization;

using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// Lo que consume una mesa, un pedido para llevar o un delivery. Es la raíz de sus platos:
/// los detalles solo se agregan o cancelan a través del pedido, que custodia el ciclo de estados
/// (Abierto → PorCobrar → Pagado · Cancelado). Quién puede hacer cada cosa lo deciden los permisos en el servicio.
/// </summary>
public class Pedido : Entidad
{
    public const int ObservacionesMaxLength = 300;
    public const int MotivoMaxLength = 200;

    private readonly List<PedidoDetalle> _detalles = [];

    /// <summary>Para EF.</summary>
    private Pedido()
    {
    }

    /// <summary>
    /// Abre un pedido. El número (RN-70) lo da el contador del local y día antes de llamar aquí.
    /// RN-27: Salon exige mesa; los demás tipos no llevan.
    /// </summary>
    public static Pedido Abrir(Guid localId, DateOnly fecha, int numero, TipoPedido tipo, Guid? mesaId, Guid meseroId, string? observaciones)
    {
        if (tipo == TipoPedido.Salon && mesaId is null)
        {
            throw new ReglaDominioException("Un pedido de salón necesita una mesa.");
        }

        if (tipo != TipoPedido.Salon && mesaId is not null)
        {
            throw new ReglaDominioException("Solo los pedidos de salón llevan mesa.");
        }

        return new Pedido
        {
            LocalId = localId,
            Fecha = fecha,
            Numero = numero,
            Tipo = tipo,
            MesaId = mesaId,
            MeseroId = meseroId,
            Observaciones = string.IsNullOrWhiteSpace(observaciones) ? null : observaciones.Trim(),
        };
    }

    public Guid LocalId { get; private set; }
    public Local Local { get; private set; } = null!;

    /// <summary>Fecha de Lima en que se abrió: junto con Numero, identifica el pedido en el día ("#12 de hoy").</summary>
    public DateOnly Fecha { get; private set; }

    public int Numero { get; private set; }

    public TipoPedido Tipo { get; private set; }

    public Guid? MesaId { get; private set; }
    public Mesa? Mesa { get; private set; }

    /// <summary>Quien lo abrió. Sin pedidos.ver_todos, cada uno ve solo los suyos (RN-32).</summary>
    public Guid MeseroId { get; private set; }
    public Usuario Mesero { get; private set; } = null!;

    public EstadoPedido Estado { get; private set; } = EstadoPedido.Abierto;

    public ModoDivision ModoDivision { get; private set; } = ModoDivision.Unica;

    /// <summary>Monto fijo en soles (RN-67: entre 0 y el subtotal).</summary>
    public decimal Descuento { get; private set; }

    public string? Observaciones { get; private set; }

    /// <summary>Cuándo se pagó o se canceló.</summary>
    public DateTime? CerradoEn { get; private set; }

    public string? MotivoCancelacion { get; private set; }

    public IReadOnlyCollection<PedidoDetalle> Detalles => _detalles;

    /// <summary>Ocupa la mesa: Abierto o PorCobrar (RN-25, RN-64).</summary>
    public bool EstaActivo => Estado is EstadoPedido.Abierto or EstadoPedido.PorCobrar;

    /// <summary>RN-31: Σ cantidad × precio de los platos NO cancelados.</summary>
    public decimal Subtotal() => _detalles.Where(d => !d.EstaCancelado).Sum(d => d.Importe);

    /// <summary>RN-31: no se guarda; se calcula.</summary>
    public decimal Total() => Subtotal() - Descuento;

    /// <summary>RN-29: solo se agregan platos mientras está Abierto. El precio llega ya copiado de la sede (RN-28).</summary>
    public PedidoDetalle AgregarDetalle(Guid productoId, int cantidad, decimal precioUnitario, string? nota, bool requiereCocina, DateTime ahora)
    {
        if (Estado != EstadoPedido.Abierto)
        {
            throw new ReglaDominioException($"Solo se agregan platos a un pedido abierto (este está {Estado}).");
        }

        var detalle = new PedidoDetalle(productoId, cantidad, precioUnitario,
            string.IsNullOrWhiteSpace(nota) ? null : nota.Trim(), requiereCocina, ahora);
        _detalles.Add(detalle);
        return detalle;
    }

    /// <summary>RN-29 y RN-68: Abierto → PorCobrar, y solo si hay algo que cobrar.</summary>
    public void PedirCuenta()
    {
        if (Estado != EstadoPedido.Abierto)
        {
            throw new ReglaDominioException($"Solo se pide la cuenta de un pedido abierto (este está {Estado}).");
        }

        if (_detalles.All(d => d.EstaCancelado))
        {
            throw new ReglaDominioException("El pedido no tiene platos: cancélalo en lugar de pedir la cuenta.");
        }

        Estado = EstadoPedido.PorCobrar;
    }

    /// <summary>
    /// RN-69: cancela el pedido y sus platos aún no entregados; la mesa queda libre porque ya no está activo.
    /// RN-30: el motivo es obligatorio.
    /// </summary>
    public void Cancelar(string motivo, DateTime ahora)
    {
        if (!EstaActivo)
        {
            throw new ReglaDominioException($"El pedido ya está {Estado}: no se puede cancelar.");
        }

        if (string.IsNullOrWhiteSpace(motivo))
        {
            throw new ReglaDominioException("Indica el motivo de la cancelación.");
        }

        foreach (var detalle in _detalles.Where(d => d.EstadoCocina is not (EstadoCocina.Entregado or EstadoCocina.Cancelado)))
        {
            detalle.Cancelar(motivo);
        }

        Estado = EstadoPedido.Cancelado;
        MotivoCancelacion = motivo.Trim();
        CerradoEn = ahora;
    }

    /// <summary>RN-71 (la parte del estado del plato). El permiso según el estado lo verifica el servicio.</summary>
    public void CancelarDetalle(Guid detalleId, string? motivo)
    {
        if (!EstaActivo)
        {
            throw new ReglaDominioException($"El pedido ya está {Estado}: no se puede modificar.");
        }

        var detalle = PlatoDe(detalleId);

        // Se comprueba ANTES de tocar el plato: si falla, la entidad queda como estaba.
        if (!detalle.EstaCancelado && Descuento > Subtotal() - detalle.Importe)
        {
            throw new ReglaDominioException("Sin ese plato el descuento supera el subtotal: reduce el descuento primero.");
        }

        detalle.Cancelar(motivo);
    }

    /// <summary>
    /// CU-24 y RN-33: la cocina avanza un plato. Pasa por la raíz para que el cambio cuente como cambio del pedido (RN-73).
    /// El estado del pedido no importa: un Para llevar se cobra antes de que salga la comida.
    /// </summary>
    public PedidoDetalle CambiarEstadoPlato(Guid detalleId, EstadoCocina destino, DateTime ahora)
    {
        var detalle = PlatoDe(detalleId);
        detalle.CambiarEstadoCocina(destino, ahora);
        return detalle;
    }

    /// <summary>CU-43 y RN-33: el mesero entrega un plato Listo.</summary>
    public PedidoDetalle EntregarPlato(Guid detalleId, DateTime ahora)
    {
        var detalle = PlatoDe(detalleId);
        detalle.Entregar(ahora);
        return detalle;
    }

    private PedidoDetalle PlatoDe(Guid detalleId) =>
        _detalles.SingleOrDefault(d => d.Id == detalleId)
            ?? throw new ReglaDominioException("El plato no pertenece a este pedido.");

    /// <summary>RN-67: monto fijo entre 0 y el subtotal, mientras el pedido siga activo.</summary>
    public void AplicarDescuento(decimal monto)
    {
        if (!EstaActivo)
        {
            throw new ReglaDominioException($"El pedido ya está {Estado}: no admite descuentos.");
        }

        if (monto < 0)
        {
            throw new ReglaDominioException("El descuento no puede ser negativo.");
        }

        if (monto > Subtotal())
        {
            throw new ReglaDominioException($"El descuento ({Soles(monto)}) supera el subtotal ({Soles(Subtotal())}).");
        }

        Descuento = monto;
    }

    /// <summary>Siempre con punto decimal: el mensaje no debe depender de la cultura del servidor.</summary>
    private static string Soles(decimal monto) => monto.ToString("0.00", CultureInfo.InvariantCulture);
}
