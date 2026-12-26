using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;

namespace RestSistem.UnitTests.Dominio;

/// <summary>RN-155 (cada cambio devuelve su movimiento), RN-157 (negativo solo por venta) y RN-158 (costo promedio).</summary>
public sealed class InsumoLocalTests
{
    private static readonly Guid Usuario = Guid.NewGuid();

    private static InsumoLocal Con(decimal stock, decimal costoTotal)
    {
        var e = new InsumoLocal(Guid.NewGuid(), Guid.NewGuid());
        e.Comprar(stock, costoTotal, "Compra", Usuario);
        return e;
    }

    /// <summary>RN-161: al costo con que se vendió y sin el tope de Mermar, aunque el stock esté en negativo.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, -200)]
    public void Anular_una_venta_la_deshace_o_la_pasa_a_merma(bool preparado, int stockFinal)
    {
        var e = new InsumoLocal(Guid.NewGuid(), Guid.NewGuid());
        var plato = Guid.NewGuid();
        e.Vender(200, "Pedido #1", Usuario, plato);

        var movimientos = e.AnularVenta(200, 0.03m, preparado, "Pedido #1 anulado", Usuario, plato);

        Assert.Equal(stockFinal, e.Stock);
        Assert.Equal(preparado ? [TipoMovimiento.Anulacion, TipoMovimiento.Merma] : [TipoMovimiento.Anulacion], movimientos.Select(m => m.Tipo));
        Assert.All(movimientos, m => Assert.Equal((plato, 0.03m), (m.PedidoDetalleId!.Value, m.CostoUnitario)));
    }

    [Fact]
    public void Comprar_sube_el_stock_y_deja_su_movimiento()
    {
        var e = new InsumoLocal(Guid.NewGuid(), Guid.NewGuid());

        var m = e.Comprar(2000, 70, " Mercado ", Usuario);

        Assert.Equal((2000m, 0.035m), (e.Stock, e.Costo));
        Assert.Equal((TipoMovimiento.Compra, 2000m, 2000m, 0.035m), (m.Tipo, m.Cantidad, m.StockResultante, m.CostoUnitario));
        Assert.Equal((e.InsumoId, e.LocalId, Usuario, "Mercado"), (m.InsumoId, m.LocalId, m.UsuarioId, m.Motivo));
    }

    [Fact]
    public void Promedia_el_costo()
    {
        var e = Con(10, 20); // a 2.00

        e.Comprar(30, 120, "Compra", Usuario); // a 4.00

        Assert.Equal(3.5m, e.Costo); // (10×2 + 30×4) / 40
    }

    [Theory]
    [InlineData(10)] // queda en 0
    [InlineData(15)] // queda en -5
    public void Sin_stock_vale_el_de_la_compra(int vendido)
    {
        var e = Con(10, 20);
        e.Vender(vendido, "Pedido", Usuario);

        e.Comprar(20, 100, "Compra", Usuario);

        Assert.Equal(5m, e.Costo);
        Assert.Equal(30m - vendido, e.Stock);
    }

    [Fact]
    public void Vender_puede_dejar_negativo_y_mermar_no()
    {
        var e = Con(1, 2);

        Assert.Throws<ReglaDominioException>(() => e.Mermar(1.5m, "Se cayó", Usuario));
        Assert.Equal(1m, e.Stock); // no tocó nada
        var m = e.Vender(1.5m, "Pedido", Usuario);

        Assert.Equal((-1.5m, -0.5m, -0.5m), (m.Cantidad, m.StockResultante, e.Stock));
    }

    [Fact]
    public void Contar_ajusta_la_diferencia_y_si_coincide_no_registra()
    {
        var e = Con(10, 20);

        Assert.Null(e.Contar(10, "Conteo", Usuario));
        var m = e.Contar(7.5m, "Conteo", Usuario)!;

        Assert.Equal((TipoMovimiento.Ajuste, -2.5m, 7.5m), (m.Tipo, m.Cantidad, e.Stock));
        Assert.Equal(2m, e.Costo);
    }

    [Fact]
    public void Exige_cantidad_positiva_y_motivo()
    {
        var e = Con(10, 20);
        Assert.Throws<ReglaDominioException>(() => e.Comprar(0, 1, "x", Usuario));
        Assert.Throws<ReglaDominioException>(() => e.Vender(-1, "x", Usuario));
        Assert.Throws<ReglaDominioException>(() => e.Mermar(1, " ", Usuario));
        Assert.Throws<ReglaDominioException>(() => e.Configurar(-1, null));
        Assert.Equal(10m, e.Stock);
    }

    [Fact]
    public void Configurar_sin_costo_conserva_el_promedio()
    {
        var e = Con(10, 20);
        e.Configurar(5, null);
        Assert.Equal((5m, 2m), (e.StockMinimo, e.Costo));
        e.Configurar(5, 3);
        Assert.Equal(3m, e.Costo);
    }
}
