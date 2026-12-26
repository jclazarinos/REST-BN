using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;

namespace RestSistem.UnitTests.Dominio;

/// <summary>RN-74 (ciclo de la entrega, solo hacia adelante), RN-78 (fallo con motivo) y RN-79 (costo no negativo), sin BD.</summary>
public sealed class EntregaTests
{
    private static readonly DateOnly Hoy = new(2026, 12, 15);
    private static readonly DateTime Ahora = new(2026, 12, 15, 20, 0, 0, DateTimeKind.Utc);

    private static readonly DatosEntrega Datos = new("Av. Arequipa 123", "Puerta verde", "Ana Pérez", "987654321");

    /// <summary>Un delivery con un plato ya Listo: listo para despachar.</summary>
    private static Pedido DeliveryListo(string? proveedor = null, decimal? costo = null)
    {
        var p = Pedido.AbrirDelivery(Guid.NewGuid(), Hoy, 1, Guid.NewGuid(), null, Datos, proveedor, costo, Guid.NewGuid());
        p.AgregarDetalle(Guid.NewGuid(), 1, 25m, null, requiereCocina: false, Ahora);
        return p;
    }

    [Fact]
    public void Entrega_nueva_esta_Pendiente_con_InDrive_por_defecto()
    {
        var entrega = DeliveryListo().Entrega!;
        Assert.Equal(EstadoEntrega.Pendiente, entrega.Estado);
        Assert.Equal(Entrega.ProveedorPorDefecto, entrega.Proveedor);
        Assert.Equal("Av. Arequipa 123", entrega.Direccion);
        Assert.Null(entrega.DespachadoEn);
    }

    [Fact]
    public void Entrega_avanza_Pendiente_EnCamino_Entregado()
    {
        var p = DeliveryListo();

        p.Despachar("Rappi", 8.50m, Ahora);
        Assert.Equal(EstadoEntrega.EnCamino, p.Entrega!.Estado);
        Assert.Equal(Ahora, p.Entrega.DespachadoEn);
        Assert.Equal("Rappi", p.Entrega.Proveedor);
        Assert.Equal(8.50m, p.Entrega.CostoEnvio);

        var despues = Ahora.AddMinutes(25);
        p.ConfirmarEntrega(despues);
        Assert.Equal(EstadoEntrega.Entregado, p.Entrega.Estado);
        Assert.Equal(despues, p.Entrega.EntregadoEn);
    }

    [Fact]
    public void Despachar_sin_proveedor_ni_costo_conserva_los_que_tenia()
    {
        var p = DeliveryListo("InDrive", 5m);
        p.Despachar(null, null, Ahora);
        Assert.Equal("InDrive", p.Entrega!.Proveedor);
        Assert.Equal(5m, p.Entrega.CostoEnvio);
    }

    [Fact]
    public void Registrar_fallo_guarda_el_motivo()
    {
        var p = DeliveryListo();
        p.Despachar(null, null, Ahora);
        p.RegistrarFallo("  Cliente no contesta  ");
        Assert.Equal(EstadoEntrega.Fallido, p.Entrega!.Estado);
        Assert.Equal("Cliente no contesta", p.Entrega.MotivoFallo);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Fallo_sin_motivo_falla(string motivo)
    {
        var p = DeliveryListo();
        p.Despachar(null, null, Ahora);
        Assert.Throws<ReglaDominioException>(() => p.RegistrarFallo(motivo));
        Assert.Equal(EstadoEntrega.EnCamino, p.Entrega!.Estado);
    }

    [Fact]
    public void No_se_confirma_ni_falla_una_entrega_pendiente()
    {
        var p = DeliveryListo();
        Assert.Throws<ReglaDominioException>(() => p.ConfirmarEntrega(Ahora));
        Assert.Throws<ReglaDominioException>(() => p.RegistrarFallo("x"));
    }

    [Fact]
    public void No_retrocede_y_los_finales_no_cambian()
    {
        var entregado = DeliveryListo();
        entregado.Despachar(null, null, Ahora);
        entregado.ConfirmarEntrega(Ahora);
        Assert.Throws<ReglaDominioException>(() => entregado.Despachar(null, null, Ahora));
        Assert.Throws<ReglaDominioException>(() => entregado.ConfirmarEntrega(Ahora));
        Assert.Throws<ReglaDominioException>(() => entregado.RegistrarFallo("x"));

        var fallido = DeliveryListo();
        fallido.Despachar(null, null, Ahora);
        fallido.RegistrarFallo("Dirección errada");
        Assert.Throws<ReglaDominioException>(() => fallido.ConfirmarEntrega(Ahora));
        Assert.Throws<ReglaDominioException>(() => fallido.Despachar(null, null, Ahora));
    }

    [Fact]
    public void Corregir_datos_solo_mientras_esta_pendiente()
    {
        var p = DeliveryListo();
        p.CorregirEntrega(new DatosEntrega("Jr. Lampa 456", null, "Ana Pérez", "912345678"));
        Assert.Equal("Jr. Lampa 456", p.Entrega!.Direccion);
        Assert.Null(p.Entrega.Referencia);

        p.Despachar(null, null, Ahora);
        Assert.Throws<ReglaDominioException>(() => p.CorregirEntrega(Datos));
    }

    [Fact]
    public void Datos_de_contacto_vacios_fallan()
    {
        Assert.Throws<ReglaDominioException>(() =>
            Pedido.AbrirDelivery(Guid.NewGuid(), Hoy, 1, Guid.NewGuid(), null, Datos with { Direccion = " " }, null, null, Guid.NewGuid()));
    }

    [Fact]
    public void Costo_de_envio_negativo_falla()
    {
        Assert.Throws<ReglaDominioException>(() => DeliveryListo(costo: -1m));
        Assert.Throws<ReglaDominioException>(() => DeliveryListo().Despachar(null, -0.5m, Ahora));
    }
}
