using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;

namespace RestSistem.UnitTests.Dominio;

/// <summary>
/// CU-64 dentro del agregado TurnoCaja, sin BD: RN-129 (pago de un turno cerrado y no anulado), RN-131 (solo cambia el
/// método: destino distinto, 0 &lt; monto &lt;= pago, motivo) y RN-132 (se anota en un turno abierto).
/// </summary>
public sealed class TurnoCajaAjusteTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 19);
    private static readonly DateTime Ahora = new(2026, 12, 19, 21, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Admin = Guid.NewGuid();

    /// <summary>Un pago de 60 en Efectivo (el pedido queda Pagado) registrado en un turno de ayer.</summary>
    private static Pago PagoEnEfectivo(decimal monto = 60m)
    {
        var p = Pedido.Abrir(Guid.NewGuid(), Hoy, 1, TipoPedido.ParaLlevar, null, Guid.NewGuid(), null, Guid.NewGuid());
        p.AgregarDetalle(Guid.NewGuid(), 1, monto, null, requiereCocina: false, Ahora);
        p.PedirCuenta();
        return p.RegistrarPago(null, MetodoPago.Efectivo, monto, null, Guid.NewGuid(), Ahora);
    }

    private static TurnoCaja TurnoDeHoy() => TurnoCaja.Abrir(Guid.NewGuid(), Guid.NewGuid(), 100m);

    [Fact]
    public void Registrar_ajuste_copia_el_metodo_origen_y_queda_en_el_turno()
    {
        var turno = TurnoDeHoy();
        var pago = PagoEnEfectivo();

        var ajuste = turno.RegistrarAjuste(pago, turnoDelPagoCerrado: true, MetodoPago.Yape, 60m, "  Era Yape  ", Admin);

        Assert.Same(ajuste, Assert.Single(turno.Ajustes));
        Assert.Equal(pago.Id, ajuste.PagoId);
        Assert.Equal(MetodoPago.Efectivo, ajuste.MetodoOrigen);
        Assert.Equal(MetodoPago.Yape, ajuste.MetodoDestino);
        Assert.Equal(60m, ajuste.Monto);
        Assert.Equal("Era Yape", ajuste.Motivo);
        Assert.Equal(Admin, ajuste.RegistradoPorId);
        Assert.Equal(MetodoPago.Efectivo, pago.Metodo); // el pago original no cambia
    }

    [Fact]
    public void Ajuste_parcial_mueve_solo_una_parte()
    {
        var ajuste = TurnoDeHoy().RegistrarAjuste(PagoEnEfectivo(), true, MetodoPago.Tarjeta, 20m, "Parte con tarjeta", Admin);
        Assert.Equal(20m, ajuste.Monto);
    }

    [Fact]
    public void Turno_del_pago_abierto_falla() =>
        AssertFalla(t => t.RegistrarAjuste(PagoEnEfectivo(), turnoDelPagoCerrado: false, MetodoPago.Yape, 60m, "x", Admin), "sigue abierto");

    [Fact]
    public void Pago_anulado_falla()
    {
        var p = Pedido.Abrir(Guid.NewGuid(), Hoy, 1, TipoPedido.ParaLlevar, null, Guid.NewGuid(), null, Guid.NewGuid());
        p.AgregarDetalle(Guid.NewGuid(), 1, 60m, null, requiereCocina: false, Ahora);
        p.PedirCuenta();
        var pago = p.RegistrarPago(null, MetodoPago.Efectivo, 60m, null, Guid.NewGuid(), Ahora);
        p.AnularPago(pago.Id, Admin, "mal", turnoDelPagoAbierto: true, cuentaConComprobanteVigente: false, Ahora);

        AssertFalla(t => t.RegistrarAjuste(pago, true, MetodoPago.Yape, 60m, "x", Admin), "anulado");
    }

    [Fact]
    public void Turno_donde_se_anota_cerrado_falla()
    {
        var turno = TurnoDeHoy();
        turno.Cerrar(100m, 100m, Ahora, null);

        var ex = Assert.Throws<ReglaDominioException>(() => turno.RegistrarAjuste(PagoEnEfectivo(), true, MetodoPago.Yape, 60m, "x", Admin));
        Assert.Contains("cerrado", ex.Message);
        Assert.Empty(turno.Ajustes);
    }

    [Fact]
    public void Mismo_metodo_falla() =>
        AssertFalla(t => t.RegistrarAjuste(PagoEnEfectivo(), true, MetodoPago.Efectivo, 60m, "x", Admin), "otro método");

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(60.01)]
    public void Monto_fuera_de_rango_falla(decimal monto) =>
        AssertFalla(t => t.RegistrarAjuste(PagoEnEfectivo(60m), true, MetodoPago.Yape, monto, "x", Admin), "0.01 al monto del pago (60.00)");

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Sin_motivo_falla(string motivo) =>
        AssertFalla(t => t.RegistrarAjuste(PagoEnEfectivo(), true, MetodoPago.Yape, 60m, motivo, Admin), "motivo");

    private static void AssertFalla(Action<TurnoCaja> accion, string mensaje)
    {
        var turno = TurnoDeHoy();
        var ex = Assert.Throws<ReglaDominioException>(() => accion(turno));
        Assert.Contains(mensaje, ex.Message);
        Assert.Empty(turno.Ajustes); // nada a medias
    }
}