using System.Net;
using System.Net.Http.Json;

using RestSistem.Application.Caja;
using RestSistem.Application.Categorias;
using RestSistem.Application.Pedidos;
using RestSistem.Application.Productos;
using RestSistem.Application.Reportes;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// CU-64 Ajustar un pago de un turno cerrado · RN-129 (turno del pago cerrado, pago vigente) · RN-130 (uno por pago) ·
/// RN-131 (solo cambia el método) · RN-132 (dónde se anota y qué mueve). Cada test usa un local NUEVO.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class AjustarPagoTests(ApiFactory api)
{
    private const string Turnos = "/api/caja/turnos";
    private const string Motivo = "Era Yape, se marcó Efectivo";

    /// <summary>Un local con un lomo (60); el cajero de ayer, un cajero de hoy y el administrador.</summary>
    private sealed record Escenario(Guid LocalId, HttpClient CajeroAyer, HttpClient CajeroHoy, HttpClient Mesero, HttpClient Admin, Guid Lomo);

    /// <summary>Un pago de 60 en Efectivo de un turno YA CERRADO (declaró 100: faltan 60) y un turno abierto de hoy.</summary>
    private sealed record PagoCerrado(Guid PedidoId, Guid PagoId, Guid TurnoAyer, Guid TurnoHoy);

    private async Task<HttpClient> PersonalDeAsync(string rol, Guid localId) =>
        await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync(rol, localId), ApiFactory.PasswordPersonal);

    private async Task<Escenario> PrepararAsync()
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync();
        var categoria = (await (await superAdmin.PostAsJsonAsync("/api/categorias", new { nombre = Json.Unico("Ajuste") }))
            .Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones))!;
        var lomo = (await (await superAdmin.PostAsJsonAsync("/api/productos",
                new { categoriaId = categoria.Id, nombre = Json.Unico("Lomo"), precioBase = 60m, requiereCocina = false }))
            .Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones))!;
        (await superAdmin.PutAsJsonAsync($"/api/productos/{lomo.Id}/locales/{localId}", new { anterior = (object?)null })).EnsureSuccessStatusCode();

        return new Escenario(localId, await PersonalDeAsync("Cajero", localId), await PersonalDeAsync("Cajero", localId),
            await PersonalDeAsync("Mesero", localId), await PersonalDeAsync("Administrador de local", localId), lomo.Id);
    }

    private static async Task<TurnoDto> AbrirTurnoAsync(HttpClient cliente)
    {
        var resp = await cliente.PostAsJsonAsync(Turnos, new { montoInicial = 100m });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<TurnoDto>(Json.Opciones))!;
    }

    private static async Task<(Guid PedidoId, Guid PagoId)> PagarLomoAsync(Escenario e, HttpClient cajero, string metodo = "Efectivo")
    {
        var resp = await e.Mesero.PostAsJsonAsync("/api/pedidos",
            new { tipo = "ParaLlevar", detalles = new[] { new { productoId = e.Lomo } } }, Json.Opciones);
        var pedido = (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
        (await e.Mesero.PostAsync($"/api/pedidos/{pedido.Id}/pedir-cuenta", null)).EnsureSuccessStatusCode();
        var pago = await cajero.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/pagos", new { metodo, monto = 60m }, Json.Opciones);
        Assert.Equal(HttpStatusCode.OK, pago.StatusCode);
        var cuentas = (await pago.Content.ReadFromJsonAsync<CuentasDelPedidoDto>(Json.Opciones))!;
        return (pedido.Id, cuentas.Cuentas[0].Pagos[0].Id);
    }

    private static async Task CerrarTurnoAsync(HttpClient cajero, decimal declarado) =>
        (await cajero.PostAsJsonAsync($"{Turnos}/actual/cerrar", new { montoDeclarado = declarado })).EnsureSuccessStatusCode();

    private static async Task<PagoCerrado> PagoDeTurnoCerradoAsync(Escenario e)
    {
        var ayer = await AbrirTurnoAsync(e.CajeroAyer);
        var (pedidoId, pagoId) = await PagarLomoAsync(e, e.CajeroAyer);
        await CerrarTurnoAsync(e.CajeroAyer, 100m); // esperado 160: faltan los 60 que en realidad llegaron por Yape
        var hoy = await AbrirTurnoAsync(e.CajeroHoy);
        return new PagoCerrado(pedidoId, pagoId, ayer.Id, hoy.Id);
    }

    private static Task<HttpResponseMessage> AjustarAsync(HttpClient cliente, Guid pedidoId, Guid pagoId, object cuerpo) =>
        cliente.PostAsJsonAsync($"/api/pedidos/{pedidoId}/pagos/{pagoId}/ajuste", cuerpo, Json.Opciones);

    private static object Cuerpo(Guid? turnoCajaId, string metodo = "Yape", decimal monto = 60m, string motivo = Motivo) =>
        new { turnoCajaId, metodo, monto, motivo };

    private static async Task<CuentasDelPedidoDto> AjustarOkAsync(HttpClient cliente, Guid pedidoId, Guid pagoId, object cuerpo)
    {
        var resp = await AjustarAsync(cliente, pedidoId, pagoId, cuerpo);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<CuentasDelPedidoDto>(Json.Opciones))!;
    }

    private static async Task<TurnoDto> TurnoAsync(HttpClient admin, Guid turnoId) =>
        (await admin.GetFromJsonAsync<TurnoDto>($"{Turnos}/{turnoId}", Json.Opciones))!;

    // ---------- CU-64: camino feliz · RN-131 · RN-132 ----------

    [Fact]
    public async Task Ajustar_200_corrige_reportes_y_no_toca_el_cierre()
    {
        var e = await PrepararAsync();
        var p = await PagoDeTurnoCerradoAsync(e);

        var cuentas = await AjustarOkAsync(e.Admin, p.PedidoId, p.PagoId, Cuerpo(p.TurnoHoy));

        // Lo cobrado no cambia (RN-131): el pedido sigue Pagado y el pago lleva su ajuste.
        Assert.Equal(EstadoPedido.Pagado, cuentas.Estado);
        Assert.Equal(60m, cuentas.Pagado);
        var pago = Assert.Single(cuentas.Cuentas[0].Pagos);
        Assert.Equal(MetodoPago.Efectivo, pago.Metodo);
        Assert.NotNull(pago.Ajuste);
        Assert.Equal(MetodoPago.Efectivo, pago.Ajuste.MetodoOrigen);
        Assert.Equal(MetodoPago.Yape, pago.Ajuste.MetodoDestino);
        Assert.Equal(p.TurnoHoy, pago.Ajuste.TurnoCajaId);
        Assert.Equal("Administrador de local", pago.Ajuste.RegistradoPor);

        // El cierre de ayer no se toca (RN-44), pero muestra el ajuste posterior que explica su faltante.
        var ayer = await TurnoAsync(e.Admin, p.TurnoAyer);
        Assert.Equal(160m, ayer.EfectivoEsperado);
        Assert.Equal(-60m, ayer.Diferencia);
        Assert.Equal(p.PagoId, Assert.Single(ayer.AjustesPosteriores).PagoId);

        // El turno de hoy lo anota, pero su esperado y sus totales no cambian: hoy nadie movió dinero (RN-132).
        var hoy = await TurnoAsync(e.Admin, p.TurnoHoy);
        Assert.Single(hoy.Ajustes);
        Assert.Equal(100m, hoy.EfectivoEsperado);
        Assert.Equal(0m, hoy.TotalCobrado);
        Assert.Empty(hoy.TotalesPorMetodo);

        // Los reportes por método sí quedan bien, y siguen cuadrando (RN-98).
        var ventas = (await e.Admin.GetFromJsonAsync<ResumenVentasDto>("/api/reportes/ventas", Json.Opciones))!;
        Assert.Equal(60m, ventas.Total);
        var yape = Assert.Single(ventas.PorMetodo);
        Assert.Equal(MetodoPago.Yape, yape.Metodo);
        Assert.Equal(60m, yape.Total);
        Assert.Equal(ventas.Total, ventas.PorMetodo.Sum(m => m.Total));
    }

    [Fact]
    public async Task Ajuste_parcial_mueve_solo_esa_parte()
    {
        var e = await PrepararAsync();
        var p = await PagoDeTurnoCerradoAsync(e);

        await AjustarOkAsync(e.Admin, p.PedidoId, p.PagoId, Cuerpo(p.TurnoHoy, "Tarjeta", 20m));

        var ventas = (await e.Admin.GetFromJsonAsync<ResumenVentasDto>("/api/reportes/ventas", Json.Opciones))!;
        Assert.Equal(40m, ventas.PorMetodo.Single(m => m.Metodo == MetodoPago.Efectivo).Total);
        Assert.Equal(20m, ventas.PorMetodo.Single(m => m.Metodo == MetodoPago.Tarjeta).Total);
        Assert.Equal(ventas.Total, ventas.PorMetodo.Sum(m => m.Total));
    }

    [Fact]
    public async Task Sin_indicar_turno_usa_el_propio()
    {
        var e = await PrepararAsync();
        var p = await PagoDeTurnoCerradoAsync(e);
        var delAdmin = await AbrirTurnoAsync(e.Admin); // el Administrador de local también opera caja

        var cuentas = await AjustarOkAsync(e.Admin, p.PedidoId, p.PagoId, Cuerpo(null));

        Assert.Equal(delAdmin.Id, cuentas.Cuentas[0].Pagos[0].Ajuste!.TurnoCajaId);
    }

    // ---------- RN-133: el pago dice si su turno sigue abierto ----------

    [Fact]
    public async Task Cuentas_marcan_turnoAbierto_true_con_el_turno_abierto_y_false_tras_cerrarlo()
    {
        var e = await PrepararAsync();
        await AbrirTurnoAsync(e.CajeroAyer);
        var (pedidoId, _) = await PagarLomoAsync(e, e.CajeroAyer);
        var url = $"/api/pedidos/{pedidoId}/cuentas";

        var abierto = (await e.Admin.GetFromJsonAsync<CuentasDelPedidoDto>(url, Json.Opciones))!;
        Assert.True(Assert.Single(abierto.Cuentas[0].Pagos).TurnoAbierto);

        await CerrarTurnoAsync(e.CajeroAyer, 160m);
        await AbrirTurnoAsync(e.CajeroHoy); // otro turno abierto en el local no cambia el del pago

        var cerrado = (await e.Admin.GetFromJsonAsync<CuentasDelPedidoDto>(url, Json.Opciones))!;
        Assert.False(Assert.Single(cerrado.Cuentas[0].Pagos).TurnoAbierto);
    }

    [Fact]
    public async Task Anular_y_ajustar_responden_turnoAbierto_en_sus_pagos()
    {
        var e = await PrepararAsync();
        var p = await PagoDeTurnoCerradoAsync(e);

        // Ajustar es para un pago de turno cerrado: la respuesta lo dice.
        var ajustado = await AjustarOkAsync(e.Admin, p.PedidoId, p.PagoId, Cuerpo(p.TurnoHoy));
        Assert.False(Assert.Single(ajustado.Cuentas[0].Pagos).TurnoAbierto);

        // Anular es para un pago de turno abierto (el de hoy).
        var (pedidoId, pagoId) = await PagarLomoAsync(e, e.CajeroHoy);
        var resp = await e.Admin.PostAsJsonAsync($"/api/pedidos/{pedidoId}/pagos/{pagoId}/anular", new { motivo = Motivo }, Json.Opciones);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var anulado = Assert.Single((await resp.Content.ReadFromJsonAsync<CuentasDelPedidoDto>(Json.Opciones))!.Cuentas[0].Pagos);
        Assert.NotNull(anulado.AnuladoEn);
        Assert.True(anulado.TurnoAbierto);
    }

    // ---------- RN-129 y RN-131: 422 ----------

    [Fact]
    public async Task Turno_del_pago_abierto_422()
    {
        var e = await PrepararAsync();
        var turno = await AbrirTurnoAsync(e.CajeroAyer);
        var (pedidoId, pagoId) = await PagarLomoAsync(e, e.CajeroAyer); // su turno sigue abierto: se anula, no se ajusta

        var resp = await AjustarAsync(e.Admin, pedidoId, pagoId, Cuerpo(turno.Id));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains("anúlalo", await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Pago_anulado_422()
    {
        var e = await PrepararAsync();
        await AbrirTurnoAsync(e.CajeroAyer);
        var (pedidoId, pagoId) = await PagarLomoAsync(e, e.CajeroAyer);
        (await e.Admin.PostAsJsonAsync($"/api/pedidos/{pedidoId}/pagos/{pagoId}/anular", new { motivo = "Duplicado" }, Json.Opciones))
            .EnsureSuccessStatusCode();
        var hoy = await AbrirTurnoAsync(e.CajeroHoy); // antes de cerrar: el pedido volvió a PorCobrar (RN-154)
        await CerrarTurnoAsync(e.CajeroAyer, 100m);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await AjustarAsync(e.Admin, pedidoId, pagoId, Cuerpo(hoy.Id))).StatusCode);
    }

    [Fact]
    public async Task Mismo_metodo_o_monto_mayor_422()
    {
        var e = await PrepararAsync();
        var p = await PagoDeTurnoCerradoAsync(e);

        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await AjustarAsync(e.Admin, p.PedidoId, p.PagoId, Cuerpo(p.TurnoHoy, "Efectivo"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await AjustarAsync(e.Admin, p.PedidoId, p.PagoId, Cuerpo(p.TurnoHoy, monto: 60.01m))).StatusCode);
    }

    // ---------- RN-132: dónde se anota ----------

    [Fact]
    public async Task Turno_destino_cerrado_422_de_otro_local_404_y_sin_turno_422()
    {
        var e = await PrepararAsync();
        var p = await PagoDeTurnoCerradoAsync(e);
        var otroLocal = await api.CrearLocalAsync();
        var turnoAjeno = await AbrirTurnoAsync(await PersonalDeAsync("Cajero", otroLocal));

        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await AjustarAsync(e.Admin, p.PedidoId, p.PagoId, Cuerpo(p.TurnoAyer))).StatusCode); // cerrado
        Assert.Equal(HttpStatusCode.NotFound,
            (await AjustarAsync(e.Admin, p.PedidoId, p.PagoId, Cuerpo(turnoAjeno.Id))).StatusCode); // de otro local
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await AjustarAsync(e.Admin, p.PedidoId, p.PagoId, Cuerpo(null))).StatusCode); // el admin no tiene turno
    }

    // ---------- RN-130: 409 ----------

    [Fact]
    public async Task Segundo_ajuste_409()
    {
        var e = await PrepararAsync();
        var p = await PagoDeTurnoCerradoAsync(e);
        await AjustarOkAsync(e.Admin, p.PedidoId, p.PagoId, Cuerpo(p.TurnoHoy, "Tarjeta", 20m));

        Assert.Equal(HttpStatusCode.Conflict,
            (await AjustarAsync(e.Admin, p.PedidoId, p.PagoId, Cuerpo(p.TurnoHoy, "Yape", 40m))).StatusCode);
    }

    // ---------- Forma, permiso y alcance: 400, 403, 404 ----------

    [Fact]
    public async Task Sin_motivo_o_monto_cero_400()
    {
        var e = await PrepararAsync();
        var p = await PagoDeTurnoCerradoAsync(e);

        Assert.Equal(HttpStatusCode.BadRequest, (await AjustarAsync(e.Admin, p.PedidoId, p.PagoId, Cuerpo(p.TurnoHoy, motivo: " "))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AjustarAsync(e.Admin, p.PedidoId, p.PagoId, Cuerpo(p.TurnoHoy, monto: 0m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await AjustarAsync(e.Admin, p.PedidoId, p.PagoId, new { turnoCajaId = p.TurnoHoy, monto = 60m, motivo = Motivo })).StatusCode);
    }

    [Fact]
    public async Task Cajero_sin_permiso_403()
    {
        var e = await PrepararAsync();
        var p = await PagoDeTurnoCerradoAsync(e);

        Assert.Equal(HttpStatusCode.Forbidden, (await AjustarAsync(e.CajeroHoy, p.PedidoId, p.PagoId, Cuerpo(p.TurnoHoy))).StatusCode);
    }

    [Fact]
    public async Task Pago_inexistente_404_y_pedido_de_otro_local_404()
    {
        var e = await PrepararAsync();
        var p = await PagoDeTurnoCerradoAsync(e);
        var adminDeOtroLocal = await PersonalDeAsync("Administrador de local", await api.CrearLocalAsync());

        Assert.Equal(HttpStatusCode.NotFound, (await AjustarAsync(e.Admin, p.PedidoId, Guid.NewGuid(), Cuerpo(p.TurnoHoy))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AjustarAsync(adminDeOtroLocal, p.PedidoId, p.PagoId, Cuerpo(p.TurnoHoy))).StatusCode);
    }
}