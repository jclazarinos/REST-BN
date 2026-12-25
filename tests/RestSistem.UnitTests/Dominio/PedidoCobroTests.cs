using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;

namespace RestSistem.UnitTests.Dominio;

/// <summary>
/// Cuentas y pagos dentro del agregado Pedido, sin BD: RN-37 (dividir PorCobrar y sin pagos), RN-39 (cuenta Unica
/// implícita), RN-40 (suman el total), RN-41 (reparto por ítems), RN-81 (solo PorCobrar), RN-82 (saldo),
/// RN-83 (Pagado derivado), RN-84 (con pagos no se cancela) y RN-85 (dividido, el total no cambia).
/// </summary>
public sealed class PedidoCobroTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 15);
    private static readonly DateTime Ahora = new(2026, 12, 15, 21, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Turno = Guid.NewGuid();

    private static Pedido ParaLlevar() =>
        Pedido.Abrir(Guid.NewGuid(), Hoy, 1, TipoPedido.ParaLlevar, null, Guid.NewGuid(), null, Guid.NewGuid());

    private static PedidoDetalle Plato(Pedido p, decimal precio, int cantidad = 1) =>
        p.AgregarDetalle(Guid.NewGuid(), cantidad, precio, null, requiereCocina: false, Ahora);

    /// <summary>Un pedido PorCobrar de 100 (un plato de 100).</summary>
    private static Pedido PorCobrar(decimal total = 100m)
    {
        var p = ParaLlevar();
        Plato(p, total);
        p.PedirCuenta();
        return p;
    }

    private static Pago Pagar(Pedido p, decimal monto, short? cuenta = null, MetodoPago metodo = MetodoPago.Efectivo) =>
        p.RegistrarPago(cuenta, metodo, monto, null, Turno, Ahora);

    // ---------- Pagar (RN-39, RN-81, RN-82, RN-83) ----------

    [Fact]
    public void Pagar_sin_dividir_crea_la_cuenta_unica()
    {
        var p = PorCobrar();
        Pagar(p, 40m);

        var cuenta = Assert.Single(p.Cuentas);
        Assert.Equal(1, cuenta.Numero);
        Assert.Equal(100m, cuenta.Monto);
        Assert.Equal(60m, cuenta.Saldo());
        Assert.Equal(EstadoCuenta.Pendiente, cuenta.Estado);
        Assert.Equal(EstadoPedido.PorCobrar, p.Estado);
    }

    [Fact]
    public void Ultimo_pago_cierra_el_pedido()
    {
        var p = PorCobrar();
        Pagar(p, 70m, metodo: MetodoPago.Yape);
        Pagar(p, 30m);

        Assert.Equal(EstadoCuenta.Pagada, Assert.Single(p.Cuentas).Estado);
        Assert.Equal(EstadoPedido.Pagado, p.Estado);
        Assert.Equal(Ahora, p.CerradoEn);
        Assert.False(p.EstaActivo); // la mesa queda libre
    }

    [Fact]
    public void Pagar_pedido_abierto_falla()
    {
        var p = ParaLlevar();
        Plato(p, 10m);
        Assert.Throws<ReglaDominioException>(() => Pagar(p, 10m));
        Assert.Empty(p.Cuentas);
    }

    [Fact]
    public void Pago_mayor_que_el_saldo_falla()
    {
        var p = PorCobrar();
        Pagar(p, 90m);
        var ex = Assert.Throws<ReglaDominioException>(() => Pagar(p, 10.01m));
        Assert.Contains("10.00", ex.Message);
    }

    [Fact]
    public void Pedido_pagado_no_admite_mas_pagos()
    {
        var p = PorCobrar();
        Pagar(p, 100m);
        Assert.Throws<ReglaDominioException>(() => Pagar(p, 1m));
    }

    [Fact]
    public void Con_varias_cuentas_hay_que_indicar_cual()
    {
        var p = PorCobrar();
        p.DividirEnPartesIguales(2, Ahora);
        Assert.Throws<ReglaDominioException>(() => Pagar(p, 50m));
        Assert.Throws<ReglaDominioException>(() => Pagar(p, 50m, cuenta: 3));
    }

    [Fact]
    public void Pedido_dividido_queda_Pagado_cuando_todas_las_cuentas_estan_saldadas()
    {
        var p = PorCobrar();
        p.DividirEnPartesIguales(2, Ahora);

        Pagar(p, 50m, cuenta: 1);
        Assert.Equal(EstadoPedido.PorCobrar, p.Estado);

        Pagar(p, 50m, cuenta: 2);
        Assert.Equal(EstadoPedido.Pagado, p.Estado);
    }

    // ---------- Dividir (RN-37, RN-40, RN-41) ----------

    [Fact]
    public void Partes_iguales_reparte_los_centimos_en_la_ultima()
    {
        var p = PorCobrar(100m);
        p.DividirEnPartesIguales(3, Ahora);

        Assert.Equal([33.33m, 33.33m, 33.34m], p.Cuentas.OrderBy(c => c.Numero).Select(c => c.Monto));
        Assert.Equal(ModoDivision.PartesIguales, p.ModoDivision);
    }

    [Fact]
    public void Montos_que_no_suman_fallan()
    {
        var p = PorCobrar(100m);
        Assert.Throws<ReglaDominioException>(() => p.DividirPorMontos([("Ana", 60m), ("Luis", 30m)], Ahora));
        Assert.Empty(p.Cuentas);
    }

    [Fact]
    public void Montos_que_suman_el_total_crean_las_cuentas_con_etiqueta()
    {
        var p = PorCobrar(100m);
        p.DividirPorMontos([("Ana", 60m), ("Empresa", 40m)], Ahora);
        Assert.Equal(["Ana", "Empresa"], p.Cuentas.OrderBy(c => c.Numero).Select(c => c.Etiqueta));
    }

    [Fact]
    public void Por_items_reparte_cantidades_y_prorratea_el_descuento()
    {
        var p = ParaLlevar();
        var cervezas = Plato(p, 10m, cantidad: 3); // 30
        var lomo = Plato(p, 70m);                  // 70 → subtotal 100
        p.AplicarDescuento(10m);                   // total 90
        p.PedirCuenta();

        p.DividirPorItems(
        [
            ("Ana", [new ItemDeCuenta(lomo.Id, 1), new ItemDeCuenta(cervezas.Id, 1)]), // 80 − 8 = 72
            ("Luis", [new ItemDeCuenta(cervezas.Id, 2)]),                               // 20 − 2 = 18
        ], Ahora);

        var cuentas = p.Cuentas.OrderBy(c => c.Numero).ToList();
        Assert.Equal(72m, cuentas[0].Monto);
        Assert.Equal(18m, cuentas[1].Monto);
        Assert.Equal(90m, cuentas.Sum(c => c.Monto));
        Assert.Equal(2, cuentas[0].Items.Count);
    }

    [Fact]
    public void Por_items_con_centimos_suma_exactamente_el_total()
    {
        var p = ParaLlevar();
        var a = Plato(p, 10m);
        var b = Plato(p, 10m);
        var c = Plato(p, 10m);
        p.AplicarDescuento(10m); // total 20: 6.67 + 6.67 + resto
        p.PedirCuenta();

        p.DividirPorItems([(null, [new ItemDeCuenta(a.Id, 1)]), (null, [new ItemDeCuenta(b.Id, 1)]), (null, [new ItemDeCuenta(c.Id, 1)])], Ahora);

        Assert.Equal(20m, p.Cuentas.Sum(x => x.Monto));
        Assert.Equal(6.66m, p.Cuentas.Single(x => x.Numero == 3).Monto);
    }

    [Fact]
    public void Por_items_incompleto_o_excedido_falla()
    {
        var p = ParaLlevar();
        var cervezas = Plato(p, 10m, cantidad: 3);
        p.PedirCuenta();

        Assert.Throws<ReglaDominioException>(() => p.DividirPorItems([(null, [new ItemDeCuenta(cervezas.Id, 2)])], Ahora));
        Assert.Throws<ReglaDominioException>(() => p.DividirPorItems(
            [(null, [new ItemDeCuenta(cervezas.Id, 2)]), (null, [new ItemDeCuenta(cervezas.Id, 2)])], Ahora));
    }

    [Fact]
    public void Por_items_con_plato_cancelado_o_ajeno_falla()
    {
        var p = ParaLlevar();
        var plato = Plato(p, 10m);
        var cancelado = Plato(p, 5m);
        p.CancelarDetalle(cancelado.Id, "Se equivocó"); // nace Listo (sin cocina): RN-71 exige motivo
        p.PedirCuenta();

        Assert.Throws<ReglaDominioException>(() => p.DividirPorItems(
            [(null, [new ItemDeCuenta(plato.Id, 1), new ItemDeCuenta(cancelado.Id, 1)])], Ahora));
        Assert.Throws<ReglaDominioException>(() => p.DividirPorItems(
            [(null, [new ItemDeCuenta(plato.Id, 1), new ItemDeCuenta(Guid.NewGuid(), 1)])], Ahora));
    }

    [Fact]
    public void Plato_repetido_en_la_misma_cuenta_falla()
    {
        var p = ParaLlevar();
        var cervezas = Plato(p, 10m, cantidad: 2);
        p.PedirCuenta();
        Assert.Throws<ReglaDominioException>(() => p.DividirPorItems(
            [(null, [new ItemDeCuenta(cervezas.Id, 1), new ItemDeCuenta(cervezas.Id, 1)])], Ahora));
    }

    [Fact]
    public void Dividir_pedido_abierto_falla()
    {
        var p = ParaLlevar();
        Plato(p, 10m);
        Assert.Throws<ReglaDominioException>(() => p.DividirUnica(Ahora));
    }

    [Fact]
    public void Dividir_con_pagos_falla_y_deshacer_tambien()
    {
        var p = PorCobrar();
        p.DividirEnPartesIguales(2, Ahora);
        Pagar(p, 10m, cuenta: 1);

        Assert.Throws<ReglaDominioException>(() => p.DividirUnica(Ahora));
        Assert.Throws<ReglaDominioException>(() => p.DeshacerDivision());
        Assert.Equal(2, p.Cuentas.Count);
    }

    [Fact]
    public void Redividir_sin_pagos_reemplaza_las_cuentas()
    {
        var p = PorCobrar();
        p.DividirEnPartesIguales(4, Ahora);
        p.DividirUnica(Ahora);
        Assert.Equal(100m, Assert.Single(p.Cuentas).Monto);
    }

    [Fact]
    public void Cuenta_de_monto_cero_nace_pagada_y_cierra_el_pedido()
    {
        var p = ParaLlevar();
        Plato(p, 15m);
        p.AplicarDescuento(15m); // cortesía: total 0
        p.PedirCuenta();

        p.DividirUnica(Ahora);

        Assert.Equal(EstadoCuenta.Pagada, Assert.Single(p.Cuentas).Estado);
        Assert.Equal(EstadoPedido.Pagado, p.Estado);
    }

    // ---------- Dividido, el total no cambia (RN-85) · con pagos no se cancela (RN-84) ----------

    [Fact]
    public void Dividido_no_admite_descuento_ni_quitar_platos()
    {
        var p = ParaLlevar();
        var plato = Plato(p, 60m);
        Plato(p, 40m);
        p.PedirCuenta();
        p.DividirUnica(Ahora);

        Assert.Throws<ReglaDominioException>(() => p.AplicarDescuento(5m));
        Assert.Throws<ReglaDominioException>(() => p.CancelarDetalle(plato.Id, "error"));

        p.DeshacerDivision();
        p.AplicarDescuento(5m);
        Assert.Equal(95m, p.Total());
    }

    [Fact]
    public void Pedido_con_pagos_no_se_cancela()
    {
        var p = PorCobrar();
        Pagar(p, 10m);
        Assert.Throws<ReglaDominioException>(() => p.Cancelar("Se fue sin pagar el resto", Ahora));
        Assert.Equal(EstadoPedido.PorCobrar, p.Estado);
    }

    [Fact]
    public void Cancelar_pedido_dividido_sin_pagos_borra_la_division()
    {
        var p = PorCobrar();
        p.DividirEnPartesIguales(2, Ahora);
        p.Cancelar("Se fueron", Ahora);
        Assert.Empty(p.Cuentas);
        Assert.Equal(EstadoPedido.Cancelado, p.Estado);
    }
}
