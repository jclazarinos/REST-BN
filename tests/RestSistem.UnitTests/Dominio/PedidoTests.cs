using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;

namespace RestSistem.UnitTests.Dominio;

/// <summary>
/// El ciclo del pedido sin BD: RN-27 (salón con mesa), RN-29 (solo Abierto), RN-31 (total), RN-66 (sin cocina nace Listo),
/// RN-67 (tope del descuento), RN-68 (cuenta con platos), RN-69 (cancelar), RN-71 (estado del plato),
/// RN-33 (ciclo de cocina: solo avanza; entregar exige Listo).
/// </summary>
public sealed class PedidoTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 14);
    private static readonly DateTime Ahora = new(2026, 12, 14, 20, 0, 0, DateTimeKind.Utc);

    private static Pedido Salon() =>
        Pedido.Abrir(Guid.NewGuid(), Hoy, 1, TipoPedido.Salon, Guid.NewGuid(), Guid.NewGuid(), null, Guid.NewGuid());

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
            Pedido.Abrir(Guid.NewGuid(), Hoy, 1, TipoPedido.Salon, null, Guid.NewGuid(), null, Guid.NewGuid()));
    }

    [Fact]
    public void Para_llevar_con_mesa_falla()
    {
        Assert.Throws<ReglaDominioException>(() =>
            Pedido.Abrir(Guid.NewGuid(), Hoy, 1, TipoPedido.ParaLlevar, Guid.NewGuid(), Guid.NewGuid(), null, Guid.NewGuid()));
    }

    [Fact]
    public void Sin_caja_de_referencia_no_se_abre()
    {
        // RN-152 y RN-153
        Assert.Throws<ReglaDominioException>(() =>
            Pedido.Abrir(Guid.NewGuid(), Hoy, 1, TipoPedido.ParaLlevar, null, Guid.NewGuid(), null, Guid.Empty));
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

    // ---------- Cocina (RN-33) ----------

    private static readonly DateTime Despues = Ahora.AddMinutes(12);

    [Fact]
    public void Cocina_avanza_Pendiente_EnPreparacion_Listo_y_registra_los_tiempos()
    {
        var p = Salon();
        var plato = Plato(p);

        p.CambiarEstadoPlato(plato.Id, EstadoCocina.EnPreparacion, Ahora);
        Assert.Equal(EstadoCocina.EnPreparacion, plato.EstadoCocina);
        Assert.Equal(Ahora, plato.IniciadoEn);

        p.CambiarEstadoPlato(plato.Id, EstadoCocina.Listo, Despues);
        Assert.Equal(EstadoCocina.Listo, plato.EstadoCocina);
        Assert.Equal(Despues, plato.ListoEn);
    }

    [Fact]
    public void Pendiente_puede_saltar_a_Listo()
    {
        var p = Salon();
        var plato = Plato(p);

        p.CambiarEstadoPlato(plato.Id, EstadoCocina.Listo, Ahora);

        Assert.Equal(EstadoCocina.Listo, plato.EstadoCocina);
        Assert.Null(plato.IniciadoEn); // nunca estuvo en preparación: no se inventa la hora
    }

    [Fact]
    public void No_retrocede_ni_repite_estado()
    {
        var p = Salon();
        var plato = Plato(p);
        p.CambiarEstadoPlato(plato.Id, EstadoCocina.Listo, Ahora);

        var retroceso = Assert.Throws<ReglaDominioException>(() => p.CambiarEstadoPlato(plato.Id, EstadoCocina.EnPreparacion, Despues));
        var repetido = Assert.Throws<ReglaDominioException>(() => p.CambiarEstadoPlato(plato.Id, EstadoCocina.Listo, Despues));

        Assert.Contains("solo avanza", retroceso.Message);
        Assert.Contains("ya está Listo", repetido.Message);
        Assert.Equal(Ahora, plato.ListoEn); // nada cambió
    }

    [Theory]
    [InlineData(EstadoCocina.Pendiente)]
    [InlineData(EstadoCocina.Entregado)]
    [InlineData(EstadoCocina.Cancelado)]
    public void La_cocina_solo_marca_EnPreparacion_o_Listo(EstadoCocina destino)
    {
        var p = Salon();
        var plato = Plato(p);

        Assert.Throws<ReglaDominioException>(() => p.CambiarEstadoPlato(plato.Id, destino, Ahora));
        Assert.Equal(EstadoCocina.Pendiente, plato.EstadoCocina);
    }

    [Fact]
    public void Cancelado_y_Entregado_son_finales()
    {
        var p = Salon();
        var cancelado = Plato(p);
        var entregado = Plato(p, requiereCocina: false); // nace Listo
        p.CancelarDetalle(cancelado.Id, motivo: null);
        p.EntregarPlato(entregado.Id, Ahora);

        Assert.Throws<ReglaDominioException>(() => p.CambiarEstadoPlato(cancelado.Id, EstadoCocina.EnPreparacion, Despues));
        Assert.Throws<ReglaDominioException>(() => p.EntregarPlato(cancelado.Id, Despues));
        Assert.Throws<ReglaDominioException>(() => p.EntregarPlato(entregado.Id, Despues));
    }

    [Fact]
    public void Entregar_exige_Listo_y_registra_la_hora()
    {
        var p = Salon();
        var plato = Plato(p);

        var error = Assert.Throws<ReglaDominioException>(() => p.EntregarPlato(plato.Id, Ahora));
        p.CambiarEstadoPlato(plato.Id, EstadoCocina.Listo, Ahora);
        p.EntregarPlato(plato.Id, Despues);

        Assert.Contains("Pendiente", error.Message);
        Assert.Equal(EstadoCocina.Entregado, plato.EstadoCocina);
        Assert.Equal(Despues, plato.EntregadoEn);
    }

    [Fact]
    public void La_cocina_sigue_aunque_el_pedido_haya_pedido_la_cuenta()
    {
        // Un Para llevar se cobra antes de que salga la comida: el estado del pedido no frena la cocina.
        var p = Salon();
        var plato = Plato(p);
        p.PedirCuenta();

        p.CambiarEstadoPlato(plato.Id, EstadoCocina.Listo, Ahora);
        p.EntregarPlato(plato.Id, Despues);

        Assert.Equal(EstadoCocina.Entregado, plato.EstadoCocina);
    }

    [Fact]
    public void Avanzar_plato_de_otro_pedido_falla()
    {
        var p = Salon();
        var deOtro = Plato(Salon());

        Assert.Throws<ReglaDominioException>(() => p.CambiarEstadoPlato(deOtro.Id, EstadoCocina.Listo, Ahora));
    }

    // ---------- CU-60: reabrir (RN-123) ----------

    [Fact]
    public void Reabrir_por_cobrar_vuelve_a_abierto_y_admite_platos()
    {
        var p = Salon();
        Plato(p);
        p.PedirCuenta();

        p.Reabrir();

        Assert.Equal(EstadoPedido.Abierto, p.Estado);
        Plato(p); // RN-29: vuelve a admitir platos
        Assert.Equal(2, p.Detalles.Count);
    }

    [Fact]
    public void Reabrir_abierto_o_pagado_falla()
    {
        var abierto = Salon();
        Plato(abierto);

        var pagado = Salon();
        Plato(pagado);
        pagado.PedirCuenta();
        pagado.RegistrarPago(null, MetodoPago.Efectivo, pagado.Total(), null, Guid.NewGuid(), Ahora);

        Assert.Throws<ReglaDominioException>(abierto.Reabrir);
        Assert.Equal(EstadoPedido.Pagado, pagado.Estado);
        Assert.Throws<ReglaDominioException>(pagado.Reabrir);
    }

    [Fact]
    public void Reabrir_con_cuentas_falla()
    {
        // RN-123: dividido (aunque sin pagos) no se reabre: hay que deshacer la división.
        var p = Salon();
        Plato(p);
        p.PedirCuenta();
        p.DividirUnica(Ahora);

        var error = Assert.Throws<ReglaDominioException>(p.Reabrir);
        Assert.Contains("deshaz la división", error.Message);
        Assert.Equal(EstadoPedido.PorCobrar, p.Estado);
    }

    /// <summary>Las acciones que congela una cuenta (RN-85, RN-123): comparten el motivo del rechazo.</summary>
    public static TheoryData<string, Action<Pedido>> AccionesCongeladas => new()
    {
        { "reabrir el pedido", p => p.Reabrir() },
        { "quitar platos", p => p.CancelarDetalle(p.Detalles.First().Id, "Error") },
        { "cambiar el descuento", p => p.AplicarDescuento(1m) },
    };

    [Theory]
    [MemberData(nameof(AccionesCongeladas))]
    public void Con_pagos_el_motivo_no_pide_deshacer_la_division(string accion, Action<Pedido> actuar)
    {
        // Sin dividir, el primer pago crea la cuenta única (RN-39): no hay división que deshacer.
        var p = Salon();
        Plato(p);
        p.PedirCuenta();
        p.RegistrarPago(null, MetodoPago.Efectivo, 1m, null, Guid.NewGuid(), Ahora);

        var error = Assert.Throws<ReglaDominioException>(() => actuar(p));

        Assert.Equal($"El pedido ya tiene pagos: no se puede {accion}.", error.Message);
        Assert.Equal(EstadoPedido.PorCobrar, p.Estado);
    }

    [Theory]
    [MemberData(nameof(AccionesCongeladas))]
    public void Con_pagos_anulados_el_motivo_lo_dice(string accion, Action<Pedido> actuar)
    {
        var p = Salon();
        Plato(p);
        p.PedirCuenta();
        var pago = p.RegistrarPago(null, MetodoPago.Efectivo, 1m, null, Guid.NewGuid(), Ahora);
        p.AnularPago(pago.Id, Guid.NewGuid(), "Error", turnoDelPagoAbierto: true, cuentaConComprobanteVigente: false, Ahora);

        var error = Assert.Throws<ReglaDominioException>(() => actuar(p));

        Assert.StartsWith($"El pedido tiene pagos anulados: ya no se puede {accion}", error.Message);
    }

    // ---------- CU-61: cambiar de mesa ----------

    [Fact]
    public void Cambiar_mesa_lleva_el_pedido_a_la_nueva_y_la_misma_no_cambia_nada()
    {
        var p = Salon();
        Plato(p);
        p.PedirCuenta(); // también con la cuenta pedida
        var nueva = Guid.NewGuid();

        Assert.True(p.CambiarMesa(nueva));
        Assert.Equal(nueva, p.MesaId);
        Assert.False(p.CambiarMesa(nueva));
    }

    [Fact]
    public void Cambiar_mesa_de_para_llevar_falla()
    {
        var p = Pedido.Abrir(Guid.NewGuid(), Hoy, 1, TipoPedido.ParaLlevar, null, Guid.NewGuid(), null, Guid.NewGuid());

        Assert.Throws<ReglaDominioException>(() => p.CambiarMesa(Guid.NewGuid()));
        Assert.Null(p.MesaId);
    }

    [Fact]
    public void Cambiar_mesa_de_pedido_pagado_o_cancelado_falla()
    {
        var pagado = Salon();
        Plato(pagado);
        pagado.PedirCuenta();
        pagado.RegistrarPago(null, MetodoPago.Efectivo, pagado.Total(), null, Guid.NewGuid(), Ahora);
        var cancelado = Salon();
        cancelado.Cancelar("Se fueron", Ahora);

        // También a su misma mesa: primero manda el estado.
        Assert.Throws<ReglaDominioException>(() => pagado.CambiarMesa(pagado.MesaId!.Value));
        Assert.Throws<ReglaDominioException>(() => cancelado.CambiarMesa(Guid.NewGuid()));
    }
}
