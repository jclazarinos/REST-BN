using Microsoft.Extensions.Options;

using RestSistem.Domain.Common;
using RestSistem.Domain.Entities;
using RestSistem.Infrastructure.Sunat;

namespace RestSistem.UnitTests.Dominio;

/// <summary>
/// El comprobante sin BD: RN-38 (IGV), RN-46 (factura con RUC), RN-48 (inmutable), RN-49 (nota de venta),
/// RN-50 (bitácora), RN-88 (boleta de S/ 700), RN-89 (series), RN-90 (pendiente y reenvío), RN-91 (líneas y descuento global).
/// </summary>
public sealed class ComprobanteTests
{
    private static readonly DateTime Ahora = new(2026, 12, 15, 22, 0, 0, DateTimeKind.Utc);
    private static readonly DatosCliente Dni = new(TipoDocumentoCliente.DNI, "45678912", "Ana Pérez", null);
    private static readonly DatosCliente Ruc = new(TipoDocumentoCliente.RUC, "20123456789", "Restaurantes SAC", "Av. Lima 1");

    private static Comprobante Emitir(TipoComprobante tipo, decimal total, DatosCliente? cliente = null, params LineaComprobante[] lineas) =>
        Comprobante.Emitir(Guid.NewGuid(), Guid.NewGuid(), tipo, tipo == TipoComprobante.Factura ? "F001" : "B001", 1,
            cliente ?? DatosCliente.Varios, lineas.Length > 0 ? lineas : [new LineaComprobante("Por consumo", 1, total)], total);

    private static ResultadoEnvio Respuesta(EstadoSunat? estado) =>
        new(estado, estado is null ? null : "0", "msg", "{}", estado is null ? null : "{}", "https://pdf", "hash");

    // ---------- Emisor (RN-127) ----------

    [Fact]
    public void Emitir_copia_el_emisor()
    {
        var c = Comprobante.Emitir(Guid.NewGuid(), Guid.NewGuid(), TipoComprobante.Boleta, "B001", 1, DatosCliente.Varios,
            [new LineaComprobante("Por consumo", 1, 50m)], 50m,
            new DatosEmisor(" 20131312955 ", "Restaurantes del Sur SAC", "  ", "Av. Arequipa 100, Lima"),
            new DatosEstablecimiento("Jr. Unión 200, Lima", "0001"));

        Assert.Equal("20131312955", c.EmisorRuc);
        Assert.Equal("Restaurantes del Sur SAC", c.EmisorRazonSocial);
        Assert.Null(c.EmisorNombreComercial); // en blanco = sin nombre comercial
        Assert.Equal("Av. Arequipa 100, Lima", c.EmisorDomicilioFiscal);
        Assert.Equal("Jr. Unión 200, Lima", c.EstablecimientoDireccion);
        Assert.Equal("0001", c.EstablecimientoCodigo);
    }

    [Fact]
    public void Sin_empresa_el_emisor_queda_vacio()
    {
        var c = Emitir(TipoComprobante.Boleta, 50m);

        Assert.Null(c.EmisorRuc);
        Assert.Null(c.EmisorRazonSocial);
        Assert.Null(c.EstablecimientoDireccion);
    }

    // ---------- IGV y líneas (RN-38, RN-91) ----------

    [Fact]
    public void Igv_de_118_es_18()
    {
        var c = Emitir(TipoComprobante.Boleta, 118m);
        Assert.Equal(100m, c.OpGravada);
        Assert.Equal(18m, c.Igv);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(33.33)]
    [InlineData(0.01)]
    [InlineData(699.99)]
    public void Igv_redondea_y_suma_el_total(decimal total)
    {
        var c = Emitir(TipoComprobante.NotaVenta, total);
        Assert.Equal(total, c.OpGravada + c.Igv);
        Assert.Equal(decimal.Round(total / 1.18m, 2, MidpointRounding.AwayFromZero), c.OpGravada);
    }

