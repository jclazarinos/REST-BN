using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;

namespace RestSistem.UnitTests.Dominio;

/// <summary>
/// El ciclo del pedido sin BD: RN-27 (salón con mesa), RN-29 (solo Abierto), RN-31 (total), RN-66 (sin cocina nace Listo),
/// RN-67 (tope del descuento), RN-68 (cuenta con platos), RN-69 (cancelar), RN-71 (estado del plato).
/// </summary>
public sealed class PedidoTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 14);
    private static readonly DateTime Ahora = new(2026, 12, 14, 20, 0, 0, DateTimeKind.Utc);

    private static Pedido Salon() =>
        Pedido.Abrir(Guid.NewGuid(), Hoy, 1, TipoPedido.Salon, Guid.NewGuid(), Guid.NewGuid(), null);

    private static PedidoDetalle Plato(Pedido p, int cantidad = 1, decimal precio = 10m, bool requiereCocina = true) =>
        p.AgregarDetalle(Guid.NewGuid(), cantidad, precio, null, requiereCocina, Ahora);

    // ---------- Abrir ----------

    [Fact]
    public void Pedido_nuevo_esta_abierto_sin_platos_y_ocupa_la_mesa()
    {
        var p = Salon();
        Assert.Equal(EstadoPedido.Abierto, p.Estado);
        Assert.Empty(p.Detalles);
        Assert.True(p.EstaActivo);
        Assert.Equal(0m, p.Total());
    }

    [Fact]
    public void Salon_sin_mesa_falla()
    {
        Assert.Throws<ReglaDominioException>(() =>
            Pedido.Abrir(Guid.NewGuid(), Hoy, 1, TipoPedido.Salon, null, Guid.NewGuid(), null));
    }

    [Fact]
    public void Para_llevar_con_mesa_falla()
    {
        Assert.Throws<ReglaDominioException>(() =>
            Pedido.Abrir(Guid.NewGuid(), Hoy, 1, TipoPedido.ParaLlevar, Guid.NewGuid(), Guid.NewGuid(), null));
    }

    // ---------- Platos ----------

    [Fact]
    public void Plato_de_cocina_entra_Pendiente()
    {
        var plato = Plato(Salon());
        Assert.Equal(EstadoCocina.Pendiente, plato.EstadoCocina);
        Assert.Null(plato.ListoEn);
    }

    [Fact]
    public void Bebida_sin_cocina_nace_Listo()
    {
        var bebida = Plato(Salon(), requiereCocina: false);
        Assert.Equal(EstadoCocina.Listo, bebida.EstadoCocina);
        Assert.Equal(Ahora, bebida.ListoEn);
    }

    [Fact]
    public void Cantidad_cero_falla()
    {
        Assert.Throws<ReglaDominioException>(() => Plato(Salon(), cantidad: 0));
    }

    [Fact]
    public void Agregar_a_pedido_por_cobrar_falla()
    {
        var p = Salon();
        Plato(p);
        p.PedirCuenta();
        Assert.Throws<ReglaDominioException>(() => Plato(p));
    }

    [Fact]
    public void Total_excluye_platos_cancelados()
    {
        var p = Salon();
        Plato(p, cantidad: 2, precio: 25.50m);
        var cancelado = Plato(p, precio: 40m);
        p.CancelarDetalle(cancelado.Id, null);

        Assert.Equal(51.00m, p.Subtotal());
        Assert.Equal(51.00m, p.Total());
    }

    // ---------- Pedir la cuenta ----------

    [Fact]
    public void Pedir_cuenta_pasa_a_PorCobrar_y_sigue_ocupando_la_mesa()
    {
        var p = Salon();
        Plato(p);
        p.PedirCuenta();
        Assert.Equal(EstadoPedido.PorCobrar, p.Estado);
        Assert.True(p.EstaActivo);
    }

    [Fact]
    public void Pedir_cuenta_sin_platos_falla()
    {
        Assert.Throws<ReglaDominioException>(() => Salon().PedirCuenta());
    }

    [Fact]
    public void Pedir_cuenta_con_todos_los_platos_cancelados_falla()
    {
        var p = Salon();
        p.CancelarDetalle(Plato(p).Id, null);
        Assert.Throws<ReglaDominioException>(p.PedirCuenta);
    }

    [Fact]
    public void Pedir_cuenta_dos_veces_falla()
    {
        var p = Salon();
        Plato(p);
        p.PedirCuenta();
        Assert.Throws<ReglaDominioException>(p.PedirCuenta);
    }

    // ---------- Cancelar ----------

    [Fact]
    public void Cancelar_cancela_sus_platos_y_libera_la_mesa()
    {
        var p = Salon();
        var plato = Plato(p);
        var bebida = Plato(p, requiereCocina: false);

        p.Cancelar("Se fueron sin consumir", Ahora);

        Assert.Equal(EstadoPedido.Cancelado, p.Estado);
        Assert.False(p.EstaActivo);
        Assert.Equal(Ahora, p.CerradoEn);
        Assert.Equal("Se fueron sin consumir", p.MotivoCancelacion);
        Assert.All(new[] { plato, bebida }, d => Assert.Equal(EstadoCocina.Cancelado, d.EstadoCocina));
    }

    [Fact]
    public void Cancelar_sin_motivo_falla()
    {
        Assert.Throws<ReglaDominioException>(() => Salon().Cancelar("  ", Ahora));
    }

    [Fact]
    public void Cancelar_un_pedido_cancelado_falla()
    {
        var p = Salon();
        p.Cancelar("Error", Ahora);
        Assert.Throws<ReglaDominioException>(() => p.Cancelar("Otra vez", Ahora));
    }

    // ---------- Cancelar un plato ----------

    [Fact]
    public void Plato_pendiente_se_cancela_sin_motivo()
    {
        var p = Salon();
        var plato = Plato(p);
        p.CancelarDetalle(plato.Id, null);
        Assert.Equal(EstadoCocina.Cancelado, plato.EstadoCocina);
    }

    [Fact]
    public void Plato_listo_exige_motivo()
    {
        var p = Salon();
        var bebida = Plato(p, requiereCocina: false); // nace Listo
        Assert.Throws<ReglaDominioException>(() => p.CancelarDetalle(bebida.Id, null));

        p.CancelarDetalle(bebida.Id, "Se derramó");
        Assert.Equal("Se derramó", bebida.MotivoCancelacion);
    }

    [Fact]
    public void Plato_de_otro_pedido_falla()
    {
        var p = Salon();
        Assert.Throws<ReglaDominioException>(() => p.CancelarDetalle(Guid.NewGuid(), null));
    }

    [Fact]
    public void Cancelar_plato_que_dejaria_el_descuento_sobre_el_subtotal_falla_sin_tocar_el_plato()
    {
        var p = Salon();
        Plato(p, precio: 10m);
        var caro = Plato(p, precio: 50m);
        p.AplicarDescuento(30m);

        Assert.Throws<ReglaDominioException>(() => p.CancelarDetalle(caro.Id, null));
        Assert.Equal(EstadoCocina.Pendiente, caro.EstadoCocina);
    }

    // ---------- Descuento ----------

    [Fact]
    public void Descuento_se_resta_del_total()
    {
        var p = Salon();
        Plato(p, cantidad: 2, precio: 30m);
        p.AplicarDescuento(15.50m);
        Assert.Equal(44.50m, p.Total());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(60.01)]
    public void Descuento_negativo_o_mayor_al_subtotal_falla(double monto)
    {
        var p = Salon();
        Plato(p, cantidad: 2, precio: 30m);
        Assert.Throws<ReglaDominioException>(() => p.AplicarDescuento((decimal)monto)); // InlineData no admite decimal
    }
}
