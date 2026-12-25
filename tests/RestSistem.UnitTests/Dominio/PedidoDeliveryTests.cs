using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;

namespace RestSistem.UnitTests.Dominio;

/// <summary>
/// El pedido Delivery como agregado (pedido + platos + entrega), sin BD: RN-36 (nace con su entrega), RN-75 (despachar
/// con todo listo), RN-76 (despachar entrega los platos), RN-77 (despachado, los platos no cambian) y RN-74 (cancelar
/// el pedido cancela la entrega pendiente).
/// </summary>
public sealed class PedidoDeliveryTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 15);
    private static readonly DateTime Ahora = new(2026, 12, 15, 20, 0, 0, DateTimeKind.Utc);

    private static Pedido Delivery() =>
        Pedido.AbrirDelivery(Guid.NewGuid(), Hoy, 7, Guid.NewGuid(), "Sin ají",
            new DatosEntrega("Av. Arequipa 123", null, "Ana Pérez", "987654321"), null, null, Guid.NewGuid());

    private static PedidoDetalle Plato(Pedido p, bool requiereCocina = true) =>
        p.AgregarDetalle(Guid.NewGuid(), 1, 20m, null, requiereCocina, Ahora);

    private static void Terminar(Pedido p, PedidoDetalle plato) => p.CambiarEstadoPlato(plato.Id, EstadoCocina.Listo, Ahora);

    // ---------- Abrir ----------

    [Fact]
    public void Abrir_delivery_crea_entrega_pendiente()
    {
        var p = Delivery();
        Assert.Equal(TipoPedido.Delivery, p.Tipo);
        Assert.Equal(EstadoPedido.Abierto, p.Estado);
        Assert.Null(p.MesaId);
        Assert.NotNull(p.Entrega);
        Assert.Equal(EstadoEntrega.Pendiente, p.Entrega.Estado);
    }

    [Fact]
    public void Abrir_normal_rechaza_delivery()
    {
        Assert.Throws<ReglaDominioException>(() =>
            Pedido.Abrir(Guid.NewGuid(), Hoy, 1, TipoPedido.Delivery, null, Guid.NewGuid(), null, Guid.NewGuid()));
    }

    [Fact]
    public void Pedido_que_no_es_delivery_no_se_despacha()
    {
        var salon = Pedido.Abrir(Guid.NewGuid(), Hoy, 1, TipoPedido.ParaLlevar, null, Guid.NewGuid(), null, Guid.NewGuid());
        Assert.Null(salon.Entrega);
        Assert.Throws<ReglaDominioException>(() => salon.Despachar(null, null, Ahora));
    }

    // ---------- Despachar (RN-75, RN-76) ----------

    [Fact]
    public void Despachar_sin_platos_falla()
    {
        Assert.Throws<ReglaDominioException>(() => Delivery().Despachar(null, null, Ahora));
    }

    [Fact]
    public void Despachar_con_solo_platos_cancelados_falla()
    {
        var p = Delivery();
        var plato = Plato(p);
        p.CancelarDetalle(plato.Id, null);
        Assert.Throws<ReglaDominioException>(() => p.Despachar(null, null, Ahora));
    }

    [Fact]
    public void Despachar_con_plato_en_preparacion_falla_y_no_toca_nada()
    {
        var p = Delivery();
        var listo = Plato(p, requiereCocina: false);
        var enCocina = Plato(p);
        p.CambiarEstadoPlato(enCocina.Id, EstadoCocina.EnPreparacion, Ahora);

        var ex = Assert.Throws<ReglaDominioException>(() => p.Despachar(null, null, Ahora));
        Assert.Contains("1 plato", ex.Message);
        Assert.Equal(EstadoEntrega.Pendiente, p.Entrega!.Estado);
        Assert.Equal(EstadoCocina.Listo, listo.EstadoCocina);
    }

    [Fact]
    public void Despachar_marca_los_platos_Entregado()
    {
        var p = Delivery();
        var cocinado = Plato(p);
        var bebida = Plato(p, requiereCocina: false);
        var cancelado = Plato(p);
        p.CancelarDetalle(cancelado.Id, null);
        Terminar(p, cocinado);

        p.Despachar(null, null, Ahora);

        Assert.Equal(EstadoCocina.Entregado, cocinado.EstadoCocina);
        Assert.Equal(EstadoCocina.Entregado, bebida.EstadoCocina);
        Assert.Equal(Ahora, cocinado.EntregadoEn);
        Assert.Equal(EstadoCocina.Cancelado, cancelado.EstadoCocina);
    }

    // ---------- Despachado, los platos no cambian (RN-77) ----------

    [Fact]
    public void Delivery_despachado_no_admite_platos()
    {
        var p = Delivery();
        Plato(p, requiereCocina: false);
        p.Despachar(null, null, Ahora);

        Assert.Throws<ReglaDominioException>(() => Plato(p));
    }

    [Fact]
    public void Delivery_despachado_no_permite_quitar_platos()
    {
        var p = Delivery();
        var bebida = Plato(p, requiereCocina: false);
        p.Despachar(null, null, Ahora);

        Assert.Throws<ReglaDominioException>(() => p.CancelarDetalle(bebida.Id, "error"));
    }

    [Fact]
    public void Delivery_en_camino_o_entregado_no_se_cancela()
    {
        var p = Delivery();
        Plato(p, requiereCocina: false);
        p.Despachar(null, null, Ahora);
        Assert.Throws<ReglaDominioException>(() => p.Cancelar("El cliente se arrepintió", Ahora));

        p.ConfirmarEntrega(Ahora);
        Assert.Throws<ReglaDominioException>(() => p.Cancelar("El cliente se arrepintió", Ahora));
        Assert.Equal(EstadoPedido.Abierto, p.Estado);
    }

    [Fact]
    public void Delivery_fallido_si_se_cancela_y_no_admite_platos()
    {
        var p = Delivery();
        Plato(p, requiereCocina: false);
        p.Despachar(null, null, Ahora);
        p.RegistrarFallo("Dirección errada");

        Assert.Throws<ReglaDominioException>(() => Plato(p));

        p.Cancelar("No se pudo entregar", Ahora);
        Assert.Equal(EstadoPedido.Cancelado, p.Estado);
        Assert.Equal(EstadoEntrega.Fallido, p.Entrega!.Estado);
    }

    // ---------- Cancelar un delivery pendiente (RN-74) ----------

    [Fact]
    public void Cancelar_delivery_pendiente_cancela_su_entrega()
    {
        var p = Delivery();
        Plato(p);

        p.Cancelar("Cliente canceló por teléfono", Ahora);

        Assert.Equal(EstadoPedido.Cancelado, p.Estado);
        Assert.Equal(EstadoEntrega.Cancelada, p.Entrega!.Estado);
        Assert.Throws<ReglaDominioException>(() => p.Despachar(null, null, Ahora));
    }

    [Fact]
    public void Delivery_pendiente_admite_platos_y_quitar_platos()
    {
        var p = Delivery();
        var plato = Plato(p);
        Plato(p);
        p.CancelarDetalle(plato.Id, null);
        Assert.Equal(20m, p.Total());
    }
}
