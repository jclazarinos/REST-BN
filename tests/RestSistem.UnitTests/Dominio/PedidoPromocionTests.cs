using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;

namespace RestSistem.UnitTests.Dominio;

/// <summary>
/// Cliente y promoción dentro del agregado Pedido, sin BD: RN-104 (una sola rebaja), RN-105 (congelada y recalculada),
/// RN-106 (cliente del pedido), RN-55 al aplicar y RN-85 (dividido no se toca).
/// </summary>
public sealed class PedidoPromocionTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 16);
    private static readonly DateTime Ahora = new(2026, 12, 16, 20, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Sede = Guid.NewGuid();

    private static Pedido ParaLlevar(params decimal[] platos)
    {
        var p = Pedido.Abrir(Sede, Hoy, 1, TipoPedido.ParaLlevar, null, Guid.NewGuid(), null, Guid.NewGuid());
        foreach (var precio in platos)
        {
            Plato(p, precio);
        }

        return p;
    }

    private static PedidoDetalle Plato(Pedido p, decimal precio) =>
        p.AgregarDetalle(Guid.NewGuid(), 1, precio, null, requiereCocina: false, Ahora);

    private static Promocion Promo(TipoDescuento tipo = TipoDescuento.Porcentaje, decimal valor = 10m,
        PublicoPromocion publico = PublicoPromocion.Todos) =>
        Promocion.Crear(PromocionTests.Datos(tipo, valor, publico: publico), [Sede]);

    // ---------- Aplicar y recalcular (RN-105) ----------

    [Fact]
    public void Aplicar_porcentaje_calcula_el_descuento_y_copia_la_promocion()
    {
        var p = ParaLlevar(50m, 30m);
        var promo = Promo(valor: 10m);

        p.AplicarPromocion(promo, null, Hoy);

        Assert.Equal(8m, p.Descuento);
        Assert.Equal(72m, p.Total());
        Assert.Equal(promo.Id, p.PromocionId);
        Assert.Equal(TipoDescuento.Porcentaje, p.PromocionTipo);
        Assert.Equal(10m, p.PromocionValor);
        Assert.Equal(PublicoPromocion.Todos, p.PromocionPublico);
    }

    [Fact]
    public void Porcentaje_se_recalcula_al_agregar_y_quitar_platos()
    {
        var p = ParaLlevar(50m);
        p.AplicarPromocion(Promo(valor: 10m), null, Hoy);

        var plato = Plato(p, 30m);
        Assert.Equal(8m, p.Descuento);

        p.CancelarDetalle(plato.Id, "Lo devolvió");
        Assert.Equal(5m, p.Descuento);
    }

    [Fact]
    public void Monto_fijo_con_tope_en_el_subtotal()
    {
        var p = ParaLlevar(8m);

        p.AplicarPromocion(Promo(TipoDescuento.MontoFijo, 10m), null, Hoy);
        Assert.Equal(8m, p.Descuento);
        Assert.Equal(0m, p.Total());

        Plato(p, 20m);
        Assert.Equal(10m, p.Descuento);
    }

    [Fact]
    public void Quitar_plato_con_monto_fijo_no_se_bloquea()
    {
        var p = ParaLlevar(30m);
        var plato = Plato(p, 20m);
        p.AplicarPromocion(Promo(TipoDescuento.MontoFijo, 40m), null, Hoy);

        p.CancelarDetalle(plato.Id, "Lo devolvió"); // con descuento manual de 40 sería 422 (RN-67)

        Assert.Equal(30m, p.Descuento);
        Assert.Equal(0m, p.Total());
    }

    [Fact]
    public void Editar_la_promocion_no_cambia_el_pedido()
    {
        var p = ParaLlevar(100m);
        var promo = Promo(valor: 10m);
        p.AplicarPromocion(promo, null, Hoy);

        promo.Actualizar(PromocionTests.Datos(valor: 50m, activa: false), [Sede]);
        Plato(p, 100m);

        Assert.Equal(10m, p.PromocionValor);
        Assert.Equal(20m, p.Descuento);
    }

    [Fact]
    public void Promocion_que_no_aplica_falla_sin_tocar_el_pedido()
    {
        var p = ParaLlevar(100m);
        p.AplicarDescuento(5m);
        var vencida = Promocion.Crear(PromocionTests.Datos(desde: Hoy.AddDays(-5), hasta: Hoy.AddDays(-1)), [Sede]);

        var ex = Assert.Throws<ReglaDominioException>(() => p.AplicarPromocion(vencida, null, Hoy));

        Assert.Contains("venció", ex.Message);
        Assert.Null(p.PromocionId);
        Assert.Equal(5m, p.Descuento);
    }

    // ---------- Una sola rebaja (RN-104) ----------

    [Fact]
    public void Promocion_reemplaza_el_descuento_manual()
    {
        var p = ParaLlevar(100m);
        p.AplicarDescuento(30m);

        p.AplicarPromocion(Promo(valor: 10m), null, Hoy);

        Assert.Equal(10m, p.Descuento);
    }

    [Fact]
    public void Descuento_manual_quita_la_promocion()
    {
        var p = ParaLlevar(100m);
        p.AplicarPromocion(Promo(valor: 10m), null, Hoy);

        p.AplicarDescuento(15m);

        Assert.Null(p.PromocionId);
        Assert.Null(p.PromocionTipo);
        Assert.Null(p.PromocionValor);
        Assert.Null(p.PromocionPublico);
        Assert.Equal(15m, p.Descuento);
    }

    [Fact]
    public void Quitar_promocion_deja_el_descuento_en_cero_y_sin_promocion_no_hace_nada()
    {
        var p = ParaLlevar(100m);
        p.QuitarPromocion();
        p.AplicarPromocion(Promo(valor: 10m), null, Hoy);

        p.QuitarPromocion();

        Assert.False(p.TienePromocion);
        Assert.Equal(0m, p.Descuento);
    }

    // ---------- Público y cliente (RN-55, RN-106) ----------

    [Fact]
    public void Promo_para_clientes_exige_cliente_en_el_pedido()
    {
        var p = ParaLlevar(100m);
        var promo = Promo(publico: PublicoPromocion.Clientes);

        Assert.Throws<ReglaDominioException>(() => p.AplicarPromocion(promo, null, Hoy));

        p.AsignarCliente(Guid.NewGuid(), TipoCliente.Cliente);
        p.AplicarPromocion(promo, TipoCliente.Cliente, Hoy);
        Assert.True(p.TienePromocion);
    }

    [Fact]
    public void Quitar_o_cambiar_cliente_que_no_calza_con_la_promo_falla()
    {
        var p = ParaLlevar(100m);
        var clienteId = Guid.NewGuid();
        p.AsignarCliente(clienteId, TipoCliente.Colaborador);
        p.AplicarPromocion(Promo(publico: PublicoPromocion.Colaboradores), TipoCliente.Colaborador, Hoy);

        Assert.Throws<ReglaDominioException>(() => p.AsignarCliente(null, null));
        Assert.Throws<ReglaDominioException>(() => p.AsignarCliente(Guid.NewGuid(), TipoCliente.Cliente));
        Assert.Equal(clienteId, p.ClienteId);

        p.AsignarCliente(Guid.NewGuid(), TipoCliente.Colaborador); // otro colaborador sí calza
    }

    [Fact]
    public void Con_promo_para_todos_el_cliente_se_cambia_libremente()
    {
        var p = ParaLlevar(100m);
        p.AplicarPromocion(Promo(), null, Hoy);

        p.AsignarCliente(Guid.NewGuid(), TipoCliente.Cliente);
        p.AsignarCliente(null, null);

        Assert.Null(p.ClienteId);
    }

    [Fact]
    public void Cliente_de_un_pedido_cerrado_no_cambia()
    {
        var p = ParaLlevar(100m);
        p.Cancelar("Se fue", Ahora);

        Assert.Throws<ReglaDominioException>(() => p.AsignarCliente(Guid.NewGuid(), TipoCliente.Cliente));
    }

    // ---------- Dividido (RN-85) ----------

    [Fact]
    public void Dividido_no_admite_aplicar_ni_quitar_promocion_pero_si_asignar_cliente()
    {
        var p = ParaLlevar(100m);
        p.AplicarPromocion(Promo(), null, Hoy);
        p.PedirCuenta();
        p.DividirEnPartesIguales(2, Ahora);

        Assert.Throws<ReglaDominioException>(() => p.AplicarPromocion(Promo(valor: 20m), null, Hoy));
        Assert.Throws<ReglaDominioException>(p.QuitarPromocion);

        p.AsignarCliente(Guid.NewGuid(), TipoCliente.Cliente);
        Assert.Equal(90m, p.Cuentas.Sum(c => c.Monto));
    }
}
