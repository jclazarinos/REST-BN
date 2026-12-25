using System.Net;
using System.Net.Http.Json;
using System.Text;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Caja;
using RestSistem.Application.Categorias;
using RestSistem.Application.Common.Models;
using RestSistem.Application.Comprobantes;
using RestSistem.Application.Pedidos;
using RestSistem.Application.Productos;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// CU-48 Series · CU-33 Emitir · CU-36/37 SUNAT y reenviar · CU-34 Anular · CU-49 Ver
/// · RN-38, RN-45 a RN-50, RN-87 a RN-91. Cada test usa un local NUEVO (y su propia programación de SUNAT).
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class ComprobantesTests(ApiFactory api)
{
    private const string Ruta = "/api/comprobantes";

    /// <summary>Las series son únicas en toda la BD (que comparten los tests): un contador las mantiene distintas.</summary>
    private static int _ultimaSerie;

    private static string NuevaSerie(char prefijo) => $"{prefijo}{Interlocked.Increment(ref _ultimaSerie):D3}";

    /// <summary>Un local con lomo (60) y gaseosa (5), sin cocina; sus series NV, B y F; cajero con turno abierto, mesero y administrador.</summary>
    private sealed record Escenario(
        Guid LocalId, HttpClient SuperAdmin, HttpClient Cajero, HttpClient Mesero, HttpClient Admin, Guid Lomo, Guid Gaseosa,
        string SerieBoleta, string SerieFactura);

    private async Task<HttpClient> PersonalDeAsync(string rol, Guid localId) =>
        await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync(rol, localId), ApiFactory.PasswordPersonal);

    private async Task<Escenario> PrepararAsync(bool conSeries = true)
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync();

        var categoria = (await (await superAdmin.PostAsJsonAsync("/api/categorias", new { nombre = Json.Unico("Comprobantes") }))
            .Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones))!;
        var lomo = await PublicarAsync(superAdmin, categoria.Id, localId, "Lomo", 60m);
        var gaseosa = await PublicarAsync(superAdmin, categoria.Id, localId, "Gaseosa", 5m);

        var (boleta, factura) = (NuevaSerie('B'), NuevaSerie('F'));
        if (conSeries)
        {
            await CrearSerieOkAsync(superAdmin, localId, "NotaVenta", NuevaSerie('N'));
            await CrearSerieOkAsync(superAdmin, localId, "Boleta", boleta);
            await CrearSerieOkAsync(superAdmin, localId, "Factura", factura);
        }

        var cajero = await PersonalDeAsync("Cajero", localId);
        (await cajero.PostAsJsonAsync("/api/caja/turnos", new { montoInicial = 0m })).EnsureSuccessStatusCode();

        return new Escenario(localId, superAdmin, cajero, await PersonalDeAsync("Mesero", localId),
            await PersonalDeAsync("Administrador de local", localId), lomo, gaseosa, boleta, factura);
    }

    private static async Task<Guid> PublicarAsync(HttpClient superAdmin, Guid categoriaId, Guid localId, string nombre, decimal precio)
    {
        var producto = (await (await superAdmin.PostAsJsonAsync("/api/productos",
                new { categoriaId, nombre = Json.Unico(nombre), precioBase = precio, requiereCocina = false }))
            .Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones))!;
        (await superAdmin.PutAsJsonAsync($"/api/productos/{producto.Id}/locales/{localId}", new { anterior = (object?)null })).EnsureSuccessStatusCode();
        return producto.Id;
    }

    private static Task<HttpResponseMessage> CrearSerieAsync(HttpClient cliente, Guid localId, string tipo, string serie) =>
        cliente.PostAsJsonAsync($"/api/locales/{localId}/series", new { tipo, serie });

    private static async Task CrearSerieOkAsync(HttpClient cliente, Guid localId, string tipo, string serie) =>
        Assert.Equal(HttpStatusCode.Created, (await CrearSerieAsync(cliente, localId, tipo, serie)).StatusCode);

    /// <summary>Un pedido Para llevar PorCobrar con esos platos (y sus cantidades).</summary>
    private static async Task<PedidoDto> PorCobrarAsync(Escenario e, params (Guid Producto, int Cantidad)[] platos)
    {
        var resp = await e.Mesero.PostAsJsonAsync("/api/pedidos", new
        {
            tipo = "ParaLlevar",
            detalles = platos.Select(p => new { productoId = p.Producto, cantidad = p.Cantidad }).ToArray(),
        }, Json.Opciones);
        var pedido = (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
        (await e.Mesero.PostAsync($"/api/pedidos/{pedido.Id}/pedir-cuenta", null)).EnsureSuccessStatusCode();
        return pedido;
    }

    /// <summary>Un pedido pagado completo (cuenta Unica 1).</summary>
    private static async Task<PedidoDto> PagadoAsync(Escenario e, params (Guid Producto, int Cantidad)[] platos)
    {
        var pedido = await PorCobrarAsync(e, platos);
        (await e.Cajero.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/pagos", new { metodo = "Efectivo", monto = pedido.Total }, Json.Opciones))
            .EnsureSuccessStatusCode();
        return pedido;
    }

    private static Task<PedidoDto> PagadoAsync(Escenario e, Guid producto) => PagadoAsync(e, (producto, 1));

    private static Task<HttpResponseMessage> EmitirAsync(HttpClient cliente, Guid pedidoId, object cuerpo, int cuenta = 1) =>
        cliente.PostAsJsonAsync($"/api/pedidos/{pedidoId}/cuentas/{cuenta}/comprobantes", cuerpo, Json.Opciones);

    private static async Task<ComprobanteDto> LeerAsync(HttpResponseMessage resp, HttpStatusCode esperado = HttpStatusCode.OK)
    {
        Assert.Equal(esperado, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<ComprobanteDto>(Json.Opciones))!;
    }

    private static async Task<ComprobanteDto> EmitirOkAsync(HttpClient cliente, Guid pedidoId, object cuerpo, int cuenta = 1) =>
        await LeerAsync(await EmitirAsync(cliente, pedidoId, cuerpo, cuenta), HttpStatusCode.Created);

    private static readonly object BoletaVarios = new { tipo = "Boleta" };

    // ---------- CU-48: series · RN-89 ----------

    [Fact]
    public async Task Crear_series_del_local_201()
    {
        var e = await PrepararAsync();
        var series = (await e.SuperAdmin.GetFromJsonAsync<List<SerieDto>>($"/api/locales/{e.LocalId}/series", Json.Opciones))!;
        Assert.Equal(3, series.Count);
        Assert.Contains(series, s => s.Tipo == TipoComprobante.Boleta && s.Serie == e.SerieBoleta && s.UltimoCorrelativo == 0);
    }

    [Fact]
    public async Task Serie_repetida_409_y_segundo_tipo_en_el_local_409()
    {
        var e = await PrepararAsync();
        var otroLocal = await api.CrearLocalAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await CrearSerieAsync(e.SuperAdmin, otroLocal, "Boleta", e.SerieBoleta)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await CrearSerieAsync(e.SuperAdmin, e.LocalId, "Boleta", NuevaSerie('B'))).StatusCode);
    }

    [Fact]
    public async Task Boleta_que_no_empieza_con_B_400()
    {
        var e = await PrepararAsync(conSeries: false);
        Assert.Equal(HttpStatusCode.BadRequest, (await CrearSerieAsync(e.SuperAdmin, e.LocalId, "Boleta", NuevaSerie('F'))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await CrearSerieAsync(e.SuperAdmin, e.LocalId, "Boleta", "B01")).StatusCode);
    }

    [Fact]
    public async Task Administrador_de_local_no_configura_series_403_y_local_inexistente_404()
    {
        var e = await PrepararAsync(conSeries: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await CrearSerieAsync(e.Admin, e.LocalId, "Boleta", NuevaSerie('B'))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await CrearSerieAsync(e.SuperAdmin, Guid.NewGuid(), "Boleta", NuevaSerie('B'))).StatusCode);
    }

    // ---------- CU-33: emitir · RN-38, RN-45 a RN-49, RN-87, RN-88, RN-91 ----------

    [Fact]
    public async Task Emitir_nota_de_venta_201_sin_SUNAT()
    {
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, e.Gaseosa);

        var resp = await EmitirAsync(e.Cajero, pedido.Id, new { tipo = "NotaVenta" });
        var nota = await LeerAsync(resp, HttpStatusCode.Created);

        Assert.EndsWith($"{Ruta}/{nota.Id}", resp.Headers.Location!.ToString());
        Assert.Equal(1, nota.Correlativo);
        Assert.Null(nota.EstadoSunat);
        Assert.Empty(nota.Envios);
        Assert.DoesNotContain(api.Sunat.Llamadas, l => l.LocalId == e.LocalId);
    }

    [Fact]
    public async Task Emitir_boleta_201_aceptada_por_SUNAT()
    {
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, (e.Lomo, 1), (e.Gaseosa, 2)); // 70

        var boleta = await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios);

        Assert.Equal($"{e.SerieBoleta}-1", boleta.Numero);
        Assert.Equal(pedido.Id, boleta.PedidoId);
        Assert.Equal(70m, boleta.Total);
        Assert.Equal(59.32m, boleta.OpGravada); // 70 / 1.18
        Assert.Equal(10.68m, boleta.Igv);
        Assert.Equal(0m, boleta.Descuento);
        Assert.Equal(2, boleta.Lineas.Count); // Unica: los platos del pedido
        Assert.Equal(EstadoSunat.Aceptado, boleta.EstadoSunat);
        Assert.Equal("Beta", boleta.EntornoSunat);
        Assert.NotNull(boleta.EnlacePdf);
        var envio = Assert.Single(boleta.Envios);
        Assert.Equal(OperacionSunat.Emision, envio.Operacion);
        Assert.Equal(EstadoSunat.Aceptado, envio.Resultado);
    }

    [Fact]
    public async Task Boleta_con_descuento_lo_lleva_como_descuento_global()
    {
        var e = await PrepararAsync();
        var pedido = await PorCobrarAsync(e, (e.Lomo, 1));
        (await e.Admin.PutAsJsonAsync($"/api/pedidos/{pedido.Id}/descuento", new { monto = 10m })).EnsureSuccessStatusCode();
        (await e.Cajero.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/pagos", new { metodo = "Yape", monto = 50m }, Json.Opciones))
            .EnsureSuccessStatusCode();

        var boleta = await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios);

        Assert.Equal(50m, boleta.Total);
        Assert.Equal(10m, boleta.Descuento);
        Assert.Equal(60m, Assert.Single(boleta.Lineas).Total); // la línea es el precio real; nunca negativa
    }

    [Fact]
    public async Task Boleta_por_items_copia_sus_platos_y_partes_iguales_una_linea_por_consumo()
    {
        var e = await PrepararAsync();
        var pedido = await PorCobrarAsync(e, (e.Lomo, 1), (e.Gaseosa, 2)); // 70
        var lomo = pedido.Detalles.Single(d => d.ProductoId == e.Lomo).Id;
        var gaseosas = pedido.Detalles.Single(d => d.ProductoId == e.Gaseosa).Id;
        (await e.Mesero.PutAsJsonAsync($"/api/pedidos/{pedido.Id}/division", new
        {
            modo = "PorItems",
            cuentas = new object[]
            {
                new { items = new[] { new { detalleId = lomo, cantidad = 1 } } },
                new { items = new[] { new { detalleId = gaseosas, cantidad = 2 } } },
            },
        }, Json.Opciones)).EnsureSuccessStatusCode();
        (await e.Cajero.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/pagos", new { cuenta = 2, metodo = "Efectivo", monto = 10m }, Json.Opciones))
            .EnsureSuccessStatusCode();

        var deLaCuenta2 = await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios, cuenta: 2);
        var linea = Assert.Single(deLaCuenta2.Lineas);
        Assert.Equal(2, linea.Cantidad);
        Assert.Contains("Gaseosa", linea.Descripcion);
        Assert.Equal(10m, deLaCuenta2.Total);

        var otro = await PorCobrarAsync(e, (e.Lomo, 1));
        (await e.Mesero.PutAsJsonAsync($"/api/pedidos/{otro.Id}/division", new { modo = "PartesIguales", partes = 2 }, Json.Opciones))
            .EnsureSuccessStatusCode();
        (await e.Cajero.PostAsJsonAsync($"/api/pedidos/{otro.Id}/pagos", new { cuenta = 1, metodo = "Efectivo", monto = 30m }, Json.Opciones))
            .EnsureSuccessStatusCode();
        var parte = await EmitirOkAsync(e.Cajero, otro.Id, new { tipo = "NotaVenta" }, cuenta: 1);
        Assert.Equal("Por consumo", Assert.Single(parte.Lineas).Descripcion);
    }

    [Fact]
    public async Task Emitir_factura_200_y_factura_sin_RUC_400()
    {
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, e.Lomo);

        Assert.Equal(HttpStatusCode.BadRequest, (await EmitirAsync(e.Cajero, pedido.Id, new { tipo = "Factura" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await EmitirAsync(e.Cajero, pedido.Id,
            new { tipo = "Factura", clienteTipoDoc = "RUC", clienteNumDoc = "123", clienteNombre = "X" })).StatusCode);

        var factura = await EmitirOkAsync(e.Cajero, pedido.Id,
            new { tipo = "Factura", clienteTipoDoc = "RUC", clienteNumDoc = "20123456786", clienteNombre = "Empresa SAC", clienteDireccion = "Av. Lima 1" });
        Assert.Equal($"{e.SerieFactura}-1", factura.Numero);
        Assert.Equal("Empresa SAC", factura.ClienteNombre);
    }

    [Fact]
    public async Task Factura_con_DNI_422_y_no_gasta_el_correlativo()
    {
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, e.Lomo);

        var resp = await EmitirAsync(e.Cajero, pedido.Id, new { tipo = "Factura", clienteTipoDoc = "DNI", clienteNumDoc = "45678912", clienteNombre = "Ana" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);

        // La regla falló DENTRO de la transacción del correlativo: el número se revirtió (RN-47).
        var factura = await EmitirOkAsync(e.Cajero, pedido.Id,
            new { tipo = "Factura", clienteTipoDoc = "RUC", clienteNumDoc = "20123456786", clienteNombre = "Empresa SAC" });
        Assert.Equal(1, factura.Correlativo);
    }

    [Fact]
    public async Task Boleta_de_700_sin_documento_422()
    {
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, (e.Lomo, 12)); // 720

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await EmitirAsync(e.Cajero, pedido.Id, BoletaVarios)).StatusCode);
        await EmitirOkAsync(e.Cajero, pedido.Id, new { tipo = "Boleta", clienteTipoDoc = "DNI", clienteNumDoc = "45678912", clienteNombre = "Ana Pérez" });
    }

    [Fact]
    public async Task Cuenta_no_pagada_422_y_cuenta_inexistente_404()
    {
        var e = await PrepararAsync();
        var pedido = await PorCobrarAsync(e, (e.Lomo, 1));
        (await e.Mesero.PutAsJsonAsync($"/api/pedidos/{pedido.Id}/division", new { modo = "PartesIguales", partes = 2 }, Json.Opciones))
            .EnsureSuccessStatusCode();
        (await e.Cajero.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/pagos", new { cuenta = 1, metodo = "Efectivo", monto = 30m }, Json.Opciones))
            .EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await EmitirAsync(e.Cajero, pedido.Id, BoletaVarios, cuenta: 2)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await EmitirAsync(e.Cajero, pedido.Id, BoletaVarios, cuenta: 5)).StatusCode);
    }

    [Fact]
    public async Task Local_sin_serie_422()
    {
        var e = await PrepararAsync(conSeries: false);
        var pedido = await PagadoAsync(e, e.Gaseosa);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await EmitirAsync(e.Cajero, pedido.Id, BoletaVarios)).StatusCode);
    }

    [Fact]
    public async Task Segunda_boleta_vigente_409_y_nota_de_venta_repetida_201()
    {
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, e.Gaseosa);
        await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios);

        Assert.Equal(HttpStatusCode.Conflict, (await EmitirAsync(e.Cajero, pedido.Id, BoletaVarios)).StatusCode);

        await EmitirOkAsync(e.Cajero, pedido.Id, new { tipo = "NotaVenta" });
        var otra = await EmitirOkAsync(e.Cajero, pedido.Id, new { tipo = "NotaVenta" });
        Assert.Equal(2, otra.Correlativo);
    }

    [Fact]
    public async Task Mesero_no_emite_403()
    {
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, e.Gaseosa);
        Assert.Equal(HttpStatusCode.Forbidden, (await EmitirAsync(e.Mesero, pedido.Id, BoletaVarios)).StatusCode);
    }

    [Fact]
    public async Task Correlativos_consecutivos_y_simultaneos_sin_huecos()
    {
        var e = await PrepararAsync();
        var pedidos = new List<PedidoDto>();
        for (var i = 0; i < 10; i++)
        {
            pedidos.Add(await PagadoAsync(e, e.Gaseosa));
        }

        // Diez emisiones a la vez: el UPDATE … RETURNING las ordena (RN-47).
        var respuestas = await Task.WhenAll(pedidos.Select(p => EmitirAsync(e.Cajero, p.Id, new { tipo = "NotaVenta" })));

        Assert.All(respuestas, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var correlativos = new List<int>();
        foreach (var r in respuestas)
        {
            correlativos.Add((await r.Content.ReadFromJsonAsync<ComprobanteDto>(Json.Opciones))!.Correlativo);
        }

        Assert.Equal(Enumerable.Range(1, 10), correlativos.Order());
    }

    // ---------- CU-36 y CU-37: SUNAT y reenviar · RN-50, RN-90 ----------

    [Fact]
    public async Task Sunat_rechaza_queda_Rechazado_y_no_se_reenvia()
    {
        var e = await PrepararAsync();
        api.Sunat.Programar(e.LocalId, RespuestaSunat.Rechazar);
        var pedido = await PagadoAsync(e, e.Gaseosa);

        var boleta = await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios);
        Assert.Equal(EstadoSunat.Rechazado, boleta.EstadoSunat);
        Assert.Equal("2017", boleta.Envios.Single().Codigo);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await e.Cajero.PostAsync($"{Ruta}/{boleta.Id}/reenviar", null)).StatusCode);
    }

    [Fact]
    public async Task Sunat_caido_queda_Pendiente_la_venta_se_guarda_y_el_reenvio_la_acepta()
    {
        var e = await PrepararAsync();
        api.Sunat.Programar(e.LocalId, RespuestaSunat.Lanzar, RespuestaSunat.SinRespuesta);
        var pedido = await PagadoAsync(e, e.Gaseosa);

        var boleta = await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios);
        Assert.Equal(EstadoSunat.Pendiente, boleta.EstadoSunat);
        Assert.Null(boleta.Envios.Single().Resultado);
        Assert.Contains("Sin respuesta", boleta.Envios.Single().Mensaje);

        var segundo = await LeerAsync(await e.Cajero.PostAsync($"{Ruta}/{boleta.Id}/reenviar", null));
        Assert.Equal(EstadoSunat.Pendiente, segundo.EstadoSunat); // sigue sin respuesta

        var tercero = await LeerAsync(await e.Cajero.PostAsync($"{Ruta}/{boleta.Id}/reenviar", null));
        Assert.Equal(EstadoSunat.Aceptado, tercero.EstadoSunat);
        Assert.Equal([1, 2, 3], tercero.Envios.Select(x => (int)x.Intento));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await e.Cajero.PostAsync($"{Ruta}/{boleta.Id}/reenviar", null)).StatusCode);
    }

    [Fact]
    public async Task Reenviar_nota_de_venta_422()
    {
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, e.Gaseosa);
        var nota = await EmitirOkAsync(e.Cajero, pedido.Id, new { tipo = "NotaVenta" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await e.Cajero.PostAsync($"{Ruta}/{nota.Id}/reenviar", null)).StatusCode);
    }

    // ---------- CU-34: anular · RN-45, RN-48 ----------

    [Fact]
    public async Task Anular_boleta_aceptada_comunica_la_baja_y_se_puede_emitir_otra()
    {
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, e.Gaseosa);
        var boleta = await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios);

        var anulada = await LeerAsync(await e.Admin.PostAsJsonAsync($"{Ruta}/{boleta.Id}/anular", new { motivo = "Error en el documento" }));

        Assert.Equal(EstadoComprobante.Anulado, anulada.Estado);
        Assert.Equal("Error en el documento", anulada.MotivoAnulacion);
        Assert.Equal(OperacionSunat.Baja, anulada.Envios.Last().Operacion);
        Assert.Contains(api.Sunat.Llamadas, l => l.LocalId == e.LocalId && l.Numero == boleta.Numero && l.Operacion == OperacionSunat.Baja);

        var otra = await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios);
        Assert.Equal(2, otra.Correlativo);
    }

    [Fact]
    public async Task Anular_nota_de_venta_no_llama_a_SUNAT()
    {
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, e.Gaseosa);
        var nota = await EmitirOkAsync(e.Cajero, pedido.Id, new { tipo = "NotaVenta" });

        var anulada = await LeerAsync(await e.Admin.PostAsJsonAsync($"{Ruta}/{nota.Id}/anular", new { motivo = "Reimpresión equivocada" }));
        Assert.Empty(anulada.Envios);
        Assert.DoesNotContain(api.Sunat.Llamadas, l => l.LocalId == e.LocalId);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"motivo":"  "}""")]
    public async Task Anular_sin_motivo_400(string cuerpo)
    {
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, e.Gaseosa);
        var boleta = await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios);
        var resp = await e.Admin.PostAsync($"{Ruta}/{boleta.Id}/anular", new StringContent(cuerpo, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Anular_dos_veces_422()
    {
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, e.Gaseosa);
        var nota = await EmitirOkAsync(e.Cajero, pedido.Id, new { tipo = "NotaVenta" });
        (await e.Admin.PostAsJsonAsync($"{Ruta}/{nota.Id}/anular", new { motivo = "Uno" })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await e.Admin.PostAsJsonAsync($"{Ruta}/{nota.Id}/anular", new { motivo = "Dos" })).StatusCode);
    }

    [Fact]
    public async Task Cajero_no_anula_403_y_comprobante_de_otro_local_404()
    {
        var e = await PrepararAsync();
        var otro = await PrepararAsync();
        var pedido = await PagadoAsync(otro, otro.Gaseosa);
        var ajena = await EmitirOkAsync(otro.Cajero, pedido.Id, new { tipo = "NotaVenta" });

        Assert.Equal(HttpStatusCode.Forbidden, (await otro.Cajero.PostAsJsonAsync($"{Ruta}/{ajena.Id}/anular", new { motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await e.Admin.PostAsJsonAsync($"{Ruta}/{ajena.Id}/anular", new { motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await e.Cajero.GetAsync($"{Ruta}/{ajena.Id}")).StatusCode);
    }

    // ---------- CU-67: reintentar la baja · RN-140 ----------

    private async Task<ComprobanteDto> AnuladaConLaBajaAsync(Escenario e, RespuestaSunat baja)
    {
        api.Sunat.Programar(e.LocalId, RespuestaSunat.Aceptar, baja);
        var pedido = await PagadoAsync(e, e.Gaseosa);
        var boleta = await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios);
        return await LeerAsync(await e.Admin.PostAsJsonAsync($"{Ruta}/{boleta.Id}/anular", new { motivo = "Error" }));
    }

    [Theory]
    [InlineData(RespuestaSunat.Lanzar)]
    [InlineData(RespuestaSunat.SinRespuesta)]
    [InlineData(RespuestaSunat.Rechazar)]
    public async Task Baja_sin_respuesta_queda_pendiente_y_el_reenvio_la_comunica(RespuestaSunat baja)
    {
        var e = await PrepararAsync();
        var anulada = await AnuladaConLaBajaAsync(e, baja);
        Assert.Equal(EstadoComprobante.Anulado, anulada.Estado); // la anulación no depende de SUNAT
        Assert.True(anulada.BajaPendiente);

        var resuelta = await LeerAsync(await e.Cajero.PostAsync($"{Ruta}/{anulada.Id}/reenviar", null));

        Assert.False(resuelta.BajaPendiente);
        Assert.Equal([OperacionSunat.Emision, OperacionSunat.Baja, OperacionSunat.Baja], resuelta.Envios.Select(x => x.Operacion));
        Assert.Equal(EstadoSunat.Aceptado, resuelta.Envios.Last().Resultado);
    }

    [Fact]
    public async Task Baja_aceptada_no_se_reenvia_422()
    {
        var e = await PrepararAsync();
        var anulada = await AnuladaConLaBajaAsync(e, RespuestaSunat.Aceptar);
        Assert.False(anulada.BajaPendiente);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await e.Cajero.PostAsync($"{Ruta}/{anulada.Id}/reenviar", null)).StatusCode);
        Assert.Equal(2, api.Sunat.Llamadas.Count(l => l.LocalId == e.LocalId)); // no volvió a llamar
    }

    [Fact]
    public async Task Listar_filtra_por_baja_pendiente()
    {
        var e = await PrepararAsync();
        var pendiente = await AnuladaConLaBajaAsync(e, RespuestaSunat.SinRespuesta);
        var resuelta = await AnuladaConLaBajaAsync(e, RespuestaSunat.Aceptar);
        var pedido = await PagadoAsync(e, e.Gaseosa);
        var nota = await EmitirOkAsync(e.Cajero, pedido.Id, new { tipo = "NotaVenta" }); // sin estado SUNAT (null)
        var otro = await PagadoAsync(e, e.Gaseosa);
        var vigente = await EmitirOkAsync(e.Cajero, otro.Id, BoletaVarios); // aceptada y sin anular: no hay baja que comunicar

        var conBaja = (await e.Cajero.GetFromJsonAsync<ResultadoPaginado<ComprobanteResumenDto>>($"{Ruta}?bajaPendiente=true", Json.Opciones))!;
        var fila = Assert.Single(conBaja.Items);
        Assert.Equal(pendiente.Id, fila.Id);
        Assert.True(fila.BajaPendiente);

        var sinBaja = (await e.Cajero.GetFromJsonAsync<ResultadoPaginado<ComprobanteResumenDto>>($"{Ruta}?bajaPendiente=false", Json.Opciones))!;
        Assert.Equal(new[] { resuelta.Id, nota.Id, vigente.Id }.Order(), sinBaja.Items.Select(c => c.Id).Order());
        Assert.All(sinBaja.Items, c => Assert.False(c.BajaPendiente));
        Assert.False(vigente.BajaPendiente);
    }

    // ---------- CU-49: ver ----------

    [Fact]
    public async Task Quien_solo_anula_ve_los_comprobantes_y_no_los_reenvia()
    {
        var e = await PrepararAsync();
        var rol = Json.Unico("Supervisor");
        (await e.SuperAdmin.PostAsJsonAsync("/api/roles", new { nombre = rol, permisos = new[] { "comprobantes.anular" } })).EnsureSuccessStatusCode();
        var supervisor = await PersonalDeAsync(rol, e.LocalId);
        var pedido = await PagadoAsync(e, e.Gaseosa);
        var boleta = await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios);

        Assert.Equal(HttpStatusCode.OK, (await supervisor.GetAsync(Ruta)).StatusCode);
        Assert.Equal(boleta.Numero, (await LeerAsync(await supervisor.GetAsync($"{Ruta}/{boleta.Id}"))).Numero);
        Assert.Equal(HttpStatusCode.Forbidden, (await supervisor.PostAsync($"{Ruta}/{boleta.Id}/reenviar", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await EmitirAsync(supervisor, pedido.Id, BoletaVarios)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Mesero.GetAsync($"{Ruta}/{boleta.Id}")).StatusCode);
        await LeerAsync(await supervisor.PostAsJsonAsync($"{Ruta}/{boleta.Id}/anular", new { motivo = "Error" }));
    }

    [Fact]
    public async Task Listar_filtra_por_tipo_estado_sunat_y_numero()
    {
        var e = await PrepararAsync();
        api.Sunat.Programar(e.LocalId, RespuestaSunat.Rechazar);
        var uno = await PagadoAsync(e, e.Gaseosa);
        var dos = await PagadoAsync(e, e.Gaseosa);
        await EmitirOkAsync(e.Cajero, uno.Id, new { tipo = "NotaVenta" });
        var rechazada = await EmitirOkAsync(e.Cajero, dos.Id, BoletaVarios);

        var todos = (await e.Cajero.GetFromJsonAsync<ResultadoPaginado<ComprobanteResumenDto>>(Ruta, Json.Opciones))!;
        Assert.Equal(2, todos.Total);

        var boletas = (await e.Cajero.GetFromJsonAsync<ResultadoPaginado<ComprobanteResumenDto>>($"{Ruta}?tipo=Boleta&estadoSunat=Rechazado", Json.Opciones))!;
        Assert.Equal(rechazada.Id, Assert.Single(boletas.Items).Id);

        var porNumero = (await e.Cajero.GetFromJsonAsync<ResultadoPaginado<ComprobanteResumenDto>>($"{Ruta}?numero={rechazada.Numero}", Json.Opciones))!;
        Assert.Equal(rechazada.Id, Assert.Single(porNumero.Items).Id);

        Assert.Equal(HttpStatusCode.BadRequest, (await e.Cajero.GetAsync($"{Ruta}?numero=B1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Mesero.GetAsync(Ruta)).StatusCode);
    }

    // ---------- RN-92 y RN-93: verificador del RUC y autocompletar el cliente ----------

    [Fact]
    public async Task Emitir_factura_solo_con_RUC_autocompleta_nombre_y_direccion()
    {
        var e = await PrepararAsync();
        var ruc = ConsultaDocumentosDePrueba.NuevoRuc();
        var pedido = await PagadoAsync(e, e.Lomo);

        var factura = await EmitirOkAsync(e.Cajero, pedido.Id, new { tipo = "Factura", clienteTipoDoc = "RUC", clienteNumDoc = ruc });

        Assert.Equal($"EMPRESA {ruc} S.A.C.", factura.ClienteNombre);
        Assert.Equal("AV. DE PRUEBA 123, LIMA", factura.ClienteDireccion);
        Assert.Equal(1, api.Documentos.LlamadasA(ruc));
    }

    [Fact]
    public async Task Emitir_con_nombre_propio_no_consulta()
    {
        var e = await PrepararAsync();
        var dni = ConsultaDocumentosDePrueba.NuevoDni();
        var pedido = await PagadoAsync(e, e.Gaseosa);

        var boleta = await EmitirOkAsync(e.Cajero, pedido.Id, new { tipo = "Boleta", clienteTipoDoc = "DNI", clienteNumDoc = dni, clienteNombre = "Ana" });

        Assert.Equal("Ana", boleta.ClienteNombre); // lo que envía el cajero manda
        Assert.Equal(0, api.Documentos.LlamadasA(dni));
    }

    [Fact]
    public async Task Emitir_con_DNI_inexistente_sin_nombre_422()
    {
        var e = await PrepararAsync();
        var dni = ConsultaDocumentosDePrueba.NuevoDni();
        api.Documentos.NoExiste(dni);
        var pedido = await PagadoAsync(e, e.Gaseosa);

        var resp = await EmitirAsync(e.Cajero, pedido.Id, new { tipo = "Boleta", clienteTipoDoc = "DNI", clienteNumDoc = dni });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Boleta_con_DNI_y_consulta_caida_se_emite_sin_nombre()
    {
        var e = await PrepararAsync();
        var dni = ConsultaDocumentosDePrueba.NuevoDni();
        api.Documentos.SinRespuesta(dni);
        var pedido = await PagadoAsync(e, e.Gaseosa);

        // Un servicio externo caído no frena la venta: una boleta pequeña puede ir sin nombre.
        var boleta = await EmitirOkAsync(e.Cajero, pedido.Id, new { tipo = "Boleta", clienteTipoDoc = "DNI", clienteNumDoc = dni });
        Assert.Null(boleta.ClienteNombre);
        Assert.Equal(dni, boleta.ClienteNumDoc);
    }

    [Fact]
    public async Task Factura_a_ruc_no_habido_se_emite()
    {
        var e = await PrepararAsync();
        var ruc = ConsultaDocumentosDePrueba.NuevoRuc();
        api.Documentos.Responder(ruc, new DatosDocumento("EMPRESA NO HABIDA SAC", "AV. 9", "ACTIVO", "NO HABIDO"));
        var pedido = await PagadoAsync(e, e.Lomo);

        var factura = await EmitirOkAsync(e.Cajero, pedido.Id, new { tipo = "Factura", clienteTipoDoc = "RUC", clienteNumDoc = ruc });
        Assert.Equal("EMPRESA NO HABIDA SAC", factura.ClienteNombre); // RN-52: se avisa al consultar, no se bloquea
    }

    [Fact]
    public async Task Emitir_factura_con_ruc_invalido_400()
    {
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, e.Lomo);
        var resp = await EmitirAsync(e.Cajero, pedido.Id,
            new { tipo = "Factura", clienteTipoDoc = "RUC", clienteNumDoc = "20123456789", clienteNombre = "Empresa SAC" });
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    // ---------- RN-127: el emisor se congela en el comprobante ----------

    private async Task<HttpClient> ConEmpresaAsync(string ruc = EmpresaTests.RucValido, string razonSocial = "Restaurantes del Sur SAC")
    {
        var duenio = await api.CrearClienteAutenticadoAsync();
        (await duenio.PutAsJsonAsync("/api/empresa", EmpresaTests.Datos(ruc, razonSocial))).EnsureSuccessStatusCode();
        return duenio;
    }

    [Fact]
    public async Task Comprobante_lleva_los_datos_del_emisor()
    {
        await ConEmpresaAsync();
        var e = await PrepararAsync();
        await api.ConDbAsync(db => db.Locales.Where(l => l.Id == e.LocalId)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.CodigoSunat, "0002").SetProperty(l => l.Direccion, "Jr. Unión 200, Lima")));
        var pedido = await PagadoAsync(e, e.Gaseosa);

        var boleta = await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios);

        Assert.NotNull(boleta.Emisor);
        Assert.Equal(EmpresaTests.RucValido, boleta.Emisor.Ruc);
        Assert.Equal("Restaurantes del Sur SAC", boleta.Emisor.RazonSocial);
        Assert.Equal("El Fogón", boleta.Emisor.NombreComercial);
        Assert.Equal("Av. Arequipa 100, Lima", boleta.Emisor.DomicilioFiscal);
        Assert.Equal("Jr. Unión 200, Lima", boleta.Emisor.DireccionEstablecimiento);
        Assert.Equal("0002", boleta.Emisor.CodigoEstablecimiento);
    }

    [Fact]
    public async Task Cambiar_la_empresa_no_cambia_un_comprobante_ya_emitido()
    {
        var duenio = await ConEmpresaAsync();
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, e.Gaseosa);
        var boleta = await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios);

        (await duenio.PutAsJsonAsync("/api/empresa", EmpresaTests.Datos(EmpresaTests.OtroRucValido, "Nueva Razón SAC")))
            .EnsureSuccessStatusCode();
        await api.ConDbAsync(db => db.Locales.Where(l => l.Id == e.LocalId)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.Direccion, "Otra dirección 999")));

        var reimpresa = await LeerAsync(await e.Cajero.GetAsync($"{Ruta}/{boleta.Id}"));
        Assert.Equal(boleta.Emisor, reimpresa.Emisor); // RN-48: lo que se envió a SUNAT

        var otroPedido = await PagadoAsync(e, e.Gaseosa);
        var nueva = await EmitirOkAsync(e.Cajero, otroPedido.Id, BoletaVarios);
        Assert.Equal(EmpresaTests.OtroRucValido, nueva.Emisor!.Ruc);
        Assert.Equal("Otra dirección 999", nueva.Emisor.DireccionEstablecimiento);
    }

    [Fact]
    public async Task Sin_empresa_se_emite_con_emisor_null()
    {
        await api.ConDbAsync(db => db.Empresas.ExecuteDeleteAsync());
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, e.Gaseosa);

        var boleta = await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios);

        Assert.Null(boleta.Emisor);
        Assert.Equal(EstadoSunat.Aceptado, boleta.EstadoSunat); // se emite igual: el proveedor real aún no se elige
    }

    // ---------- CU-47: la cuenta dice qué comprobantes vigentes tiene ----------

    private static async Task<CuentaDto> CuentaAsync(HttpClient cliente, Guid pedidoId, int numero = 1)
    {
        var resp = await cliente.GetAsync($"/api/pedidos/{pedidoId}/cuentas");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var cuentas = (await resp.Content.ReadFromJsonAsync<CuentasDelPedidoDto>(Json.Opciones))!;
        return cuentas.Cuentas.Single(c => c.Numero == numero);
    }

    [Fact]
    public async Task Cuenta_lista_sus_comprobantes_vigentes()
    {
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, e.Gaseosa);
        Assert.Empty((await CuentaAsync(e.Cajero, pedido.Id)).Comprobantes);

        var nota = await EmitirOkAsync(e.Cajero, pedido.Id, new { tipo = "NotaVenta" });
        var boleta = await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios); // una nota de venta no impide la boleta

        var cuenta = await CuentaAsync(e.Cajero, pedido.Id);
        Assert.Equal(
            [
                new ComprobanteDeCuentaDto(nota.Id, TipoComprobante.NotaVenta, nota.Numero, null),
                new ComprobanteDeCuentaDto(boleta.Id, TipoComprobante.Boleta, boleta.Numero, EstadoSunat.Aceptado),
            ],
            cuenta.Comprobantes);
        Assert.Equal(cuenta.Comprobantes, (await CuentaAsync(e.Mesero, pedido.Id)).Comprobantes); // visible igual que el pedido
    }

    [Fact]
    public async Task Un_comprobante_anulado_no_aparece_en_la_cuenta()
    {
        var e = await PrepararAsync();
        var pedido = await PagadoAsync(e, e.Gaseosa);
        var boleta = await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios);
        (await e.Admin.PostAsJsonAsync($"{Ruta}/{boleta.Id}/anular", new { motivo = "Error en el documento" })).EnsureSuccessStatusCode();

        Assert.Empty((await CuentaAsync(e.Cajero, pedido.Id)).Comprobantes);

        var otra = await EmitirOkAsync(e.Cajero, pedido.Id, BoletaVarios); // y se puede emitir otra (RN-45)
        Assert.Equal([otra.Id], (await CuentaAsync(e.Cajero, pedido.Id)).Comprobantes.Select(c => c.Id));
    }
}
