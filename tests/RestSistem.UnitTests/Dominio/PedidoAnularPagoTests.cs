using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;

namespace RestSistem.UnitTests.Dominio;

/// <summary>
/// CU-62 dentro del agregado Pedido, sin BD: RN-124 (turno abierto, sin comprobante vigente, no anulado antes) y
/// RN-125 (el pago no se borra, deja rastro y deja de contar en la cuenta, el estado del pedido, RN-84 y RN-37).
/// </summary>
public sealed class PedidoAnularPagoTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 19);
    private static readonly DateTime Ahora = new(2026, 12, 19, 21, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Despues = Ahora.AddMinutes(10);
    private static readonly Guid Turno = Guid.NewGuid();
    private static readonly Guid Admin = Guid.NewGuid();

    /// <summary>Un pedido PorCobrar de 100 (un plato de 100).</summary>
    private static Pedido PorCobrar(decimal total = 100m)
    {
        var p = Pedido.Abrir(Guid.NewGuid(), Hoy, 1, TipoPedido.ParaLlevar, null, Guid.NewGuid(), null, Guid.NewGuid());
        p.AgregarDetalle(Guid.NewGuid(), 1, total, null, requiereCocina: false, Ahora);
        p.PedirCuenta();
        return p;
    }

    private static Pago Pagar(Pedido p, decimal monto, MetodoPago metodo = MetodoPago.Efectivo) =>
        p.RegistrarPago(null, metodo, monto, null, Turno, Ahora);

    private static Pago Anular(Pedido p, Pago pago, bool turnoAbierto = true, bool conComprobante = false, string motivo = "Monto mal digitado") =>
        p.AnularPago(pago.Id, Admin, motivo, turnoAbierto, conComprobante, Despues);

    [Fact]
    public void Anular_deja_el_saldo_y_el_pedido_pagado_vuelve_a_PorCobrar()
    {
        var p = PorCobrar();
        var pago = Pagar(p, 100m);
        Assert.Equal(EstadoPedido.Pagado, p.Estado);

        Anular(p, pago);

        var cuenta = Assert.Single(p.Cuentas);
        Assert.Equal(EstadoCuenta.Pendiente, cuenta.Estado);
        Assert.Equal(0m, cuenta.Pagado());
        Assert.Equal(100m, cuenta.Saldo());
        Assert.Equal(EstadoPedido.PorCobrar, p.Estado);
        Assert.Null(p.CerradoEn);
    }

    [Fact]
    public void Anular_no_borra_el_pago_y_guarda_quien_cuando_y_por_que()
    {
        var p = PorCobrar();
        var pago = Pagar(p, 40m);

        Anular(p, pago, motivo: "  Era Yape, no efectivo  ");

        Assert.Same(pago, Assert.Single(Assert.Single(p.Cuentas).Pagos)); // sigue ahí (RN-125)
        Assert.True(pago.EstaAnulado);
        Assert.Equal(Despues, pago.AnuladoEn);
        Assert.Equal(Admin, pago.AnuladoPorId);
        Assert.Equal("Era Yape, no efectivo", pago.MotivoAnulacion);
    }

    [Fact]
    public void Anular_un_pago_parcial_deja_el_pedido_PorCobrar_y_se_puede_volver_a_cobrar()
    {
        var p = PorCobrar();
        var malo = Pagar(p, 40m);
        Anular(p, malo);

        Pagar(p, 100m, MetodoPago.Yape); // el saldo volvió completo

        Assert.Equal(EstadoPedido.Pagado, p.Estado);
        Assert.Equal(100m, Assert.Single(p.Cuentas).Pagado());
    }

    [Fact]
    public void Anular_dos_veces_falla()
    {
        var p = PorCobrar();
        var pago = Pagar(p, 40m);
        Anular(p, pago);

        var ex = Assert.Throws<ReglaDominioException>(() => Anular(p, pago));
        Assert.Contains("ya está anulado", ex.Message);
    }

    [Fact]
    public void Anular_con_el_turno_del_pago_cerrado_falla_y_no_cambia_nada()
    {
        var p = PorCobrar();
        var pago = Pagar(p, 100m);

        Assert.Throws<ReglaDominioException>(() => Anular(p, pago, turnoAbierto: false));
        Assert.False(pago.EstaAnulado);
        Assert.Equal(EstadoPedido.Pagado, p.Estado);
    }

    [Fact]
    public void Anular_con_comprobante_vigente_falla()
    {
        var p = PorCobrar();
        var pago = Pagar(p, 100m);

        var ex = Assert.Throws<ReglaDominioException>(() => Anular(p, pago, conComprobante: true));
        Assert.Contains("comprobante vigente", ex.Message);
        Assert.False(pago.EstaAnulado);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Anular_sin_motivo_falla(string motivo)
    {
        var p = PorCobrar();
        var pago = Pagar(p, 40m);

        Assert.Throws<ReglaDominioException>(() => Anular(p, pago, motivo: motivo));
        Assert.False(pago.EstaAnulado);
    }

    [Fact]
    public void Con_solo_pagos_anulados_se_puede_cancelar_y_las_cuentas_se_conservan()
    {
        var p = PorCobrar();
        var pago = Pagar(p, 40m);
        Anular(p, pago);

        p.Cancelar("El cliente se fue", Despues); // RN-84: un pago anulado no cuenta

        Assert.Equal(EstadoPedido.Cancelado, p.Estado);
        Assert.Same(pago, Assert.Single(Assert.Single(p.Cuentas).Pagos)); // el rastro sigue (RN-125)
    }

    [Fact]
    public void Con_un_pago_anulado_la_division_ya_no_cambia()
    {
        var p = PorCobrar();
        Anular(p, Pagar(p, 40m));

        var ex = Assert.Throws<ReglaDominioException>(() => p.DividirEnPartesIguales(2, Despues));
        Assert.Contains("pagos anulados", ex.Message);
    }
}