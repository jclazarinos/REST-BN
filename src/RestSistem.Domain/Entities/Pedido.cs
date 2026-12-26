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
    /// turnoAperturaId es la caja abierta de referencia (RN-153): sin ella no se abre un pedido (RN-152).
    /// </summary>
    public static Pedido Abrir(Guid localId, DateOnly fecha, int numero, TipoPedido tipo, Guid? mesaId, Guid meseroId,
        string? observaciones, Guid turnoAperturaId)
    {
        if (tipo == TipoPedido.Delivery)
        {
            throw new ReglaDominioException("Un pedido de delivery se abre con su entrega (AbrirDelivery).");
        }

        return Nuevo(localId, fecha, numero, tipo, mesaId, meseroId, observaciones, turnoAperturaId);
    }

    /// <summary>
    /// RN-36: un pedido Delivery nace junto con su entrega Pendiente, en el mismo objeto y la misma transacción.
    /// Así no existe un delivery sin dirección ni una entrega huérfana.
    /// </summary>
    public static Pedido AbrirDelivery(Guid localId, DateOnly fecha, int numero, Guid meseroId, string? observaciones,
        DatosEntrega datos, string? proveedor, decimal? costoEnvio, Guid turnoAperturaId)
    {
        var pedido = Nuevo(localId, fecha, numero, TipoPedido.Delivery, null, meseroId, observaciones, turnoAperturaId);
        pedido.Entrega = new Entrega(datos, proveedor, costoEnvio);
        return pedido;
    }

    private static Pedido Nuevo(Guid localId, DateOnly fecha, int numero, TipoPedido tipo, Guid? mesaId, Guid meseroId,
        string? observaciones, Guid turnoAperturaId)
    {
        if (turnoAperturaId == Guid.Empty)
        {
            throw new ReglaDominioException("Un pedido se abre con una caja abierta en el local.");
        }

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
            TurnoAperturaId = turnoAperturaId,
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

    /// <summary>
    /// RN-153: la caja que estaba abierta al nacer el pedido. Solo es una referencia y no cambia: el dinero entra al turno
    /// que cobra (Pago.TurnoCajaId). Null únicamente en los pedidos anteriores a esta regla.
    /// </summary>
    public Guid? TurnoAperturaId { get; private set; }

    public EstadoPedido Estado { get; private set; } = EstadoPedido.Abierto;

    public ModoDivision ModoDivision { get; private set; } = ModoDivision.Unica;

    /// <summary>Monto fijo en soles (RN-67: entre 0 y el subtotal).</summary>
    public decimal Descuento { get; private set; }

    public string? Observaciones { get; private set; }

    /// <summary>Cuándo se pagó o se canceló.</summary>
    public DateTime? CerradoEn { get; private set; }

    public string? MotivoCancelacion { get; private set; }

    /// <summary>CU-53: a nombre de quién está (Fase 2). Base de las promociones para clientes (RN-55).</summary>
    public Guid? ClienteId { get; private set; }
    public Cliente? Cliente { get; private set; }

    /// <summary>
    /// CU-54 y RN-105: la promoción aplicada y su copia congelada (tipo, valor y público). Con promoción, Descuento lo
    /// calcula ella y se recalcula al cambiar los platos (RN-104: una sola rebaja). Los cuatro van juntos.
    /// </summary>
    public Guid? PromocionId { get; private set; }
    public Promocion? Promocion { get; private set; }

    public TipoDescuento? PromocionTipo { get; private set; }

    public decimal? PromocionValor { get; private set; }

    public PublicoPromocion? PromocionPublico { get; private set; }

    public bool TienePromocion => PromocionId is not null;

    public IReadOnlyCollection<PedidoDetalle> Detalles => _detalles;

    /// <summary>Solo en pedidos Delivery (RN-36). Para modificar el pedido hay que cargarla (Include).</summary>
    public Entrega? Entrega { get; private set; }

    /// <summary>Cómo se cobra (Caja). Vacío hasta que se divide o se registra el primer pago (RN-39).</summary>
    public IReadOnlyCollection<Cuenta> Cuentas => _cuentas;

    /// <summary>RN-84 y RN-125: hay dinero cobrado de verdad. Un pago anulado no cuenta.</summary>
    public bool TienePagos => _cuentas.Any(c => c.TienePagosVigentes);

    /// <summary>
    /// RN-37 y RN-125: algún pago registrado, aunque esté anulado. Mientras exista, sus cuentas no se borran (rehacer la
    /// división o cancelar las borraría, y con ellas el rastro del pago; la FK pagos → cuentas es Restrict).
    /// </summary>
    public bool TienePagosRegistrados => _cuentas.Any(c => c.Pagos.Count > 0);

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
        RecalcularPromocion();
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
    /// CU-60: PorCobrar → Abierto (pidieron la cuenta y luego otro plato). RN-123: solo sin cuentas (ni división ni
    /// pagos), porque las cuentas congelaron un total que Caja ya repartió (RN-85, RN-40).
    /// </summary>
    public void Reabrir()
    {
        if (Estado != EstadoPedido.PorCobrar)
        {
            throw new ReglaDominioException($"Solo se reabre un pedido con la cuenta pedida (este está {Estado}).");
        }

        ExigirSinDividir("reabrir el pedido");
        Estado = EstadoPedido.Abierto;
    }

    /// <summary>
    /// CU-61: lleva un pedido de Salón Abierto o PorCobrar a otra mesa; la anterior queda libre (RN-25, derivado).
    /// Que la mesa sea del local, esté activa y libre (RN-65, RN-64) lo valida el command con la BD.
    /// Devuelve false si ya estaba en esa mesa (no cambia nada).
    /// </summary>
    public bool CambiarMesa(Guid mesaId)
    {
        if (Tipo != TipoPedido.Salon)
        {
            throw new ReglaDominioException("Solo un pedido de salón tiene mesa.");
        }

        if (Estado is not (EstadoPedido.Abierto or EstadoPedido.PorCobrar))
        {
            throw new ReglaDominioException($"Solo se cambia de mesa un pedido abierto o con la cuenta pedida (este está {Estado}).");
        }

        if (MesaId == mesaId)
        {
            return false;
        }

        MesaId = mesaId;
        return true;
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

        // Sin pagos (RN-84), una división de un pedido cancelado no significa nada. Pero si hubo pagos (todos anulados,
        // RN-125), las cuentas se quedan: borrarlas borraría el rastro de esos pagos.
        if (!TienePagosRegistrados)
        {
            _cuentas.Clear();
        }
        Estado = EstadoPedido.Cancelado;
        MotivoCancelacion = motivo.Trim();
        CerradoEn = ahora;
    }

    /// <summary>RN-71 (la parte del estado del plato). Quién puede y si ya se preparó (RN-161) es cosa del command.</summary>
    public void CancelarDetalle(Guid detalleId, string? motivo)
    {
        if (!EstaActivo)
        {
            throw new ReglaDominioException($"El pedido ya está {Estado}: no se puede modificar.");
        }

        ExigirEntregaSinDespachar("quitar platos");
        ExigirSinDividir("quitar platos");

        var detalle = PlatoDe(detalleId);

        // RN-67, solo para un descuento manual: con promoción el descuento se recalcula (RN-105), no se bloquea.
        // Se comprueba ANTES de tocar el plato: si falla, la entidad queda como estaba.
        if (!TienePromocion && !detalle.EstaCancelado && Descuento > Subtotal() - detalle.Importe)
        {
            throw new ReglaDominioException("Sin ese plato el descuento supera el subtotal: reduce el descuento primero.");
        }

        detalle.Cancelar(motivo);
        RecalcularPromocion();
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

    /// <summary>RN-162: el local apagó su pantalla de cocina. Lo que seguía en la cola queda Listo: ya nadie lo marcaría.</summary>
    public void LiberarDeCocina(DateTime ahora)
    {
        foreach (var plato in _detalles.Where(d => d.EstadoCocina is EstadoCocina.Pendiente or EstadoCocina.EnPreparacion))
        {
            plato.CambiarEstadoCocina(EstadoCocina.Listo, ahora);
        }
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

    /// <summary>
    /// CU-62. RN-124: se anula solo con el turno del pago abierto (un turno cerrado ya cuadró, RN-44), si la cuenta no
    /// tiene un comprobante vigente (primero se anula el comprobante, RN-48) y si no se anuló antes. El turno y los
    /// comprobantes son otros agregados: el servicio los consulta y pasa lo que encontró.
    /// RN-125: el pago queda con su rastro y deja de contar; si el pedido estaba Pagado, vuelve a PorCobrar y ocupa de
    /// nuevo su mesa (si otro pedido ya la ocupa, el índice ux_pedidos_mesa_activa lo impide: RN-64).
    /// </summary>
    public Pago AnularPago(
        Guid pagoId, Guid usuarioId, string motivo, bool turnoDelPagoAbierto, bool cuentaConComprobanteVigente, DateTime ahora)
    {
        var cuenta = _cuentas.SingleOrDefault(c => c.Pagos.Any(p => p.Id == pagoId))
            ?? throw new ReglaDominioException("El pedido no tiene ese pago.");
        var pago = cuenta.Pagos.Single(p => p.Id == pagoId);

        // El orden importa para el mensaje: "ya anulado" explica mejor que "turno cerrado" un segundo intento.
        if (pago.EstaAnulado)
        {
            throw new ReglaDominioException("El pago ya está anulado.");
        }

        if (!turnoDelPagoAbierto)
        {
            throw new ReglaDominioException(
                "El turno de caja de ese pago ya se cerró y cuadró: el pago no se puede anular.");
        }

        if (cuentaConComprobanteVigente)
        {
            throw new ReglaDominioException(
                $"La cuenta {cuenta.Numero} tiene un comprobante vigente: anúlalo primero para anular el pago.");
        }

        cuenta.AnularPago(pago, usuarioId, motivo, ahora);

        if (Estado == EstadoPedido.Pagado && cuenta.Estado == EstadoCuenta.Pendiente)
        {
            Estado = EstadoPedido.PorCobrar;
            CerradoEn = null;
        }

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

        // RN-125: rehacer la división borra las cuentas, y con ellas el rastro de un pago anulado.
        if (TienePagosRegistrados)
        {
            throw new ReglaDominioException(
                "El pedido tiene pagos anulados: su división ya no se puede cambiar (se perdería el rastro de esos pagos).");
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

    /// <summary>
    /// RN-85 y RN-123: las cuentas guardan montos congelados que deben sumar el total. El motivo dice la salida real: con
    /// pagos, aunque estén anulados, la división no se puede deshacer (RN-37, RN-125), así que no se pide hacerlo.
    /// </summary>
    private void ExigirSinDividir(string accion)
    {
        if (TienePagos)
        {
            throw new ReglaDominioException($"El pedido ya tiene pagos: no se puede {accion}.");
        }

        if (TienePagosRegistrados)
        {
            throw new ReglaDominioException(
                $"El pedido tiene pagos anulados: ya no se puede {accion} (su cuenta se conserva como rastro de esos pagos).");
        }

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

        LimpiarPromocion(); // RN-104: el descuento manual reemplaza a la promoción
        Descuento = monto;
    }

    // ---------- Cliente y promoción (Fase 2) ----------

    /// <summary>
    /// CU-53 y RN-106. tipo es el del cliente (null si se quita). Que exista y no esté anonimizado lo verifica el
    /// servicio. Si la promoción aplicada exige cliente, no puede quedar un cliente que no calce. No cambia el total, así
    /// que se permite con el pedido dividido.
    /// </summary>
    public void AsignarCliente(Guid? clienteId, TipoCliente? tipo)
    {
        if (!EstaActivo)
        {
            throw new ReglaDominioException($"El pedido ya está {Estado}: no se puede cambiar su cliente.");
        }

        if (clienteId.HasValue != tipo.HasValue)
        {
            throw new ArgumentException("El cliente y su tipo van juntos.", nameof(tipo));
        }

        if (PromocionPublico is { } publico && !Promocion.PublicoAdmite(publico, tipo))
        {
            throw new ReglaDominioException(
                "La promoción aplicada depende del cliente del pedido: quita la promoción primero.");
        }

        ClienteId = clienteId;
    }

    /// <summary>
    /// CU-54. RN-55 (vigente hoy, en esta sede y para este cliente), RN-85 (no dividido), RN-104 (reemplaza al descuento
    /// manual) y RN-105 (copia tipo, valor y público, y calcula el descuento). tipoCliente: el del cliente del pedido.
    /// </summary>
    public void AplicarPromocion(Promocion promocion, TipoCliente? tipoCliente, DateOnly hoy)
    {
        ExigirPromocionModificable("aplicar una promoción");

        if (tipoCliente.HasValue != ClienteId.HasValue)
        {
            throw new ArgumentException("El tipo de cliente debe ser el del cliente del pedido.", nameof(tipoCliente));
        }

        if (promocion.MotivoNoAplicable(LocalId, hoy, tipoCliente) is { } motivo)
        {
            throw new ReglaDominioException(motivo);
        }

        PromocionId = promocion.Id;
        PromocionTipo = promocion.TipoDescuento;
        PromocionValor = promocion.Valor;
        PromocionPublico = promocion.DirigidaA;
        RecalcularPromocion();
    }

    /// <summary>CU-54: sin promoción no queda rebaja (descuento 0). Sin promoción aplicada no hace nada.</summary>
    public void QuitarPromocion()
    {
        if (!TienePromocion)
        {
            return;
        }

        ExigirPromocionModificable("quitar la promoción");
        LimpiarPromocion();
        Descuento = 0;
    }

    private void ExigirPromocionModificable(string accion)
    {
        if (!EstaActivo)
        {
            throw new ReglaDominioException($"El pedido ya está {Estado}: no se puede {accion}.");
        }

        ExigirSinDividir(accion); // RN-85: las cuentas congelaron el total
    }

    /// <summary>RN-105: con promoción, el descuento sigue al subtotal (porcentaje) o se topa en él (monto fijo).</summary>
    private void RecalcularPromocion()
    {
        if (PromocionTipo is { } tipo && PromocionValor is { } valor)
        {
            Descuento = Promocion.Calcular(tipo, valor, Subtotal());
        }
    }

    private void LimpiarPromocion()
    {
        PromocionId = null;
        PromocionTipo = null;
        PromocionValor = null;
        PromocionPublico = null;
    }

    /// <summary>Siempre con punto decimal: el mensaje no debe depender de la cultura del servidor.</summary>
    private static string Soles(decimal monto) => monto.ToString("0.00", CultureInfo.InvariantCulture);
}