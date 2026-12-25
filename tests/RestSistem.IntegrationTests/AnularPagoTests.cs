using System.Net;
using System.Net.Http.Json;

using RestSistem.Application.Caja;
using RestSistem.Application.Categorias;
using RestSistem.Application.Mesas;
using RestSistem.Application.Pedidos;
using RestSistem.Application.Productos;
using RestSistem.Application.Reportes;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// CU-62 Anular un pago · RN-124 (turno abierto, sin comprobante vigente, una sola vez) · RN-125 (no se borra y deja de
/// contar: cuenta, pedido, esperado del turno y reportes) · RN-64 (la mesa) · RN-86 (el turno del pago).
/// Cada test usa un local NUEVO con su propio personal.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class AnularPagoTests(ApiFactory api)
{
    private const string Motivo = "Monto mal digitado";

    /// <summary>Un local con un lomo (60) y una gaseosa (5), sin cocina; la mesa 1; cajero con turno abierto (100).</summary>
    private sealed record Escenario(
        Guid LocalId, HttpClient SuperAdmin, HttpClient Cajero, HttpClient Mesero, HttpClient Admin,
        Guid Lomo, Guid Gaseosa, MesaDto Mesa);

    private async Task<HttpClient> PersonalDeAsync(string rol, Guid localId) =>
        await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync(rol, localId), ApiFactory.PasswordPersonal);

    private async Task<Escenario> PrepararAsync()
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync();

        var categoria = (await (await superAdmin.PostAsJsonAsync("/api/categorias", new { nombre = Json.Unico("Anular") }))
            .Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones))!;
        var lomo = await PublicarAsync(superAdmin, categoria.Id, localId, "Lomo", 60m);
        var gaseosa = await PublicarAsync(superAdmin, categoria.Id, localId, "Gaseosa", 5m);

        var admin = await PersonalDeAsync("Administrador de local", localId);
        var mesa = (await (await admin.PostAsJsonAsync("/api/mesas", new { numero = 1, capacidad = 4 }))
            .Content.ReadFromJsonAsync<MesaDto>(Json.Opciones))!;

        var cajero = await PersonalDeAsync("Cajero", localId);
        Assert.Equal(HttpStatusCode.Created, (await cajero.PostAsJsonAsync("/api/caja/turnos", new { montoInicial = 100m })).StatusCode);

        return new Escenario(localId, superAdmin, cajero, await PersonalDeAsync("Mesero", localId), admin, lomo, gaseosa, mesa);
    }

    private static async Task<Guid> PublicarAsync(HttpClient superAdmin, Guid categoriaId, Guid localId, string nombre, decimal precio)
    {
        var producto = (await (await superAdmin.PostAsJsonAsync("/api/productos",
                new { categoriaId, nombre = Json.Unico(nombre), precioBase = precio, requiereCocina = false }))
            .Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones))!;
        (await superAdmin.PutAsJsonAsync($"/api/productos/{producto.Id}/locales/{localId}", new { anterior = (object?)null })).EnsureSuccessStatusCode();
        return producto.Id;
    }

    /// <summary>Un pedido PorCobrar con ese plato: de salón si se da la mesa; si no, para llevar.</summary>
    private static async Task<PedidoDto> PorCobrarAsync(Escenario e, Guid producto, Guid? mesaId = null)
    {
        var detalles = new[] { new { productoId = producto } };
        var resp = await e.Mesero.PostAsJsonAsync("/api/pedidos",
            mesaId is null ? new { tipo = "ParaLlevar", detalles } : (object)new { tipo = "Salon", mesaId, detalles }, Json.Opciones);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var pedido = (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
        (await e.Mesero.PostAsync($"/api/pedidos/{pedido.Id}/pedir-cuenta", null)).EnsureSuccessStatusCode();
        return pedido;
    }

    /// <summary>Paga y devuelve el pago recién registrado (el último de la cuenta 1).</summary>
    private static async Task<PagoDto> PagarAsync(Escenario e, Guid pedidoId, decimal monto, string metodo = "Efectivo")
    {
        var resp = await e.Cajero.PostAsJsonAsync($"/api/pedidos/{pedidoId}/pagos", new { metodo, monto }, Json.Opciones);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var cuentas = (await resp.Content.ReadFromJsonAsync<CuentasDelPedidoDto>(Json.Opciones))!;
        return cuentas.Cuentas[0].Pagos.OrderBy(p => p.CreadoEn).Last();
    }

    private static Task<HttpResponseMessage> AnularAsync(HttpClient cliente, Guid pedidoId, Guid pagoId, object? cuerpo = null) =>
        cliente.PostAsJsonAsync($"/api/pedidos/{pedidoId}/pagos/{pagoId}/anular", cuerpo ?? new { motivo = Motivo }, Json.Opciones);

    private static async Task<CuentasDelPedidoDto> AnularOkAsync(HttpClient cliente, Guid pedidoId, Guid pagoId)
    {
        var resp = await AnularAsync(cliente, pedidoId, pagoId);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<CuentasDelPedidoDto>(Json.Opciones))!;
    }

    private static async Task<CuentasDelPedidoDto> CuentasAsync(HttpClient cliente, Guid pedidoId) =>
        (await cliente.GetFromJsonAsync<CuentasDelPedidoDto>($"/api/pedidos/{pedidoId}/cuentas", Json.Opciones))!;

    // ---------- CU-62: camino feliz · RN-125 ----------

    [Fact]
    public async Task Anular_pago_200_deja_saldo_y_el_pedido_vuelve_a_por_cobrar()
    {
        var e = await PrepararAsync();
        var pedido = await PorCobrarAsync(e, e.Lomo, e.Mesa.Id);
        var pago = await PagarAsync(e, pedido.Id, 60m);
        Assert.False((await e.Mesero.GetFromJsonAsync<MesaDto>($"/api/mesas/{e.Mesa.Id}", Json.Opciones))!.Ocupada);

        var cuentas = await AnularOkAsync(e.Admin, pedido.Id, pago.Id);

        Assert.Equal(EstadoPedido.PorCobrar, cuentas.Estado);
        Assert.Equal(0m, cuentas.Pagado);
        Assert.Equal(60m, cuentas.Saldo);
        var cuenta = Assert.Single(cuentas.Cuentas);
        Assert.Equal(EstadoCuenta.Pendiente, cuenta.Estado);
        var anulado = Assert.Single(cuenta.Pagos); // RN-125: no se borra
        Assert.NotNull(anulado.AnuladoEn);
        Assert.Equal(Motivo, anulado.MotivoAnulacion);
        Assert.True((await e.Mesero.GetFromJsonAsync<MesaDto>($"/api/mesas/{e.Mesa.Id}", Json.Opciones))!.Ocupada);

        // El pago se registra de nuevo, bien, y el pedido vuelve a Pagado.
        await PagarAsync(e, pedido.Id, 60m, "Yape");
        var final = await CuentasAsync(e.Cajero, pedido.Id);
        Assert.Equal(EstadoPedido.Pagado, final.Estado);
        Assert.Equal(60m, final.Pagado);
        Assert.Equal(2, final.Cuentas[0].Pagos.Count);
    }

    [Fact]
    public async Task Anular_un_pago_parcial_deja_el_pedido_por_cobrar_con_su_saldo()
    {
        var e = await PrepararAsync();
        var pedido = await PorCobrarAsync(e, e.Lomo);
        var pago = await PagarAsync(e, pedido.Id, 20m);

        var cuentas = await AnularOkAsync(e.Admin, pedido.Id, pago.Id);

        Assert.Equal(EstadoPedido.PorCobrar, cuentas.Estado);
        Assert.Equal(60m, cuentas.Saldo);
    }

    // ---------- RN-124: 422 ----------

    [Fact]
    public async Task Anular_con_turno_cerrado_422()
    {
        var e = await PrepararAsync();
        var pedido = await PorCobrarAsync(e, e.Lomo);
        var pago = await PagarAsync(e, pedido.Id, 60m);
        (await e.Cajero.PostAsJsonAsync("/api/caja/turnos/actual/cerrar", new { montoDeclarado = 160m })).EnsureSuccessStatusCode();

        var resp = await AnularAsync(e.Admin, pedido.Id, pago.Id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Null(Assert.Single((await CuentasAsync(e.Admin, pedido.Id)).Cuentas[0].Pagos).AnuladoEn);
    }

    [Fact]
    public async Task Cuenta_con_comprobante_422()
    {
        var e = await PrepararAsync();
        var serie = "P" + Guid.NewGuid().ToString("N")[..3].ToUpperInvariant();
        Assert.Equal(HttpStatusCode.Created,
            (await e.SuperAdmin.PostAsJsonAsync($"/api/locales/{e.LocalId}/series", new { tipo = "NotaVenta", serie })).StatusCode);
        var pedido = await PorCobrarAsync(e, e.Gaseosa);
        var pago = await PagarAsync(e, pedido.Id, 5m);
        Assert.Equal(HttpStatusCode.Created, (await e.Cajero.PostAsJsonAsync(
            $"/api/pedidos/{pedido.Id}/cuentas/1/comprobantes", new { tipo = "NotaVenta" }, Json.Opciones)).StatusCode);

        var resp = await AnularAsync(e.Admin, pedido.Id, pago.Id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains("comprobante vigente", await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Anular_dos_veces_422()
    {
        var e = await PrepararAsync();
        var pedido = await PorCobrarAsync(e, e.Lomo);
        var pago = await PagarAsync(e, pedido.Id, 20m);
        await AnularOkAsync(e.Admin, pedido.Id, pago.Id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await AnularAsync(e.Admin, pedido.Id, pago.Id)).StatusCode);
    }

    // ---------- RN-64: 409 ----------

    [Fact]
    public async Task Mesa_ocupada_por_otro_pedido_409()
    {
        var e = await PrepararAsync();
        var viejo = await PorCobrarAsync(e, e.Lomo, e.Mesa.Id);
        var pago = await PagarAsync(e, viejo.Id, 60m); // Pagado: la mesa queda libre
        await PorCobrarAsync(e, e.Gaseosa, e.Mesa.Id); // otro cliente ya se sentó

        var resp = await AnularAsync(e.Admin, viejo.Id, pago.Id);

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        var cuentas = await CuentasAsync(e.Admin, viejo.Id);
        Assert.Equal(EstadoPedido.Pagado, cuentas.Estado); // no se guardó nada
        Assert.Null(cuentas.Cuentas[0].Pagos[0].AnuladoEn);
    }

    // ---------- Forma, permiso y alcance: 400, 403, 404 ----------

    [Fact]
    public async Task Sin_motivo_400()
    {
        var e = await PrepararAsync();
        var pedido = await PorCobrarAsync(e, e.Lomo);
        var pago = await PagarAsync(e, pedido.Id, 20m);

        Assert.Equal(HttpStatusCode.BadRequest, (await AnularAsync(e.Admin, pedido.Id, pago.Id, new { motivo = "  " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AnularAsync(e.Admin, pedido.Id, pago.Id, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await AnularAsync(e.Admin, pedido.Id, pago.Id, new { motivo = new string('x', Pago.MotivoAnulacionMaxLength + 1) })).StatusCode);
    }

    [Fact]
    public async Task Cajero_sin_permiso_403()
    {
        var e = await PrepararAsync();
        var pedido = await PorCobrarAsync(e, e.Lomo);
        var pago = await PagarAsync(e, pedido.Id, 20m);

        // El cajero registra pagos, pero anularlos es de un administrador (pagos.anular).
        Assert.Equal(HttpStatusCode.Forbidden, (await AnularAsync(e.Cajero, pedido.Id, pago.Id)).StatusCode);
    }

    [Fact]
    public async Task Pago_inexistente_404_y_pedido_de_otro_local_404()
    {
        var e = await PrepararAsync();
        var pedido = await PorCobrarAsync(e, e.Lomo);
        var pago = await PagarAsync(e, pedido.Id, 20m);
        var adminDeOtroLocal = await PersonalDeAsync("Administrador de local", await api.CrearLocalAsync());

        Assert.Equal(HttpStatusCode.NotFound, (await AnularAsync(e.Admin, pedido.Id, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AnularAsync(adminDeOtroLocal, pedido.Id, pago.Id)).StatusCode);
    }

    // ---------- RN-125: deja de contar en el turno y en los reportes ----------

    [Fact]
    public async Task Pago_anulado_no_cuenta_en_el_esperado_del_turno()
    {
        var e = await PrepararAsync(); // turno con 100 iniciales
        var pedido = await PorCobrarAsync(e, e.Lomo);
        var malo = await PagarAsync(e, pedido.Id, 60m);           // efectivo por error
        await AnularOkAsync(e.Admin, pedido.Id, malo.Id);
        await PagarAsync(e, pedido.Id, 60m, "Tarjeta");          // el bueno

        var turno = (await e.Cajero.GetFromJsonAsync<TurnoDto>("/api/caja/turnos/actual", Json.Opciones))!;
        Assert.Equal(100m, turno.EfectivoEsperado);               // el efectivo anulado no entró a la caja
        Assert.Equal(60m, turno.TotalCobrado);
        var porMetodo = Assert.Single(turno.TotalesPorMetodo);
        Assert.Equal(MetodoPago.Tarjeta, porMetodo.Metodo);
        Assert.Equal(1, porMetodo.Pagos);

        var cerrado = (await (await e.Cajero.PostAsJsonAsync("/api/caja/turnos/actual/cerrar", new { montoDeclarado = 100m }))
            .Content.ReadFromJsonAsync<TurnoDto>(Json.Opciones))!;
        Assert.Equal(100m, cerrado.EfectivoEsperado);
        Assert.Equal(0m, cerrado.Diferencia);
    }

    [Fact]
    public async Task Reportes_cuadran_con_un_pago_anulado()
    {
        var e = await PrepararAsync();
        var pedido = await PorCobrarAsync(e, e.Lomo);
        var malo = await PagarAsync(e, pedido.Id, 60m);
        await AnularOkAsync(e.Admin, pedido.Id, malo.Id);
        await PagarAsync(e, pedido.Id, 60m, "Yape");

        var ventas = (await e.Admin.GetFromJsonAsync<ResumenVentasDto>("/api/reportes/ventas", Json.Opciones))!;

        Assert.Equal(60m, ventas.Total);
        var yape = Assert.Single(ventas.PorMetodo);               // el efectivo anulado no es venta
        Assert.Equal(MetodoPago.Yape, yape.Metodo);
        Assert.Equal(1, yape.Pagos);
        Assert.Equal(ventas.Total, ventas.PorMetodo.Sum(m => m.Total)); // RN-98: las secciones cuadran
    }
}