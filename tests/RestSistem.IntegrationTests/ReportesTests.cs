using System.Net;
using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Categorias;
using RestSistem.Application.Mesas;
using RestSistem.Application.Pedidos;
using RestSistem.Application.Productos;
using RestSistem.Application.Reportes;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// CU-35 Resumen de ventas · CU-50 Por producto · CU-51 Por mesero · RN-95 (solo pagados, por día de operación),
/// RN-96 (rango), RN-97 (importe bruto), RN-98 (todo cuadra). Cada test usa un local NUEVO.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class ReportesTests(ApiFactory api)
{
    private const string Ruta = "/api/reportes";

    private static DateOnly HoyEnLima() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Lima")));

    private sealed record Escenario(
        Guid LocalId, HttpClient Admin, HttpClient Cajero, HttpClient Mesero1, HttpClient Mesero2, string EmailMesero1,
        Guid Lomo, Guid Gaseosa, MesaDto Mesa);

    private async Task<HttpClient> ClienteAsync(string email) => await api.CrearClienteAutenticadoAsync(email, ApiFactory.PasswordPersonal);

    private async Task<Escenario> PrepararAsync()
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync(deliveryHabilitado: true);
        var categoria = (await (await superAdmin.PostAsJsonAsync("/api/categorias", new { nombre = Json.Unico("Reportes") }))
            .Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones))!;
        var lomo = await PublicarAsync(superAdmin, categoria.Id, localId, "Lomo", 60m);
        var gaseosa = await PublicarAsync(superAdmin, categoria.Id, localId, "Gaseosa", 5m);

        var admin = await ClienteAsync(await api.CrearPersonalAsync("Administrador de local", localId));
        var mesa = (await (await admin.PostAsJsonAsync("/api/mesas", new { numero = 1, capacidad = 4 }))
            .Content.ReadFromJsonAsync<MesaDto>(Json.Opciones))!;
        var cajero = await ClienteAsync(await api.CrearPersonalAsync("Cajero", localId));
        (await cajero.PostAsJsonAsync("/api/caja/turnos", new { montoInicial = 0m })).EnsureSuccessStatusCode();
        var emailMesero1 = await api.CrearPersonalAsync("Mesero", localId);

        return new Escenario(localId, admin, cajero, await ClienteAsync(emailMesero1),
            await ClienteAsync(await api.CrearPersonalAsync("Mesero", localId)), emailMesero1, lomo, gaseosa, mesa);
    }

    private static async Task<Guid> PublicarAsync(HttpClient superAdmin, Guid categoriaId, Guid localId, string nombre, decimal precio)
    {
        var producto = (await (await superAdmin.PostAsJsonAsync("/api/productos",
                new { categoriaId, nombre = Json.Unico(nombre), precioBase = precio, requiereCocina = false }))
            .Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones))!;
        (await superAdmin.PutAsJsonAsync($"/api/productos/{producto.Id}/locales/{localId}", new { anterior = (object?)null })).EnsureSuccessStatusCode();
        return producto.Id;
    }

    private static async Task<PedidoDto> PedirAsync(HttpClient mesero, object cuerpo)
    {
        var resp = await mesero.PostAsJsonAsync("/api/pedidos", cuerpo, Json.Opciones);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
    }

    private static async Task Ok(Task<HttpResponseMessage> llamada) => (await llamada).EnsureSuccessStatusCode();

    /// <summary>
    /// Tres ventas (185 en total) y tres cosas que NO son ventas:
    /// P1 mesero1 ParaLlevar: lomo + 2 gaseosas = 70 (y una gaseosa cancelada), Efectivo 70.
    /// P2 mesero2 Salón: 2 lomos = 120 − descuento 20 = 100, Yape 60 + Tarjeta 40.
    /// P3 cajero Delivery: 3 gaseosas = 15, Plin 15.
    /// P4 mesero1 PorCobrar con un pago parcial de 10 (no es venta). P5 mesero2 cancelado.
    /// </summary>
    private static async Task PoblarAsync(Escenario e)
    {
        var p1 = await PedirAsync(e.Mesero1, new { tipo = "ParaLlevar", detalles = new object[]
        {
            new { productoId = e.Lomo, cantidad = 1 }, new { productoId = e.Gaseosa, cantidad = 2 }, new { productoId = e.Gaseosa, cantidad = 1 },
        } });
        await Ok(e.Admin.PostAsJsonAsync($"/api/pedidos/{p1.Id}/detalles/{p1.Detalles.Single(d => d.ProductoId == e.Gaseosa && d.Cantidad == 1).Id}/cancelar", new { motivo = "Se equivocó", preparado = false }));
        await Ok(e.Mesero1.PostAsync($"/api/pedidos/{p1.Id}/pedir-cuenta", null));
        await Ok(e.Cajero.PostAsJsonAsync($"/api/pedidos/{p1.Id}/pagos", new { metodo = "Efectivo", monto = 70m }, Json.Opciones));

        var p2 = await PedirAsync(e.Mesero2, new { tipo = "Salon", mesaId = e.Mesa.Id, detalles = new[] { new { productoId = e.Lomo, cantidad = 2 } } });
        await Ok(e.Admin.PutAsJsonAsync($"/api/pedidos/{p2.Id}/descuento", new { monto = 20m }));
        await Ok(e.Mesero2.PostAsync($"/api/pedidos/{p2.Id}/pedir-cuenta", null));
        await Ok(e.Cajero.PostAsJsonAsync($"/api/pedidos/{p2.Id}/pagos", new { metodo = "Yape", monto = 60m }, Json.Opciones));
        await Ok(e.Cajero.PostAsJsonAsync($"/api/pedidos/{p2.Id}/pagos", new { metodo = "Tarjeta", monto = 40m }, Json.Opciones));

        var p3 = (await (await e.Cajero.PostAsJsonAsync("/api/delivery", new
        {
            direccion = "Av. Arequipa 123", nombreContacto = "Ana", telefonoContacto = "987654321",
            detalles = new[] { new { productoId = e.Gaseosa, cantidad = 3 } },
        }, Json.Opciones)).Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
        await Ok(e.Cajero.PostAsync($"/api/delivery/{p3.Id}/despachar", null));
        await Ok(e.Cajero.PostAsync($"/api/pedidos/{p3.Id}/pedir-cuenta", null));
        await Ok(e.Cajero.PostAsJsonAsync($"/api/pedidos/{p3.Id}/pagos", new { metodo = "Plin", monto = 15m }, Json.Opciones));

        var p4 = await PedirAsync(e.Mesero1, new { tipo = "ParaLlevar", detalles = new[] { new { productoId = e.Lomo, cantidad = 1 } } });
        await Ok(e.Mesero1.PostAsync($"/api/pedidos/{p4.Id}/pedir-cuenta", null));
        await Ok(e.Cajero.PostAsJsonAsync($"/api/pedidos/{p4.Id}/pagos", new { metodo = "Efectivo", monto = 10m }, Json.Opciones));

        var p5 = await PedirAsync(e.Mesero2, new { tipo = "ParaLlevar", detalles = new[] { new { productoId = e.Gaseosa, cantidad = 1 } } });
        await Ok(e.Admin.PostAsJsonAsync($"/api/pedidos/{p5.Id}/cancelar", new { motivo = "Se fueron" }));
    }

    [Fact]
    public async Task Resumen_cuenta_solo_pagados_y_cuadra()
    {
        var e = await PrepararAsync();
        await PoblarAsync(e);

        var r = (await e.Admin.GetFromJsonAsync<ResumenVentasDto>($"{Ruta}/ventas", Json.Opciones))!; // sin fechas: hoy

        Assert.Equal(HoyEnLima(), r.Desde);
        Assert.Equal(3, r.Pedidos);               // P4 (por cobrar) y P5 (cancelado) no son ventas
        Assert.Equal(205m, r.Bruto);              // 70 + 120 + 15; la gaseosa cancelada no cuenta
        Assert.Equal(20m, r.Descuentos);
        Assert.Equal(185m, r.Total);
        Assert.Equal(61.67m, r.TicketPromedio);
        Assert.Equal(1, r.Cancelados);

        // RN-98: todas las secciones suman lo mismo.
        Assert.Equal(r.Total, r.PorDia.Sum(x => x.Total));
        Assert.Equal(r.Total, r.PorTipo.Sum(x => x.Total));
        Assert.Equal(r.Total, r.PorMetodo.Sum(x => x.Total));
        Assert.Equal(70m, r.PorMetodo.Single(x => x.Metodo == MetodoPago.Efectivo).Total); // no 80: el pago parcial de P4 no es venta
        Assert.Equal(100m, r.PorTipo.Single(x => x.Tipo == TipoPedido.Salon).Total);
        Assert.Equal(15m, r.PorTipo.Single(x => x.Tipo == TipoPedido.Delivery).Total);
        Assert.Equal(HoyEnLima(), Assert.Single(r.PorDia).Fecha);
    }

    [Fact]
    public async Task Productos_ordenados_por_importe_y_menos_descuentos_dan_el_total()
    {
        var e = await PrepararAsync();
        await PoblarAsync(e);

        var productos = (await e.Admin.GetFromJsonAsync<List<VentaProductoDto>>($"{Ruta}/productos", Json.Opciones))!;
        var resumen = (await e.Admin.GetFromJsonAsync<ResumenVentasDto>($"{Ruta}/ventas", Json.Opciones))!;

        Assert.Equal(2, productos.Count);
        Assert.Equal(e.Lomo, productos[0].ProductoId); // 180 primero
        Assert.Equal(3, productos[0].Cantidad);        // el lomo de P4 (por cobrar) no cuenta
        Assert.Equal(180m, productos[0].Importe);
        Assert.Equal(5, productos[1].Cantidad);        // 2 + 3; la cancelada y la de P5 no
        Assert.Equal(resumen.Total, productos.Sum(p => p.Importe) - resumen.Descuentos); // RN-97

        var top1 = (await e.Admin.GetFromJsonAsync<List<VentaProductoDto>>($"{Ruta}/productos?top=1", Json.Opciones))!;
        Assert.Equal(e.Lomo, Assert.Single(top1).ProductoId);
    }

    [Fact]
    public async Task Ventas_por_mesero_ordenadas_y_suman_el_total()
    {
        var e = await PrepararAsync();
        await PoblarAsync(e);

        var meseros = (await e.Admin.GetFromJsonAsync<List<VentaMeseroDto>>($"{Ruta}/meseros", Json.Opciones))!;

        Assert.Equal([100m, 70m, 15m], meseros.Select(m => m.Total)); // mesero2, mesero1, el cajero (delivery)
        Assert.All(meseros, m => Assert.Equal(1, m.Pedidos));
        Assert.Equal(185m, meseros.Sum(m => m.Total));
    }

    [Fact]
    public async Task Pagado_despues_de_medianoche_cuenta_en_el_dia_del_pedido()
    {
        var e = await PrepararAsync();
        var ayer = HoyEnLima().AddDays(-1);

        // Un pedido del día de operación de ayer que se cobra hoy (se arma directo en la BD para fijar su fecha).
        await api.ConDbAsync(async db =>
        {
            var meseroId = await db.Usuarios.Where(u => u.Email == e.EmailMesero1).Select(u => u.Id).SingleAsync();
            var turno = TurnoCaja.Abrir(e.LocalId, meseroId, 0m);
            var pedido = Pedido.Abrir(e.LocalId, ayer, 1, TipoPedido.ParaLlevar, null, meseroId, null, turno.Id);
            pedido.AgregarDetalle(e.Lomo, 1, 60m, null, requiereCocina: false, DateTime.UtcNow);
            pedido.PedirCuenta();
            db.TurnosCaja.Add(turno);
            db.Pedidos.Add(pedido);
            pedido.RegistrarPago(null, MetodoPago.Efectivo, 60m, null, turno.Id, DateTime.UtcNow);
            return await db.SaveChangesAsync();
        });

        var deAyer = (await e.Admin.GetFromJsonAsync<ResumenVentasDto>($"{Ruta}/ventas?desde={ayer:yyyy-MM-dd}&hasta={ayer:yyyy-MM-dd}", Json.Opciones))!;
        var deHoy = (await e.Admin.GetFromJsonAsync<ResumenVentasDto>($"{Ruta}/ventas", Json.Opciones))!;

        Assert.Equal(60m, deAyer.Total);
        Assert.Equal(60m, deAyer.PorMetodo.Single().Total);
        Assert.Equal(0m, deHoy.Total);
        Assert.Empty(deHoy.PorDia);
    }

    [Theory]
    [InlineData("ventas?desde=2026-12-15&hasta=2026-12-01")] // invertido
    [InlineData("ventas?desde=2026-01-01&hasta=2026-12-31")] // más de 92 días
    [InlineData("productos?top=0")]
    [InlineData("productos?top=101")]
    [InlineData("meseros?desde=no-es-fecha")]
    public async Task Parametros_invalidos_400(string consulta)
    {
        var admin = await api.CrearClientePersonalAsync("Administrador de local");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"{Ruta}/{consulta}")).StatusCode);
    }

    [Fact]
    public async Task Cajero_no_ve_reportes_403_y_otro_local_no_se_mezcla()
    {
        var e = await PrepararAsync();
        var otro = await PrepararAsync();
        await PoblarAsync(otro);

        Assert.Equal(HttpStatusCode.Forbidden, (await e.Cajero.GetAsync($"{Ruta}/ventas")).StatusCode);

        var propio = (await e.Admin.GetFromJsonAsync<ResumenVentasDto>($"{Ruta}/ventas", Json.Opciones))!;
        Assert.Equal(0, propio.Pedidos);
        Assert.Empty((await e.Admin.GetFromJsonAsync<List<VentaProductoDto>>($"{Ruta}/productos", Json.Opciones))!);
    }
}