    [Fact]
    public void Lineas_con_descuento_global()
    {
        var c = Emitir(TipoComprobante.Boleta, 90m, null,
            new LineaComprobante("Lomo", 1, 70m), new LineaComprobante("Cerveza", 3, 10m)); // 100 − 10

        Assert.Equal(10m, c.Descuento);
        Assert.Equal(2, c.Detalles.Count);
        Assert.Equal(30m, c.Detalles.Single(d => d.Descripcion == "Cerveza").Total);
    }

    [Fact]
    public void Lineas_que_suman_menos_que_el_total_fallan()
    {
        Assert.Throws<ReglaDominioException>(() => Emitir(TipoComprobante.Boleta, 50m, null, new LineaComprobante("Lomo", 1, 40m)));
    }

    [Fact]
    public void Sin_lineas_falla()
    {
        Assert.Throws<ReglaDominioException>(() =>
            Comprobante.Emitir(Guid.NewGuid(), Guid.NewGuid(), TipoComprobante.Boleta, "B001", 1, DatosCliente.Varios, [], 10m));
    }

    // ---------- Cliente (RN-46, RN-88) ----------

    [Fact]
    public void Factura_exige_RUC_y_razon_social()
    {
        Assert.Throws<ReglaDominioException>(() => Emitir(TipoComprobante.Factura, 50m, Dni));
        Assert.Throws<ReglaDominioException>(() => Emitir(TipoComprobante.Factura, 50m, Ruc with { Nombre = null }));
        Assert.Equal("20123456789", Emitir(TipoComprobante.Factura, 50m, Ruc).ClienteNumDoc);
    }

    [Fact]
    public void Boleta_de_700_sin_documento_falla()
    {
        Assert.Throws<ReglaDominioException>(() => Emitir(TipoComprobante.Boleta, 700m));
        Assert.Throws<ReglaDominioException>(() => Emitir(TipoComprobante.Boleta, 800m, Dni with { Nombre = null }));
        Assert.Equal("Ana Pérez", Emitir(TipoComprobante.Boleta, 700m, Dni).ClienteNombre);
    }

    [Fact]
    public void Boleta_de_699_99_sin_documento_pasa_y_nota_de_venta_no_tiene_limite()
    {
        Assert.Equal(TipoDocumentoCliente.Ninguno, Emitir(TipoComprobante.Boleta, 699.99m).ClienteTipoDoc);
        Assert.Null(Emitir(TipoComprobante.NotaVenta, 5000m).ClienteNumDoc);
    }

    [Fact]
    public void Documento_sin_numero_falla()
    {
        Assert.Throws<ReglaDominioException>(() => Emitir(TipoComprobante.NotaVenta, 10m, Dni with { NumDoc = " " }));
    }

    // ---------- SUNAT (RN-49, RN-50, RN-90) ----------

    [Fact]
    public void Nota_de_venta_no_va_a_SUNAT()
    {
        var c = Emitir(TipoComprobante.NotaVenta, 10m);
        Assert.False(c.VaASunat);
        Assert.Null(c.EstadoSunat);
        Assert.Throws<ReglaDominioException>(() => c.RegistrarEnvio(OperacionSunat.Emision, "Beta", Respuesta(EstadoSunat.Aceptado), Ahora));
    }

    [Fact]
    public void Boleta_nace_pendiente_y_queda_aceptada()
    {
        var c = Emitir(TipoComprobante.Boleta, 10m);
        Assert.Equal(EstadoSunat.Pendiente, c.EstadoSunat);

        c.RegistrarEnvio(OperacionSunat.Emision, "Beta", Respuesta(EstadoSunat.Aceptado), Ahora);

        Assert.Equal(EstadoSunat.Aceptado, c.EstadoSunat);
        Assert.Equal("Beta", c.EntornoSunat);
        Assert.Equal("https://pdf", c.EnlacePdf);
        Assert.Equal(1, Assert.Single(c.Envios).Intento);
    }

