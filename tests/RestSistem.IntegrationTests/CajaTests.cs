using System.Net;
using System.Net.Http.Json;
using System.Text;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Caja;
using RestSistem.Application.Categorias;
using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Models;
using RestSistem.Application.Mesas;
using RestSistem.Application.Pedidos;
using RestSistem.Application.Productos;
using RestSistem.Domain.Entities;
using RestSistem.Infrastructure.Persistence;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// Turnos: CU-29 Abrir · CU-46 Ver mi turno · CU-30 Cerrar · CU-31 Ver cierres · RN-42, RN-44, RN-86.
/// Cobro: CU-28 Dividir · CU-47 Ver cuentas · CU-32 Pagar · RN-37 a RN-43, RN-81 a RN-85.
/// Cada test usa un local NUEVO con su propio personal.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class CajaTests(ApiFactory api)
{
    private const string Turnos = "/api/caja/turnos";

    /// <summary>Un local con un lomo (60), una cerveza (10) y una gaseosa (5), todo sin cocina; la mesa 1 y su personal.</summary>
    private sealed record Escenario(
        Guid LocalId, HttpClient Cajero, HttpClient Mesero, HttpClient Cocinero, HttpClient Admin,
        Guid Lomo, Guid Cerveza, Guid Gaseosa, MesaDto Mesa);

    private async Task<HttpClient> PersonalDeAsync(string rol, Guid localId) =>
        await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync(rol, localId), ApiFactory.PasswordPersonal);

    private async Task<Escenario> PrepararAsync(bool deliveryHabilitado = false)
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync(deliveryHabilitado);

        var categoria = (await (await superAdmin.PostAsJsonAsync("/api/categorias", new { nombre = Json.Unico("Caja") }))
            .Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones))!;
        var lomo = await PublicarAsync(superAdmin, categoria.Id, localId, "Lomo", 60m);
        var cerveza = await PublicarAsync(superAdmin, categoria.Id, localId, "Cerveza", 10m);
        var gaseosa = await PublicarAsync(superAdmin, categoria.Id, localId, "Gaseosa", 5m);

        var admin = await PersonalDeAsync("Administrador de local", localId);
        var mesa = (await (await admin.PostAsJsonAsync("/api/mesas", new { numero = 1, capacidad = 4 }))
            .Content.ReadFromJsonAsync<MesaDto>(Json.Opciones))!;

        return new Escenario(localId, await PersonalDeAsync("Cajero", localId), await PersonalDeAsync("Mesero", localId),
            await PersonalDeAsync("Cocinero", localId), admin, lomo, cerveza, gaseosa, mesa);
    }

    private static async Task<Guid> PublicarAsync(HttpClient superAdmin, Guid categoriaId, Guid localId, string nombre, decimal precio)
    {
        var producto = (await (await superAdmin.PostAsJsonAsync("/api/productos",
                new { categoriaId, nombre = Json.Unico(nombre), precioBase = precio, requiereCocina = false }))
            .Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones))!;
        (await superAdmin.PutAsJsonAsync($"/api/productos/{producto.Id}/locales/{localId}", new { anterior = (object?)null })).EnsureSuccessStatusCode();
        return producto.Id;
    }

    /// <summary>Un pedido Para llevar con esos platos (cantidad 1 salvo que se repitan), ya PorCobrar.</summary>
    private static async Task<PedidoDto> PorCobrarAsync(HttpClient mesero, object detalles, Guid? mesaId = null)
    {
        var resp = await mesero.PostAsJsonAsync("/api/pedidos",
            mesaId is null ? new { tipo = "ParaLlevar", detalles } : (object)new { tipo = "Salon", mesaId, detalles }, Json.Opciones);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var pedido = (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
        (await mesero.PostAsync($"/api/pedidos/{pedido.Id}/pedir-cuenta", null)).EnsureSuccessStatusCode();
        return pedido;
    }

    private static Task<PedidoDto> PorCobrarAsync(Escenario e, params Guid[] productos) =>
        PorCobrarAsync(e.Mesero, productos.Select(p => new { productoId = p }).ToArray());

    private static async Task<TurnoDto> AbrirTurnoAsync(HttpClient cajero, decimal montoInicial = 100m)
    {
        var resp = await cajero.PostAsJsonAsync(Turnos, new { montoInicial });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<TurnoDto>(Json.Opciones))!;
    }

    private static Task<HttpResponseMessage> PagarAsync(HttpClient cajero, Guid pedidoId, object cuerpo) =>
        cajero.PostAsJsonAsync($"/api/pedidos/{pedidoId}/pagos", cuerpo, Json.Opciones);

    private static async Task<CuentasDelPedidoDto> PagarOkAsync(HttpClient cajero, Guid pedidoId, object cuerpo)
    {
        var resp = await PagarAsync(cajero, pedidoId, cuerpo);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<CuentasDelPedidoDto>(Json.Opciones))!;
    }

    private static Task<HttpResponseMessage> DividirAsync(HttpClient cliente, Guid pedidoId, object cuerpo) =>
        cliente.PutAsJsonAsync($"/api/pedidos/{pedidoId}/division", cuerpo, Json.Opciones);

    private static async Task<CuentasDelPedidoDto> LeerCuentasAsync(HttpResponseMessage resp)
    {
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<CuentasDelPedidoDto>(Json.Opciones))!;
    }

    // ---------- CU-29: abrir · RN-42 ----------

    [Fact]
    public async Task Abrir_turno_201()
    {
        var e = await PrepararAsync();
        var resp = await e.Cajero.PostAsJsonAsync(Turnos, new { montoInicial = 150.50m });

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var turno = (await resp.Content.ReadFromJsonAsync<TurnoDto>(Json.Opciones))!;
        Assert.True(turno.Abierto);
        Assert.Equal(150.50m, turno.MontoInicial);
        Assert.Equal(150.50m, turno.EfectivoEsperado);
        Assert.Empty(turno.TotalesPorMetodo);
    }

    [Fact]
    public async Task Segundo_turno_abierto_409()
    {
        var e = await PrepararAsync();
        await AbrirTurnoAsync(e.Cajero);
        Assert.Equal(HttpStatusCode.Conflict, (await e.Cajero.PostAsJsonAsync(Turnos, new { montoInicial = 10m })).StatusCode);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"montoInicial":-1}""")]
    [InlineData("""{"montoInicial":10.555}""")]
    public async Task Monto_inicial_invalido_400(string cuerpo)
    {
        var e = await PrepararAsync();
        var resp = await e.Cajero.PostAsync(Turnos, new StringContent(cuerpo, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Mesero_no_abre_caja_403_y_sin_local_403()
    {
        var e = await PrepararAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Mesero.PostAsJsonAsync(Turnos, new { montoInicial = 10m })).StatusCode);

        var superAdminSinLocal = await api.CrearClienteAutenticadoAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await superAdminSinLocal.PostAsJsonAsync(Turnos, new { montoInicial = 10m })).StatusCode);
    }

    // ---------- CU-46 y CU-30: mi turno y cerrar · RN-44 ----------

    [Fact]
    public async Task Mi_turno_muestra_totales_y_esperado()
    {
        var e = await PrepararAsync();
        await AbrirTurnoAsync(e.Cajero, 100m);
        var pedido = await PorCobrarAsync(e, e.Lomo, e.Cerveza); // 70
        await PagarOkAsync(e.Cajero, pedido.Id, new { metodo = "Efectivo", monto = 30m });
        await PagarOkAsync(e.Cajero, pedido.Id, new { metodo = "Yape", monto = 40m, referencia = "OP-123" });

        var turno = (await e.Cajero.GetFromJsonAsync<TurnoDto>($"{Turnos}/actual", Json.Opciones))!;

        Assert.Equal(70m, turno.TotalCobrado);
        Assert.Equal(130m, turno.EfectivoEsperado); // 100 + 30 en efectivo; el Yape no está en la caja
        Assert.Equal(30m, turno.TotalesPorMetodo.Single(t => t.Metodo == MetodoPago.Efectivo).Total);
        Assert.Equal(40m, turno.TotalesPorMetodo.Single(t => t.Metodo == MetodoPago.Yape).Total);
    }

    [Fact]
    public async Task Sin_turno_abierto_404()
    {
        var e = await PrepararAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await e.Cajero.GetAsync($"{Turnos}/actual")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await e.Cajero.PostAsJsonAsync($"{Turnos}/actual/cerrar", new { montoDeclarado = 0m })).StatusCode);
    }

    [Fact]
    public async Task Cerrar_turno_calcula_esperado_y_diferencia()
    {
        var e = await PrepararAsync();
        await AbrirTurnoAsync(e.Cajero, 100m);
        var pedido = await PorCobrarAsync(e, e.Lomo, e.Cerveza); // 70
        await PagarOkAsync(e.Cajero, pedido.Id, new { metodo = "Efectivo", monto = 50m });
        await PagarOkAsync(e.Cajero, pedido.Id, new { metodo = "Tarjeta", monto = 20m });

        var resp = await e.Cajero.PostAsJsonAsync($"{Turnos}/actual/cerrar", new { montoDeclarado = 145m, observaciones = "Faltan 5" });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var cerrado = (await resp.Content.ReadFromJsonAsync<TurnoDto>(Json.Opciones))!;
        Assert.False(cerrado.Abierto);
        Assert.Equal(150m, cerrado.EfectivoEsperado); // solo el efectivo cuenta
        Assert.Equal(145m, cerrado.MontoDeclarado);
        Assert.Equal(-5m, cerrado.Diferencia);

        // Cerrado, ya no tiene turno: puede abrir otro.
        await AbrirTurnoAsync(e.Cajero, 50m);
    }

    [Fact]
    public async Task Cobrar_con_turno_cerrado_422()
    {
        var e = await PrepararAsync();
        await api.CrearCajaAsync(e.LocalId); // la de otro cajero: solo permite abrir pedidos (RN-152)
        await AbrirTurnoAsync(e.Cajero);
        (await e.Cajero.PostAsJsonAsync($"{Turnos}/actual/cerrar", new { montoDeclarado = 100m })).EnsureSuccessStatusCode();
        var pedido = await PorCobrarAsync(e, e.Gaseosa);

        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await PagarAsync(e.Cajero, pedido.Id, new { metodo = "Efectivo", monto = 5m })).StatusCode);
    }

    // ---------- CU-31: cierres ----------

    [Fact]
    public async Task Ver_cierres_del_local_con_totales_por_metodo()
    {
        var e = await PrepararAsync();
        var turno = await AbrirTurnoAsync(e.Cajero, 20m);
        var pedido = await PorCobrarAsync(e, e.Lomo);
        await PagarOkAsync(e.Cajero, pedido.Id, new { metodo = "Plin", monto = 60m });

        var lista = (await e.Admin.GetFromJsonAsync<ResultadoPaginado<TurnoResumenDto>>($"{Turnos}?abiertos=true", Json.Opciones))!;
        var fila = Assert.Single(lista.Items);
        Assert.Equal(turno.Id, fila.Id);
        Assert.Equal(60m, fila.TotalCobrado);
        Assert.Equal(20m, fila.EfectivoEsperado);

        var detalle = (await e.Admin.GetFromJsonAsync<TurnoDto>($"{Turnos}/{turno.Id}", Json.Opciones))!;
        Assert.Equal(MetodoPago.Plin, Assert.Single(detalle.TotalesPorMetodo).Metodo);

        var hoy = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Lima")));
        var deHoy = (await e.Admin.GetFromJsonAsync<ResultadoPaginado<TurnoResumenDto>>($"{Turnos}?fecha={hoy:yyyy-MM-dd}", Json.Opciones))!;
        Assert.Contains(deHoy.Items, t => t.Id == turno.Id);
    }

    [Fact]
    public async Task Cajero_no_ve_cierres_403_y_turno_de_otro_local_404()
    {
        var e = await PrepararAsync();
        var otro = await PrepararAsync();
        var ajeno = await AbrirTurnoAsync(otro.Cajero);

        Assert.Equal(HttpStatusCode.Forbidden, (await e.Cajero.GetAsync(Turnos)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await e.Admin.GetAsync($"{Turnos}/{ajeno.Id}")).StatusCode);
    }

    [Fact]
    public async Task Cajeros_con_turnos_del_local()
    {
        var e = await PrepararAsync();
        var otro = await PrepararAsync();
        await AbrirTurnoAsync(otro.Cajero);
        Assert.Empty((await e.Admin.GetFromJsonAsync<List<CajeroDto>>($"{Turnos}/cajeros", Json.Opciones))!);

        // Dos turnos del mismo cajero: sale una vez, y el filtro acepta su id.
        await AbrirTurnoAsync(e.Cajero);
        (await e.Cajero.PostAsJsonAsync($"{Turnos}/actual/cerrar", new { montoDeclarado = 0m })).EnsureSuccessStatusCode();
        var turno = await AbrirTurnoAsync(e.Cajero);

        var cajero = Assert.Single((await e.Admin.GetFromJsonAsync<List<CajeroDto>>($"{Turnos}/cajeros", Json.Opciones))!);
        Assert.Equal(new CajeroDto(turno.CajeroId, turno.Cajero), cajero);
        var suyos = (await e.Admin.GetFromJsonAsync<ResultadoPaginado<TurnoResumenDto>>($"{Turnos}?cajeroId={cajero.Id}", Json.Opciones))!;
        Assert.Equal(2, suyos.Total);

        Assert.Equal(HttpStatusCode.Forbidden, (await e.Cajero.GetAsync($"{Turnos}/cajeros")).StatusCode);
    }

    // ---------- CU-28: dividir · RN-37, RN-40, RN-41 ----------

    [Fact]
    public async Task Dividir_en_partes_iguales_200()
    {
        var e = await PrepararAsync();
        await api.CrearCajaAsync(e.LocalId); // la de otro cajero: solo permite abrir pedidos (RN-152)
        var pedido = await PorCobrarAsync(e, e.Lomo, e.Cerveza); // 70

        var cuentas = await LeerCuentasAsync(await DividirAsync(e.Mesero, pedido.Id, new { modo = "PartesIguales", partes = 3 }));

        Assert.Equal(ModoDivision.PartesIguales, cuentas.Modo);
        Assert.Equal([23.33m, 23.33m, 23.34m], cuentas.Cuentas.Select(c => c.Monto));
        Assert.Equal(70m, cuentas.Saldo);
    }

    [Fact]
    public async Task Dividir_por_items_200()
    {
        var e = await PrepararAsync();
        await api.CrearCajaAsync(e.LocalId); // la de otro cajero: solo permite abrir pedidos (RN-152)
        var pedido = await PorCobrarAsync(e.Mesero, new[] { new { productoId = e.Cerveza, cantidad = 3 }, new { productoId = e.Lomo, cantidad = 1 } });
        var cervezas = pedido.Detalles.Single(d => d.ProductoId == e.Cerveza).Id;
        var lomo = pedido.Detalles.Single(d => d.ProductoId == e.Lomo).Id;

        var cuentas = await LeerCuentasAsync(await DividirAsync(e.Mesero, pedido.Id, new
        {
            modo = "PorItems",
            cuentas = new object[]
            {
                new { etiqueta = "Ana", items = new[] { new { detalleId = lomo, cantidad = 1 }, new { detalleId = cervezas, cantidad = 1 } } },
                new { etiqueta = "Luis", items = new[] { new { detalleId = cervezas, cantidad = 2 } } },
            },
        }));

        Assert.Equal(70m, cuentas.Cuentas[0].Monto);
        Assert.Equal(20m, cuentas.Cuentas[1].Monto);
        Assert.Equal("Ana", cuentas.Cuentas[0].Etiqueta);
        Assert.Equal(2, cuentas.Cuentas[0].Items.Count);
        Assert.Contains("Cerveza", cuentas.Cuentas[1].Items.Single().Producto);
    }

    [Fact]
    public async Task Montos_que_no_suman_el_total_422()
    {
        var e = await PrepararAsync();
        await api.CrearCajaAsync(e.LocalId); // la de otro cajero: solo permite abrir pedidos (RN-152)
        var pedido = await PorCobrarAsync(e, e.Lomo); // 60
        var resp = await DividirAsync(e.Mesero, pedido.Id,
            new { modo = "Montos", cuentas = new[] { new { monto = 30m }, new { monto = 20m } } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Division_con_forma_invalida_400()
    {
        var e = await PrepararAsync();
        await api.CrearCajaAsync(e.LocalId); // la de otro cajero: solo permite abrir pedidos (RN-152)
        var pedido = await PorCobrarAsync(e, e.Lomo);
        Assert.Equal(HttpStatusCode.BadRequest, (await DividirAsync(e.Mesero, pedido.Id, new { modo = "PartesIguales" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await DividirAsync(e.Mesero, pedido.Id, new { modo = "Montos" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await DividirAsync(e.Mesero, pedido.Id, new { modo = "PartesIguales", partes = 1 })).StatusCode);
    }

    [Fact]
    public async Task Dividir_pedido_abierto_422_y_con_pagos_422()
    {
        var e = await PrepararAsync();
        await api.CrearCajaAsync(e.LocalId); // la de otro cajero: solo permite abrir pedidos (RN-152)
        var abierto = (await (await e.Mesero.PostAsJsonAsync("/api/pedidos",
                new { tipo = "ParaLlevar", detalles = new[] { new { productoId = e.Lomo } } }, Json.Opciones))
            .Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await DividirAsync(e.Mesero, abierto.Id, new { modo = "Unica" })).StatusCode);

        await AbrirTurnoAsync(e.Cajero);
        var conPago = await PorCobrarAsync(e, e.Lomo);
        await PagarOkAsync(e.Cajero, conPago.Id, new { metodo = "Efectivo", monto = 10m });
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await DividirAsync(e.Mesero, conPago.Id, new { modo = "PartesIguales", partes = 2 })).StatusCode);
    }

    [Fact]
    public async Task Deshacer_division_200_y_libera_el_total()
    {
        var e = await PrepararAsync();
        await api.CrearCajaAsync(e.LocalId); // la de otro cajero: solo permite abrir pedidos (RN-152)
        var pedido = await PorCobrarAsync(e, e.Lomo);
        (await DividirAsync(e.Mesero, pedido.Id, new { modo = "PartesIguales", partes = 2 })).EnsureSuccessStatusCode();

        // RN-85: dividido, el total está congelado.
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await e.Admin.PutAsJsonAsync($"/api/pedidos/{pedido.Id}/descuento", new { monto = 10m })).StatusCode);

        var sinDividir = await LeerCuentasAsync(await e.Mesero.DeleteAsync($"/api/pedidos/{pedido.Id}/division"));
        Assert.Empty(sinDividir.Cuentas);

        (await e.Admin.PutAsJsonAsync($"/api/pedidos/{pedido.Id}/descuento", new { monto = 10m })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Cocinero_no_divide_403_y_pedido_ajeno_404()
    {
        var e = await PrepararAsync();
        await api.CrearCajaAsync(e.LocalId); // la de otro cajero: solo permite abrir pedidos (RN-152)
        var pedido = await PorCobrarAsync(e, e.Lomo);
        Assert.Equal(HttpStatusCode.Forbidden, (await DividirAsync(e.Cocinero, pedido.Id, new { modo = "Unica" })).StatusCode);

        // RN-32: otro mesero no ve este pedido (ni sus cuentas).
        var otroMesero = await PersonalDeAsync("Mesero", e.LocalId);
        Assert.Equal(HttpStatusCode.NotFound, (await DividirAsync(otroMesero, pedido.Id, new { modo = "Unica" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otroMesero.GetAsync($"/api/pedidos/{pedido.Id}/cuentas")).StatusCode);
    }

    // ---------- CU-47 y CU-32: ver cuentas y pagar · RN-39, RN-43, RN-81 a RN-84 ----------

    [Fact]
    public async Task Ver_cuentas_con_pagos_y_saldo()
    {
        var e = await PrepararAsync();
        await AbrirTurnoAsync(e.Cajero);
        var pedido = await PorCobrarAsync(e, e.Lomo, e.Cerveza); // 70

        var antes = (await e.Mesero.GetFromJsonAsync<CuentasDelPedidoDto>($"/api/pedidos/{pedido.Id}/cuentas", Json.Opciones))!;
        Assert.Empty(antes.Cuentas);
        Assert.Equal(70m, antes.Saldo);

        await PagarOkAsync(e.Cajero, pedido.Id, new { metodo = "Tarjeta", monto = 25m, referencia = "VISA 1234" });

        var despues = (await e.Mesero.GetFromJsonAsync<CuentasDelPedidoDto>($"/api/pedidos/{pedido.Id}/cuentas", Json.Opciones))!;
        var cuenta = Assert.Single(despues.Cuentas); // RN-39: la cuenta Unica nació con el pago
        Assert.Equal(25m, cuenta.Pagado);
        Assert.Equal(45m, cuenta.Saldo);
        Assert.Equal("VISA 1234", Assert.Single(cuenta.Pagos).Referencia);
        Assert.Equal(45m, despues.Saldo);
    }

    [Fact]
    public async Task Pagar_todo_pasa_a_Pagado_y_libera_la_mesa()
    {
        var e = await PrepararAsync();
        await AbrirTurnoAsync(e.Cajero);
        var pedido = await PorCobrarAsync(e.Mesero, new[] { new { productoId = e.Lomo } }, e.Mesa.Id);

        var cuentas = await PagarOkAsync(e.Cajero, pedido.Id, new { metodo = "Efectivo", monto = 60m });

        Assert.Equal(EstadoPedido.Pagado, cuentas.Estado);
        Assert.Equal(EstadoCuenta.Pagada, Assert.Single(cuentas.Cuentas).Estado);
        var mesa = (await e.Mesero.GetFromJsonAsync<MesaDto>($"/api/mesas/{e.Mesa.Id}", Json.Opciones))!;
        Assert.False(mesa.Ocupada);
    }

    [Fact]
    public async Task Pago_mixto_y_dividido_200()
    {
        var e = await PrepararAsync();
        await AbrirTurnoAsync(e.Cajero);
        var pedido = await PorCobrarAsync(e, e.Lomo, e.Cerveza); // 70
        (await DividirAsync(e.Mesero, pedido.Id,
            new { modo = "Montos", cuentas = new[] { new { etiqueta = "Ana", monto = 40m }, new { etiqueta = "Luis", monto = 30m } } }))
            .EnsureSuccessStatusCode();

        await PagarOkAsync(e.Cajero, pedido.Id, new { cuenta = 1, metodo = "Efectivo", monto = 20m });
        await PagarOkAsync(e.Cajero, pedido.Id, new { cuenta = 1, metodo = "Yape", monto = 20m });
        var parcial = await PagarOkAsync(e.Cajero, pedido.Id, new { cuenta = 2, metodo = "Transferencia", monto = 10m });
        Assert.Equal(EstadoPedido.PorCobrar, parcial.Estado);
        Assert.Equal(EstadoCuenta.Pagada, parcial.Cuentas[0].Estado);

        var final = await PagarOkAsync(e.Cajero, pedido.Id, new { cuenta = 2, metodo = "Efectivo", monto = 20m });
        Assert.Equal(EstadoPedido.Pagado, final.Estado);
        Assert.Equal(0m, final.Saldo);
    }

    [Fact]
    public async Task Pago_que_supera_el_saldo_422_y_monto_cero_400()
    {
        var e = await PrepararAsync();
        await AbrirTurnoAsync(e.Cajero);
        var pedido = await PorCobrarAsync(e, e.Gaseosa); // 5

        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await PagarAsync(e.Cajero, pedido.Id, new { metodo = "Efectivo", monto = 5.01m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await PagarAsync(e.Cajero, pedido.Id, new { metodo = "Efectivo", monto = 0m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await PagarAsync(e.Cajero, pedido.Id, new { monto = 5m })).StatusCode); // sin método
    }

    [Fact]
    public async Task Pagar_sin_turno_abierto_422_y_pedido_abierto_422()
    {
        var e = await PrepararAsync();
        await api.CrearCajaAsync(e.LocalId); // la de otro cajero: solo permite abrir pedidos (RN-152)
        var pedido = await PorCobrarAsync(e, e.Gaseosa);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await PagarAsync(e.Cajero, pedido.Id, new { metodo = "Efectivo", monto = 5m })).StatusCode);

        await AbrirTurnoAsync(e.Cajero);
        var abierto = (await (await e.Mesero.PostAsJsonAsync("/api/pedidos",
                new { tipo = "ParaLlevar", detalles = new[] { new { productoId = e.Gaseosa } } }, Json.Opciones))
            .Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await PagarAsync(e.Cajero, abierto.Id, new { metodo = "Efectivo", monto = 5m })).StatusCode);
    }

    [Fact]
    public async Task Turno_abierto_en_otro_local_422()
    {
        var e = await PrepararAsync();
        await api.CrearCajaAsync(e.LocalId); // la de otro cajero: solo permite abrir pedidos (RN-152)
        var otroLocal = await api.CrearLocalAsync();
        var email = await api.CrearPersonalAsync("Cajero", e.LocalId, otroLocal);
        var enOtroLocal = await api.CrearClienteAutenticadoAsync(email, ApiFactory.PasswordPersonal, otroLocal);
        var enEsteLocal = await api.CrearClienteAutenticadoAsync(email, ApiFactory.PasswordPersonal, e.LocalId);
        await AbrirTurnoAsync(enOtroLocal);
        var pedido = await PorCobrarAsync(e, e.Gaseosa);

        var resp = await PagarAsync(enEsteLocal, pedido.Id, new { metodo = "Efectivo", monto = 5m });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Varias_cuentas_sin_numero_422_y_cuenta_inexistente_404()
    {
        var e = await PrepararAsync();
        await AbrirTurnoAsync(e.Cajero);
        var pedido = await PorCobrarAsync(e, e.Lomo);
        (await DividirAsync(e.Mesero, pedido.Id, new { modo = "PartesIguales", partes = 2 })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await PagarAsync(e.Cajero, pedido.Id, new { metodo = "Efectivo", monto = 30m })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await PagarAsync(e.Cajero, pedido.Id, new { cuenta = 3, metodo = "Efectivo", monto = 30m })).StatusCode);
    }

    [Fact]
    public async Task Mesero_no_cobra_403()
    {
        var e = await PrepararAsync();
        await api.CrearCajaAsync(e.LocalId); // la de otro cajero: solo permite abrir pedidos (RN-152)
        var pedido = await PorCobrarAsync(e, e.Gaseosa);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await PagarAsync(e.Mesero, pedido.Id, new { metodo = "Efectivo", monto = 5m })).StatusCode);
    }

    [Fact]
    public async Task Pagar_delivery_en_camino_200()
    {
        var e = await PrepararAsync(deliveryHabilitado: true);
        await AbrirTurnoAsync(e.Cajero);
        var delivery = (await (await e.Cajero.PostAsJsonAsync("/api/delivery", new
        {
            direccion = "Av. Arequipa 123", nombreContacto = "Ana", telefonoContacto = "987654321",
            detalles = new[] { new { productoId = e.Gaseosa } },
        }, Json.Opciones)).Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
        (await e.Cajero.PostAsync($"/api/delivery/{delivery.Id}/despachar", null)).EnsureSuccessStatusCode();
        (await e.Cajero.PostAsync($"/api/pedidos/{delivery.Id}/pedir-cuenta", null)).EnsureSuccessStatusCode();

        var cuentas = await PagarOkAsync(e.Cajero, delivery.Id, new { metodo = "Yape", monto = 5m });
        Assert.Equal(EstadoPedido.Pagado, cuentas.Estado);
    }

    [Fact]
    public async Task Cancelar_pedido_con_pagos_422()
    {
        var e = await PrepararAsync();
        await AbrirTurnoAsync(e.Cajero);
        var pedido = await PorCobrarAsync(e, e.Lomo);
        await PagarOkAsync(e.Cajero, pedido.Id, new { metodo = "Efectivo", monto = 10m });

        var resp = await e.Admin.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/cancelar", new { motivo = "Se fue" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    // ---------- RN-86 y RN-73: a la vez ----------

    private static Task<Pedido> CargarPedidoAsync(AppDbContext db, Guid pedidoId) =>
        db.Pedidos.Include(p => p.Detalles).Include(p => p.Entrega)
            .Include(p => p.Cuentas).ThenInclude(c => c.Items)
            .Include(p => p.Cuentas).ThenInclude(c => c.Pagos)
            .SingleAsync(p => p.Id == pedidoId);

    [Fact]
    public async Task Pagar_y_cerrar_a_la_vez_es_conflicto()
    {
        var e = await PrepararAsync();
        var turno = await AbrirTurnoAsync(e.Cajero, 0m);
        var pedido = await PorCobrarAsync(e, e.Lomo);

        var error = await Record.ExceptionAsync(() => api.ConDbAsync(async cierre =>
        {
            var turnoAlCerrar = await cierre.TurnosCaja.SingleAsync(t => t.Id == turno.Id); // aún sin pagos: esperado 0

            // Mientras tanto se guarda un cobro en efectivo en ese turno.
            await api.ConDbAsync(async cobro =>
            {
                var p = await CargarPedidoAsync(cobro, pedido.Id);
                await cobro.TurnosCaja.SingleAsync(t => t.Id == turno.Id);
                p.RegistrarPago(null, MetodoPago.Efectivo, 60m, null, turno.Id, DateTime.UtcNow);
                return await cobro.SaveChangesAsync();
            });

            turnoAlCerrar.Cerrar(0m, 0m, DateTime.UtcNow, null); // con su esperado viejo
            return await cierre.SaveChangesAsync();
        }));

        Assert.IsType<ConflictoException>(error);
        var final = await api.ConDbAsync(db => db.TurnosCaja.SingleAsync(t => t.Id == turno.Id));
        Assert.True(final.EstaAbierto); // no se cerró con un esperado que omitía el pago
    }

    [Fact]
    public async Task Dos_pagos_a_la_vez_a_la_misma_cuenta_409()
    {
        var e = await PrepararAsync();
        var turno = await AbrirTurnoAsync(e.Cajero);
        var pedido = await PorCobrarAsync(e, e.Lomo); // 60

        var error = await Record.ExceptionAsync(() => api.ConDbAsync(async primero =>
        {
            var copia = await CargarPedidoAsync(primero, pedido.Id); // ve saldo 60
            await primero.TurnosCaja.SingleAsync(t => t.Id == turno.Id);

            await api.ConDbAsync(async segundo =>
            {
                var p = await CargarPedidoAsync(segundo, pedido.Id);
                await segundo.TurnosCaja.SingleAsync(t => t.Id == turno.Id);
                p.RegistrarPago(null, MetodoPago.Yape, 60m, null, turno.Id, DateTime.UtcNow);
                return await segundo.SaveChangesAsync();
            });

            copia.RegistrarPago(null, MetodoPago.Efectivo, 60m, null, turno.Id, DateTime.UtcNow); // con su saldo viejo
            return await primero.SaveChangesAsync();
        }));

        Assert.IsType<ConflictoException>(error);
        var pagado = await api.ConDbAsync(db => db.Pagos.Where(p => p.TurnoCajaId == turno.Id).SumAsync(p => p.Monto));
        Assert.Equal(60m, pagado); // no se cobró dos veces
    }
}
