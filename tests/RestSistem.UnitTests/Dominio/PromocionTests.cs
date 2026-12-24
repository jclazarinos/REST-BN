using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;

namespace RestSistem.UnitTests.Dominio;

/// <summary>RN-103 (datos), RN-55 (cuándo aplica) y RN-105 (cálculo del descuento), sin BD.</summary>
public sealed class PromocionTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 16);
    private static readonly Guid Sede = Guid.NewGuid();

    internal static DatosPromocion Datos(
        TipoDescuento tipo = TipoDescuento.Porcentaje,
        decimal valor = 10m,
        DateOnly? desde = null,
        DateOnly? hasta = null,
        PublicoPromocion publico = PublicoPromocion.Todos,
        bool activa = true,
        string nombre = "Diciembre 10%") =>
        new(nombre, null, tipo, valor, desde ?? Hoy.AddDays(-1), hasta, publico, activa);

    private static Promocion Crear(DatosPromocion? datos = null, params Guid[] sedes) =>
        Promocion.Crear(datos ?? Datos(), sedes.Length == 0 ? [Sede] : sedes);

    // ---------- Datos (RN-103) ----------

    [Fact]
    public void Crear_limpia_y_guarda_sus_sedes_sin_repetir()
    {
        var otra = Guid.NewGuid();
        var promo = Promocion.Crear(Datos(nombre: "  Navidad  "), [Sede, otra, Sede]);

        Assert.Equal("Navidad", promo.Nombre);
        Assert.Equal([Sede, otra], promo.Locales.Select(l => l.LocalId));
        Assert.All(promo.Locales, l => Assert.Equal(promo.Id, l.PromocionId));
    }

    [Theory]
    [InlineData(TipoDescuento.Porcentaje, 0)]
    [InlineData(TipoDescuento.Porcentaje, 100.01)]
    [InlineData(TipoDescuento.MontoFijo, -5)]
    [InlineData(TipoDescuento.MontoFijo, 10.555)]
    public void Valor_invalido_falla(TipoDescuento tipo, double valor)
    {
        Assert.Throws<ReglaDominioException>(() => Crear(Datos(tipo, (decimal)valor)));
    }

    [Fact]
    public void Porcentaje_100_y_monto_mayor_a_100_son_validos()
    {
        Crear(Datos(TipoDescuento.Porcentaje, 100m));
        Crear(Datos(TipoDescuento.MontoFijo, 250m));
    }

    [Fact]
    public void Fin_antes_del_inicio_falla()
    {
        Assert.Throws<ReglaDominioException>(() => Crear(Datos(desde: Hoy, hasta: Hoy.AddDays(-1))));
    }

    [Fact]
    public void Sin_sedes_falla()
    {
        Assert.Throws<ReglaDominioException>(() => Promocion.Crear(Datos(), []));
    }

    [Fact]
    public void Actualizar_reemplaza_las_sedes_y_conserva_las_que_siguen()
    {
        var otra = Guid.NewGuid();
        var nueva = Guid.NewGuid();
        var promo = Crear(null, Sede, otra);
        var queSigue = promo.Locales.Single(l => l.LocalId == Sede);

        promo.Actualizar(Datos(valor: 15m), [Sede, nueva]);

        Assert.Equal(15m, promo.Valor);
        Assert.Equal(new[] { Sede, nueva }.Order(), promo.Locales.Select(l => l.LocalId).Order());
        Assert.Same(queSigue, promo.Locales.Single(l => l.LocalId == Sede));
    }

    // ---------- Situación (RN-141) ----------

    [Theory]
    [InlineData(true, 0, 0, SituacionPromocion.Vigente)]       // el primer y el último día cuentan
    [InlineData(true, -5, null, SituacionPromocion.Vigente)]   // sin fin no vence
    [InlineData(true, 1, null, SituacionPromocion.Programada)]
    [InlineData(true, -5, -1, SituacionPromocion.Vencida)]
    [InlineData(false, -5, -1, SituacionPromocion.Inactiva)]   // apagada gana a vencida
    [InlineData(false, 1, 5, SituacionPromocion.Inactiva)]     // y a programada
    [InlineData(false, 0, null, SituacionPromocion.Inactiva)]
    public void Situacion_segun_el_dia_de_Lima(bool activa, int desde, int? hasta, SituacionPromocion esperada)
    {
        DateOnly? fin = hasta is { } dias ? Hoy.AddDays(dias) : null;

        Assert.Equal(esperada, Promocion.Situacion(activa, Hoy.AddDays(desde), fin, Hoy));
    }

    // ---------- Cuándo aplica (RN-55) ----------

    [Fact]
    public void Vigente_aplica_incluidos_el_primer_y_el_ultimo_dia()
    {
        var promo = Crear(Datos(desde: Hoy, hasta: Hoy));

        Assert.Null(promo.MotivoNoAplicable(Sede, Hoy, null));
    }

    [Fact]
    public void Sin_fecha_de_fin_aplica_siempre_desde_el_inicio()
    {
        var promo = Crear(Datos(desde: Hoy.AddYears(-1), hasta: null));

        Assert.Null(promo.MotivoNoAplicable(Sede, Hoy.AddYears(5), null));
    }

    [Fact]
    public void Antes_de_empezar_vencida_inactiva_u_otra_sede_no_aplica()
    {
        Assert.Contains("empieza", Crear(Datos(desde: Hoy.AddDays(1))).MotivoNoAplicable(Sede, Hoy, null));
        Assert.Contains("venció", Crear(Datos(desde: Hoy.AddDays(-10), hasta: Hoy.AddDays(-1))).MotivoNoAplicable(Sede, Hoy, null));
        Assert.Contains("desactivada", Crear(Datos(activa: false)).MotivoNoAplicable(Sede, Hoy, null));
        Assert.Contains("sede", Crear().MotivoNoAplicable(Guid.NewGuid(), Hoy, null));
    }

    [Theory]
    [InlineData(PublicoPromocion.Todos, null, true)]
    [InlineData(PublicoPromocion.Todos, TipoCliente.Cliente, true)]
    [InlineData(PublicoPromocion.Clientes, null, false)]
    [InlineData(PublicoPromocion.Clientes, TipoCliente.Cliente, true)]
    [InlineData(PublicoPromocion.Clientes, TipoCliente.Colaborador, true)]
    [InlineData(PublicoPromocion.Colaboradores, null, false)]
    [InlineData(PublicoPromocion.Colaboradores, TipoCliente.Cliente, false)]
    [InlineData(PublicoPromocion.Colaboradores, TipoCliente.Colaborador, true)]
    public void Publico_segun_el_cliente_del_pedido(PublicoPromocion publico, TipoCliente? cliente, bool aplica)
    {
        var promo = Crear(Datos(publico: publico));

        Assert.Equal(aplica, promo.MotivoNoAplicable(Sede, Hoy, cliente) is null);
    }

    // ---------- Cálculo (RN-105) ----------

    [Theory]
    [InlineData(TipoDescuento.Porcentaje, 10, 85.50, 8.55)]
    [InlineData(TipoDescuento.Porcentaje, 15, 33.30, 5.00)]   // 4.995 → 5.00 (mitad hacia arriba)
    [InlineData(TipoDescuento.Porcentaje, 100, 42.00, 42.00)]
    [InlineData(TipoDescuento.MontoFijo, 10, 85.50, 10.00)]
    [InlineData(TipoDescuento.MontoFijo, 10, 7.50, 7.50)]     // tope en el subtotal
    [InlineData(TipoDescuento.MontoFijo, 10, 0, 0)]
    public void Calcular(TipoDescuento tipo, double valor, double subtotal, double esperado)
    {
        Assert.Equal((decimal)esperado, Promocion.Calcular(tipo, (decimal)valor, (decimal)subtotal));
    }
}