    [Fact]
    public void Sin_respuesta_sigue_pendiente_y_se_reenvia_como_intento_2()
    {
        var c = Emitir(TipoComprobante.Boleta, 10m);
        c.RegistrarEnvio(OperacionSunat.Emision, "Beta", Respuesta(null), Ahora);
        Assert.Equal(EstadoSunat.Pendiente, c.EstadoSunat);

        c.RegistrarEnvio(OperacionSunat.Emision, "Beta", Respuesta(EstadoSunat.Aceptado), Ahora);
        Assert.Equal(EstadoSunat.Aceptado, c.EstadoSunat);
        Assert.Equal([1, 2], c.Envios.Select(e => (int)e.Intento));
    }

    [Fact]
    public void Aceptado_o_rechazado_no_se_reenvia()
    {
        var aceptada = Emitir(TipoComprobante.Boleta, 10m);
        aceptada.RegistrarEnvio(OperacionSunat.Emision, "Beta", Respuesta(EstadoSunat.Aceptado), Ahora);
        Assert.Throws<ReglaDominioException>(() => aceptada.ExigirEnvioPendiente());

        var rechazada = Emitir(TipoComprobante.Boleta, 10m);
        rechazada.RegistrarEnvio(OperacionSunat.Emision, "Beta", Respuesta(EstadoSunat.Rechazado), Ahora);
        var ex = Assert.Throws<ReglaDominioException>(() => rechazada.ExigirEnvioPendiente());
        Assert.Contains("anúlalo", ex.Message);
    }

    [Fact]
    public void Mensaje_largo_de_SUNAT_se_recorta()
    {
        var c = Emitir(TipoComprobante.Boleta, 10m);
        c.RegistrarEnvio(OperacionSunat.Emision, "Beta", Respuesta(EstadoSunat.Rechazado) with { Mensaje = new string('x', 900) }, Ahora);
        Assert.Equal(ComprobanteEnvio.MensajeMaxLength, c.Envios.Single().Mensaje!.Length);
    }

    // ---------- Anular (RN-48) ----------

    [Fact]
    public void Anular_y_comunicar_la_baja()
    {
        var c = Emitir(TipoComprobante.Boleta, 10m);
        c.RegistrarEnvio(OperacionSunat.Emision, "Beta", Respuesta(EstadoSunat.Aceptado), Ahora);

        Assert.Throws<ReglaDominioException>(() => c.RegistrarEnvio(OperacionSunat.Baja, "Beta", Respuesta(EstadoSunat.Aceptado), Ahora));
        c.Anular("  Error en el monto  ");
        c.RegistrarEnvio(OperacionSunat.Baja, "Beta", Respuesta(EstadoSunat.Aceptado), Ahora);

        Assert.Equal(EstadoComprobante.Anulado, c.Estado);
        Assert.Equal("Error en el monto", c.MotivoAnulacion);
        Assert.Equal(OperacionSunat.Baja, c.Envios.Last().Operacion);
        Assert.Equal(EstadoSunat.Aceptado, c.EstadoSunat); // la baja no cambia el estado de la emisión
    }

    [Fact]
    public void Anular_dos_veces_o_sin_motivo_falla_y_anulado_no_se_reenvia()
    {
        var c = Emitir(TipoComprobante.Boleta, 10m);
        Assert.Throws<ReglaDominioException>(() => c.Anular(" "));
        c.Anular("Duplicado");
        Assert.Throws<ReglaDominioException>(() => c.Anular("Otra vez"));
        Assert.Throws<ReglaDominioException>(() => c.ExigirEnvioPendiente());
    }

    // ---------- Baja pendiente (RN-140) ----------

