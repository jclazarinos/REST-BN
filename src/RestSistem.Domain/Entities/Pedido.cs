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
    private readonly List<Cuenta> _cuentas = [];

    /// <summary>Para EF.</summary>
    private Pedido()
    {
    }

    /// <summary>
    /// Abre un pedido de salón o para llevar. El número (RN-70) lo da el contador del local y día antes de llamar aquí.
    /// RN-27: Salon exige mesa; los demás tipos no llevan. Delivery tiene su propia fábrica (RN-36).
    /// </summary>
    public static Pedido Abrir(Guid localId, DateOnly fecha, int numero, TipoPedido tipo, Guid? mesaId, Guid meseroId, string? observaciones)
    {
        if (tipo == TipoPedido.Delivery)
        {
            throw new ReglaDominioException("Un pedido de delivery se abre con su entrega (AbrirDelivery).");
        }

        return Nuevo(localId, fecha, numero, tipo, mesaId, meseroId, observaciones);
    }

    /// <summary>
    /// RN-36: un pedido Delivery nace junto con su entrega Pendiente, en el mismo objeto y la misma transacción.
    /// Así no existe un delivery sin dirección ni una entrega huérfana.
    /// </summary>
    public static Pedido AbrirDelivery(Guid localId, DateOnly fecha, int numero, Guid meseroId, string? observaciones,
        DatosEntrega datos, string? proveedor, decimal? costoEnvio)
    {
        var pedido = Nuevo(localId, fecha, numero, TipoPedido.Delivery, null, meseroId, observaciones);
        pedido.Entrega = new Entrega(datos, proveedor, costoEnvio);
        return pedido;
    }

    private static Pedido Nuevo(Guid localId, DateOnly fecha, int numero, TipoPedido tipo, Guid? mesaId, Guid meseroId, string? observaciones)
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

    /// <summary>Solo en pedidos Delivery (RN-36). Para modificar el pedido hay que cargarla (Include).</summary>
    public Entrega? Entrega { get; private set; }

    /// <summary>Cómo se cobra (Caja). Vacío hasta que se divide o se registra el primer pago (RN-39).</summary>
    public IReadOnlyCollection<Cuenta> Cuentas => _cuentas;

    public bool TienePagos => _cuentas.Any(c => c.Pagos.Count > 0);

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

        ExigirEntregaSinDespachar("agregar platos");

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

        // RN-84: con dinero cobrado no se cancela; devolverlo queda fuera del sistema en esta fase.
        if (TienePagos)
        {
            throw new ReglaDominioException("El pedido ya tiene pagos: no se puede cancelar.");
        }

        // RN-77: si la comida ya salió (EnCamino) o llegó (Entregado), no hay nada que cancelar. Tras un Fallido, sí.
        var entrega = EntregaCargada();
        if (entrega?.Estado is EstadoEntrega.EnCamino or EstadoEntrega.Entregado)
        {
            throw new ReglaDominioException($"La entrega está {entrega.Estado}: el pedido ya no se puede cancelar.");
        }

        // RN-74: la entrega pendiente se cancela con su pedido. Todo se validó antes de tocar nada.
        if (entrega?.EstaPendiente == true)
        {
            entrega.Cancelar();
        }

        foreach (var detalle in _detalles.Where(d => d.EstadoCocina is not (EstadoCocina.Entregado or EstadoCocina.Cancelado)))
        {
            detalle.Cancelar(motivo);
        }

        _cuentas.Clear(); // sin pagos (RN-84): una división de un pedido cancelado no significa nada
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

        ExigirEntregaSinDespachar("quitar platos");
        ExigirSinDividir("quitar platos");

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

    // ---------- Caja: cuentas y pagos (solo cambian a través del pedido: RN-73) ----------

    /// <summary>CU-28, modo Unica: una sola cuenta por el total ("todo junto").</summary>
    public void DividirUnica(DateTime ahora)
    {
        PrepararDivision();
        _cuentas.Add(new Cuenta(1, null, Total()));
        TerminarDivision(ModoDivision.Unica, ahora);
    }

    /// <summary>CU-28 y RN-40: total ÷ n redondeado hacia abajo a céntimos; el residuo va a la última cuenta.</summary>
    public void DividirEnPartesIguales(int partes, DateTime ahora)
    {
        if (partes is < 2 or > MaximoCuentas)
        {
            throw new ReglaDominioException($"Se divide en 2 a {MaximoCuentas} partes.");
        }

        PrepararDivision();
        var total = Total();
        var parte = decimal.Round(total / partes, 2, MidpointRounding.ToZero);
        for (short i = 1; i <= partes; i++)
        {
            _cuentas.Add(new Cuenta(i, null, i == partes ? total - (parte * (partes - 1)) : parte));
        }

        TerminarDivision(ModoDivision.PartesIguales, ahora);
    }

    /// <summary>CU-28 y RN-40: montos libres que deben sumar exactamente el total.</summary>
    public void DividirPorMontos(IReadOnlyList<(string? Etiqueta, decimal Monto)> cuentas, DateTime ahora)
    {
        ValidarCantidadDeCuentas(cuentas.Count);
        PrepararDivision();

        var suma = cuentas.Sum(c => c.Monto);
        if (suma != Total())
        {
            throw new ReglaDominioException($"Las cuentas suman {Soles(suma)} y el total es {Soles(Total())}.");
        }

        short numero = 1;
        foreach (var (etiqueta, monto) in cuentas)
        {
            _cuentas.Add(new Cuenta(numero++, etiqueta, monto));
        }

        TerminarDivision(ModoDivision.Montos, ahora);
    }

    /// <summary>
    /// CU-28, RN-41 y RN-40: cada plato no cancelado se reparte completo (se puede partir su cantidad: 1 de 3 cervezas
    /// a cada uno). El monto de cada cuenta es lo suyo menos su parte del descuento, prorrateado por importe;
    /// los céntimos que deja el redondeo van a la última cuenta, así la suma es exactamente el total.
    /// </summary>
    public void DividirPorItems(IReadOnlyList<(string? Etiqueta, IReadOnlyList<ItemDeCuenta> Items)> cuentas, DateTime ahora)
    {
        ValidarCantidadDeCuentas(cuentas.Count);
        PrepararDivision();

        var vivos = _detalles.Where(d => !d.EstaCancelado).ToDictionary(d => d.Id);
        var repartido = new Dictionary<Guid, int>();
        foreach (var item in cuentas.SelectMany(c => c.Items))
        {
            if (!vivos.ContainsKey(item.DetalleId))
            {
                throw new ReglaDominioException("Solo se reparten platos no cancelados de este pedido.");
            }

            repartido[item.DetalleId] = repartido.GetValueOrDefault(item.DetalleId) + item.Cantidad;
        }

        var malRepartidos = vivos.Values.Count(d => repartido.GetValueOrDefault(d.Id) != d.Cantidad);
        if (malRepartidos > 0)
        {
            throw new ReglaDominioException(
                $"Cada plato se reparte completo, ni más ni menos: revisa {malRepartidos} plato(s).");
        }

        if (cuentas.Any(c => c.Items.Count == 0))
        {
            throw new ReglaDominioException("Cada cuenta lleva al menos un plato.");
        }

        // La PK de cuenta_items es (cuenta, plato): repetirlo daría un error de BD en vez de un 422.
        if (cuentas.Any(c => c.Items.GroupBy(it => it.DetalleId).Any(g => g.Count() > 1)))
        {
            throw new ReglaDominioException("Un plato aparece dos veces en la misma cuenta: junta sus cantidades.");
        }

        var subtotal = Subtotal();
        var total = Total();
        decimal asignado = 0;
        for (var i = 0; i < cuentas.Count; i++)
        {
            decimal monto;
            if (i == cuentas.Count - 1)
            {
                monto = total - asignado;
            }
            else
            {
                var importe = cuentas[i].Items.Sum(it => it.Cantidad * vivos[it.DetalleId].PrecioUnitario);
                var descuento = subtotal == 0 ? 0 : decimal.Round(Descuento * importe / subtotal, 2, MidpointRounding.AwayFromZero);
                monto = importe - descuento;
            }

            _cuentas.Add(new Cuenta((short)(i + 1), cuentas[i].Etiqueta, monto, cuentas[i].Items));
            asignado += monto;
        }

        TerminarDivision(ModoDivision.PorItems, ahora);
    }

    /// <summary>CU-28 y RN-37: vuelve a "sin dividir" (y libera el total: RN-85), solo si aún no hay pagos.</summary>
    public void DeshacerDivision()
    {
        PrepararDivision();
        ModoDivision = ModoDivision.Unica;
    }

    /// <summary>
    /// CU-32. RN-81: solo PorCobrar. RN-39: sin dividir, crea la cuenta Unica. RN-82 (saldo) lo exige la cuenta.
    /// RN-83: con todas las cuentas saldadas, el pedido queda Pagado y la mesa libre.
    /// </summary>
    public Pago RegistrarPago(short? numeroCuenta, MetodoPago metodo, decimal monto, string? referencia, Guid turnoCajaId, DateTime ahora)
    {
        if (Estado != EstadoPedido.PorCobrar)
        {
            throw new ReglaDominioException(Estado == EstadoPedido.Abierto
                ? "Primero pide la cuenta: solo se cobra un pedido PorCobrar."
                : $"El pedido ya está {Estado}: no admite pagos.");
        }

        if (_cuentas.Count == 0)
        {
            _cuentas.Add(new Cuenta(1, null, Total()));
            ModoDivision = ModoDivision.Unica;
        }

        Cuenta cuenta;
        if (numeroCuenta is { } numero)
        {
            cuenta = _cuentas.SingleOrDefault(c => c.Numero == numero)
                ?? throw new ReglaDominioException($"El pedido no tiene la cuenta {numero}.");
        }
        else
        {
            cuenta = _cuentas.Count == 1
                ? _cuentas[0]
                : throw new ReglaDominioException($"El pedido está dividido en {_cuentas.Count} cuentas: indica cuál se paga.");
        }

        var pago = cuenta.RegistrarPago(metodo, monto, referencia, turnoCajaId);
        CerrarSiEstaSaldado(ahora);
        return pago;
    }

    public const int MaximoCuentas = 20;

    /// <summary>RN-37: se divide (o se deshace) solo un pedido PorCobrar y sin pagos. Empieza de cero.</summary>
    private void PrepararDivision()
    {
        if (Estado != EstadoPedido.PorCobrar)
        {
            throw new ReglaDominioException($"Solo se divide un pedido PorCobrar (este está {Estado}).");
        }

        if (TienePagos)
        {
            throw new ReglaDominioException("El pedido ya tiene pagos: su división no se puede cambiar.");
        }

        _cuentas.Clear();
    }

    private void TerminarDivision(ModoDivision modo, DateTime ahora)
    {
        ModoDivision = modo;
        CerrarSiEstaSaldado(ahora); // un total 0 (descuento total) queda Pagado al dividir (RN-83)
    }

    private static void ValidarCantidadDeCuentas(int cantidad)
    {
        if (cantidad is < 1 or > MaximoCuentas)
        {
            throw new ReglaDominioException($"Se divide en 1 a {MaximoCuentas} cuentas.");
        }
    }

    /// <summary>RN-83.</summary>
    private void CerrarSiEstaSaldado(DateTime ahora)
    {
        if (_cuentas.Count > 0 && _cuentas.All(c => c.Estado == EstadoCuenta.Pagada))
        {
            Estado = EstadoPedido.Pagado;
            CerradoEn = ahora;
        }
    }

    /// <summary>RN-85: las cuentas guardan montos congelados que deben sumar el total.</summary>
    private void ExigirSinDividir(string accion)
    {
        if (_cuentas.Count > 0)
        {
            throw new ReglaDominioException($"La cuenta ya está dividida: deshaz la división para {accion}.");
        }
    }

    // ---------- Delivery (la entrega solo cambia a través del pedido: RN-73) ----------

    /// <summary>
    /// CU-26. RN-75: sale con todo Listo y al menos un plato. RN-76: los platos Listo pasan a Entregado (salen del pase),
    /// porque en delivery no hay un mesero que los lleve a la mesa. El estado del pedido no importa: puede estar pagado.
    /// </summary>
    public void Despachar(string? proveedor, decimal? costoEnvio, DateTime ahora)
    {
        var entrega = EntregaRequerida();

        // Si ya no está Pendiente, el mensaje correcto es el del ciclo de la entrega (lo da Entrega.Despachar).
        if (entrega.EstaPendiente)
        {
            var vivos = _detalles.Where(d => !d.EstaCancelado).ToList();
            if (vivos.Count == 0)
            {
                throw new ReglaDominioException("El pedido no tiene platos: no hay nada que despachar.");
            }

            var enCocina = vivos.Count(d => d.EstadoCocina is EstadoCocina.Pendiente or EstadoCocina.EnPreparacion);
            if (enCocina > 0)
            {
                throw new ReglaDominioException(
                    enCocina == 1 ? "Falta 1 plato por salir de cocina." : $"Faltan {enCocina} platos por salir de cocina.");
            }
        }

        entrega.Despachar(proveedor, costoEnvio, ahora);

        foreach (var plato in _detalles.Where(d => d.EstadoCocina == EstadoCocina.Listo))
        {
            plato.Entregar(ahora);
        }
    }

    /// <summary>CU-27 y RN-74: el repartidor llegó.</summary>
    public void ConfirmarEntrega(DateTime ahora) => EntregaRequerida().ConfirmarEntrega(ahora);

    /// <summary>CU-27, RN-74 y RN-78: no se pudo entregar. El pedido queda para cancelarlo o cobrarlo según se decida.</summary>
    public void RegistrarFallo(string motivo) => EntregaRequerida().RegistrarFallo(motivo);

    /// <summary>CU-45: corregir dirección o teléfono antes de despachar.</summary>
    public void CorregirEntrega(DatosEntrega datos) => EntregaRequerida().Corregir(datos);

    private Entrega EntregaRequerida() =>
        EntregaCargada() ?? throw new ReglaDominioException("Este pedido no es de delivery.");

    /// <summary>
    /// La entrega de un pedido Delivery. Si es Delivery y no vino cargada, el pedido se está modificando sin su agregado
    /// completo: es un error de programación (como modificar un plato sin su pedido), no del usuario.
    /// </summary>
    private Entrega? EntregaCargada()
    {
        if (Tipo != TipoPedido.Delivery)
        {
            return null;
        }

        return Entrega ?? throw new InvalidOperationException(
            "Un pedido Delivery se modifica con su entrega cargada: agrega Include(p => p.Entrega).");
    }

    /// <summary>RN-77: con la entrega despachada (o cerrada) los platos ya no cambian.</summary>
    private void ExigirEntregaSinDespachar(string accion)
    {
        var entrega = EntregaCargada();
        if (entrega is not null && !entrega.EstaPendiente)
        {
            throw new ReglaDominioException($"La entrega está {entrega.Estado}: ya no se pueden {accion}.");
        }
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

        ExigirSinDividir("cambiar el descuento");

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