    [Theory]
    [InlineData(null)]
    [InlineData(EstadoSunat.Rechazado)]
    public void La_baja_queda_pendiente_hasta_que_SUNAT_la_acepta(EstadoSunat? primeraRespuesta)
    {
        var c = Emitir(TipoComprobante.Boleta, 10m);
        c.RegistrarEnvio(OperacionSunat.Emision, "Beta", Respuesta(EstadoSunat.Aceptado), Ahora);
        Assert.False(c.BajaPendiente);

        c.Anular("Error");
        Assert.True(c.BajaPendiente); // aún no se comunicó
        c.RegistrarEnvio(OperacionSunat.Baja, "Beta", Respuesta(primeraRespuesta), Ahora);
        Assert.True(c.BajaPendiente);
        Assert.Equal(OperacionSunat.Baja, c.OperacionPorReintentar());

        c.RegistrarEnvio(OperacionSunat.Baja, "Beta", Respuesta(EstadoSunat.Aceptado), Ahora);
        Assert.False(c.BajaPendiente);
        Assert.Contains("ya aceptó la baja", Assert.Throws<ReglaDominioException>(() => c.OperacionPorReintentar()).Message);
        Assert.Throws<ReglaDominioException>(() => c.RegistrarEnvio(OperacionSunat.Baja, "Beta", Respuesta(EstadoSunat.Aceptado), Ahora));
    }

    [Theory]
    [InlineData(TipoComprobante.Boleta, null)]
    [InlineData(TipoComprobante.Boleta, EstadoSunat.Rechazado)]
    [InlineData(TipoComprobante.NotaVenta, null)]
    public void Sin_aceptacion_de_SUNAT_no_hay_baja_que_comunicar(TipoComprobante tipo, EstadoSunat? emision)
    {
        var c = Emitir(tipo, 10m);
        if (tipo != TipoComprobante.NotaVenta)
        {
            c.RegistrarEnvio(OperacionSunat.Emision, "Beta", Respuesta(emision), Ahora);
        }

        c.Anular("Error");

        Assert.False(c.BajaPendiente);
        Assert.Throws<ReglaDominioException>(() => c.OperacionPorReintentar());
        Assert.Throws<ReglaDominioException>(() => c.RegistrarEnvio(OperacionSunat.Baja, "Beta", Respuesta(EstadoSunat.Aceptado), Ahora));
    }

    // ---------- Series (RN-89) ----------

    [Theory]
    [InlineData(TipoComprobante.Boleta, "b001", "B001")]
    [InlineData(TipoComprobante.Factura, " F002 ", "F002")]
    [InlineData(TipoComprobante.NotaVenta, "NV01", "NV01")]
    public void Serie_valida_se_normaliza(TipoComprobante tipo, string serie, string esperada)
    {
        Assert.Equal(esperada, SerieComprobante.Crear(Guid.NewGuid(), tipo, serie, 0).Serie);
    }

    [Theory]
    [InlineData(TipoComprobante.Boleta, "F001")]
    [InlineData(TipoComprobante.Factura, "B001")]
    [InlineData(TipoComprobante.Boleta, "B01")]
    [InlineData(TipoComprobante.NotaVenta, "NV-1")]
    public void Serie_invalida_falla(TipoComprobante tipo, string serie)
    {
        Assert.Throws<ReglaDominioException>(() => SerieComprobante.Crear(Guid.NewGuid(), tipo, serie, 0));
    }

    [Fact]
    public void Correlativo_inicial_negativo_falla()
    {
        Assert.Throws<ReglaDominioException>(() => SerieComprobante.Crear(Guid.NewGuid(), TipoComprobante.Boleta, "B001", -1));
    }

    // ---------- FacturacionFalsa ----------

    [Fact]
    public async Task Facturacion_falsa_acepta_y_arma_la_bitacora()
    {
        var sunat = new FacturacionFalsa(Options.Create(new SunatOptions { Entorno = "Beta" }));
        var c = Emitir(TipoComprobante.Boleta, 10m);

        var resultado = await sunat.EmitirAsync(c, CancellationToken.None);

        Assert.Equal("Beta", sunat.Entorno);
        Assert.Equal(EstadoSunat.Aceptado, resultado.Estado);
        Assert.Contains("B001-1", resultado.Solicitud);
        Assert.Contains("B001-1", resultado.EnlacePdf);
        Assert.False(string.IsNullOrEmpty(resultado.Hash));
    }
}
