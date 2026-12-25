using System.Net;
using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Caja;
using RestSistem.Application.Categorias;
using RestSistem.Application.Clientes;
using RestSistem.Application.Mesas;
using RestSistem.Application.Pedidos;
using RestSistem.Application.Productos;
using RestSistem.Application.Reportes;
using RestSistem.Application.Reservas;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// RN-152 (sin caja abierta no hay pedidos nuevos), RN-153 (caja de referencia), RN-154 (la última caja no se cierra con
/// pedidos sin cobrar), CU-68 (estado de caja) y CU-69 (ventas por caja). Cada test usa un local NUEVO y sin caja.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class CajaAbiertaTests(ApiFactory api)
{
    private const string Turnos = "/api/caja/turnos";

    private sealed record Escenario(
        Guid LocalId, HttpClient Cajero, HttpClient Cajero2, HttpClient Mesero, HttpClient Admin, Guid Lomo, MesaDto Mesa);

    private async Task<HttpClient> PersonalDeAsync(string rol, Guid localId) =>
        await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync(rol, localId), ApiFactory.PasswordPersonal);

    private async Task<Escenario> PrepararAsync()
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync(deliveryHabilitado: true, reservasHabilitadas: true);
        var categoria = (await (await superAdmin.PostAsJsonAsync("/api/categorias", new { nombre = Json.Unico("CajaAbierta") }))
            .Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones))!;
        var lomo = (await (await superAdmin.PostAsJsonAsync("/api/productos",
                new { categoriaId = categoria.Id, nombre = Json.Unico("Lomo"), precioBase = 60m, requiereCocina = false }))
            .Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones))!;
        (await superAdmin.PutAsJsonAsync($"/api/productos/{lomo.Id}/locales/{localId}", new { anterior = (object?)null })).EnsureSuccessStatusCode();

        var admin = await PersonalDeAsync("Administrador de local", localId);
        var mesa = (await (await admin.PostAsJsonAsync("/api/mesas", new { numero = 1, capacidad = 4 }))
            .Content.ReadFromJsonAsync<MesaDto>(Json.Opciones))!;
        return new Escenario(localId, await PersonalDeAsync("Cajero", localId), await PersonalDeAsync("Cajero", localId),
            await PersonalDeAsync("Mesero", localId), admin, lomo.Id, mesa);
    }

    private static async Task<TurnoDto> AbrirCajaAsync(HttpClient cajero)
    {
        var resp = await cajero.PostAsJsonAsync(Turnos, new { montoInicial = 0m });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<TurnoDto>(Json.Opciones))!;
    }

    private static Task<HttpResponseMessage> CerrarAsync(HttpClient cajero) =>
        cajero.PostAsJsonAsync($"{Turnos}/actual/cerrar", new { montoDeclarado = 0m });

    private static Task<HttpResponseMessage> ParaLlevarAsync(HttpClient cliente, Guid producto) =>
        cliente.PostAsJsonAsync("/api/pedidos", new { tipo = "ParaLlevar", detalles = new[] { new { productoId = producto } } }, Json.Opciones);

    private static Task<HttpResponseMessage> SalonAsync(HttpClient cliente, Guid mesaId) =>
        cliente.PostAsJsonAsync("/api/pedidos", new { tipo = "Salon", mesaId }, Json.Opciones);

    private static Task<HttpResponseMessage> DeliveryAsync(HttpClient cliente, Guid producto) =>
        cliente.PostAsJsonAsync("/api/delivery", new
        {
            direccion = "Av. Arequipa 123", nombreContacto = "Ana", telefonoContacto = "987654321",
            detalles = new[] { new { productoId = producto } },
        }, Json.Opciones);

    private static async Task<PedidoDto> PedidoAsync(Task<HttpResponseMessage> llamada)
    {
        var resp = await llamada;
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
    }

    private static async Task CobrarAsync(Escenario e, HttpClient cajero, Guid pedidoId, decimal monto = 60m, bool pedirCuenta = true)
    {
        if (pedirCuenta)
        {
            (await e.Mesero.PostAsync($"/api/pedidos/{pedidoId}/pedir-cuenta", null)).EnsureSuccessStatusCode();
        }

        (await cajero.PostAsJsonAsync($"/api/pedidos/{pedidoId}/pagos", new { metodo = "Efectivo", monto }, Json.Opciones)).EnsureSuccessStatusCode();
    }

    private Task<Guid?> ReferenciaAsync(Guid pedidoId) =>
        api.ConDbAsync(db => db.Pedidos.Where(p => p.Id == pedidoId).Select(p => p.TurnoAperturaId).SingleAsync());

    private static async Task Exige422Async(Task<HttpResponseMessage> llamada, string texto)
    {
        var resp = await llamada;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains(texto, await resp.Content.ReadAsStringAsync());
    }

    // ---------- RN-152 ----------

    [Fact]
    public async Task Sin_caja_abierta_422_en_salon_para_llevar_y_delivery_y_no_gasta_numero()
    {
        var e = await PrepararAsync();
        const string Motivo = "No hay ninguna caja abierta en este local";

        await Exige422Async(SalonAsync(e.Mesero, e.Mesa.Id), Motivo);
        await Exige422Async(ParaLlevarAsync(e.Mesero, e.Lomo), Motivo);
        await Exige422Async(DeliveryAsync(e.Cajero, e.Lomo), Motivo);

        await AbrirCajaAsync(e.Cajero);
        Assert.Equal(1, (await PedidoAsync(ParaLlevarAsync(e.Mesero, e.Lomo))).Numero);
        await PedidoAsync(SalonAsync(e.Mesero, e.Mesa.Id));
        await PedidoAsync(DeliveryAsync(e.Cajero, e.Lomo));
    }

    [Fact]
    public async Task Llegada_sin_caja_abierta_422_y_la_reserva_sigue_pendiente()
    {
        var e = await PrepararAsync();
        var cliente = (await (await e.Cajero.PostAsJsonAsync("/api/clientes",
                new { nombres = Json.Unico("Llegada"), telefono = "987654321" }, Json.Opciones))
            .Content.ReadFromJsonAsync<ClienteDto>(Json.Opciones))!;
        var manana = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5)).AddDays(1);
        var reserva = (await (await e.Cajero.PostAsJsonAsync("/api/reservas",
                new { clienteId = cliente.Id, fecha = manana, hora = "20:00", personas = 2, mesaId = e.Mesa.Id }, Json.Opciones))
            .Content.ReadFromJsonAsync<ReservaDto>(Json.Opciones))!;
        await api.ConDbAsync(db => db.Reservas.Where(r => r.Id == reserva.Id).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.Inicio, r => r.Inicio.AddDays(-1)).SetProperty(r => r.Fin, r => r.Fin.AddDays(-1))));

        await Exige422Async(e.Cajero.PostAsJsonAsync($"/api/reservas/{reserva.Id}/llegada", new { }), "No hay ninguna caja abierta");
        var leida = (await e.Cajero.GetFromJsonAsync<ReservaDto>($"/api/reservas/{reserva.Id}", Json.Opciones))!;
        Assert.Equal(EstadoReserva.Pendiente, leida.Estado);

        var turno = await AbrirCajaAsync(e.Cajero);
        var resp = await e.Cajero.PostAsJsonAsync($"/api/reservas/{reserva.Id}/llegada", new { });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var atendida = (await resp.Content.ReadFromJsonAsync<ReservaDto>(Json.Opciones))!;
        Assert.Equal(turno.Id, await ReferenciaAsync(atendida.PedidoId!.Value));
    }

    [Fact]
    public async Task La_caja_de_otro_local_no_cuenta()
    {
        var e = await PrepararAsync();
        await api.CrearCajaAsync(await api.CrearLocalAsync());

        await Exige422Async(ParaLlevarAsync(e.Mesero, e.Lomo), "No hay ninguna caja abierta");
    }

    // ---------- CU-68 ----------

    [Fact]
    public async Task Estado_de_caja_lo_ve_el_mesero()
    {
        var e = await PrepararAsync();
        await api.CrearCajaAsync(await api.CrearLocalAsync()); // la de otro local no cuenta
        async Task<bool> AbiertaAsync() =>
            (await e.Mesero.GetFromJsonAsync<EstadoCajaDto>("/api/caja/estado", Json.Opciones))!.Abierta;

        Assert.False(await AbiertaAsync());
        await AbrirCajaAsync(e.Cajero);
        Assert.True(await AbiertaAsync());
        (await CerrarAsync(e.Cajero)).EnsureSuccessStatusCode();
        Assert.False(await AbiertaAsync());
    }

    [Fact]
    public async Task Estado_de_caja_sin_token_401_y_sin_local_403()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/caja/estado")).StatusCode);
        var sinLocal = await api.CrearClienteAutenticadoAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await sinLocal.GetAsync("/api/caja/estado")).StatusCode);
    }

    // ---------- RN-153 ----------

    [Fact]
    public async Task Toma_la_caja_propia_y_sin_ella_la_mas_reciente()
    {
        var e = await PrepararAsync();
        var primera = await AbrirCajaAsync(e.Cajero);
        var segunda = await AbrirCajaAsync(e.Cajero2);

        var delMesero = await PedidoAsync(ParaLlevarAsync(e.Mesero, e.Lomo));
        var delCajero = await PedidoAsync(DeliveryAsync(e.Cajero, e.Lomo));

        Assert.Equal(segunda.Id, await ReferenciaAsync(delMesero.Id));
        Assert.Equal(primera.Id, await ReferenciaAsync(delCajero.Id)); // la suya, aunque no sea la más reciente
    }

    [Fact]
    public async Task Cobrar_en_otra_caja_no_cambia_la_referencia_ni_el_cuadre()
    {
        var e = await PrepararAsync();
        var otra = await AbrirCajaAsync(e.Cajero2);
        var referencia = await AbrirCajaAsync(e.Cajero); // la más reciente
        var pedido = await PedidoAsync(ParaLlevarAsync(e.Mesero, e.Lomo));
        var pendiente = await PedidoAsync(ParaLlevarAsync(e.Mesero, e.Lomo));
        var cancelado = await PedidoAsync(ParaLlevarAsync(e.Mesero, e.Lomo));
        (await e.Admin.PostAsJsonAsync($"/api/pedidos/{cancelado.Id}/cancelar", new { motivo = "Se fue" })).EnsureSuccessStatusCode();
        await CobrarAsync(e, e.Cajero, pedido.Id, 10m);
        await CobrarAsync(e, e.Cajero2, pedido.Id, 50m, pedirCuenta: false);

        Assert.Equal(referencia.Id, await ReferenciaAsync(pedido.Id));
        var suyo = (await e.Admin.GetFromJsonAsync<TurnoDto>($"{Turnos}/{referencia.Id}", Json.Opciones))!;
        Assert.Equal(new AtendidoDto(3, 1, 120m, 10m, 50m, 60m, 0m), suyo.Atendido);
        Assert.Equal(10m, suyo.EfectivoEsperado); // el dinero entra a la caja que cobra

        var deOtra = (await e.Admin.GetFromJsonAsync<TurnoDto>($"{Turnos}/{otra.Id}", Json.Opciones))!;
        Assert.Equal(new AtendidoDto(0, 0, 0m, 0m, 0m, 0m, 50m), deOtra.Atendido);
        Assert.Equal(50m, deOtra.EfectivoEsperado);
        Assert.NotEqual(pendiente.Id, pedido.Id);
    }

    // ---------- RN-154 ----------

    /// <summary>Un pedido anterior a RN-154 pudo quedar abierto sin ninguna caja: se sigue atendiendo, solo no se abren nuevos.</summary>
    [Fact]
    public async Task Con_la_caja_cerrada_los_pedidos_abiertos_siguen()
    {
        var e = await PrepararAsync();
        var turno = await AbrirCajaAsync(e.Cajero);
        var pedido = await PedidoAsync(ParaLlevarAsync(e.Mesero, e.Lomo));
        await api.ConDbAsync(db => db.TurnosCaja.Where(t => t.Id == turno.Id).ExecuteUpdateAsync(s => s
            .SetProperty(t => t.CerradoEn, DateTime.UtcNow)
            .SetProperty(t => t.MontoEsperado, 0m).SetProperty(t => t.MontoDeclarado, 0m).SetProperty(t => t.Diferencia, 0m)));

        var agregar = await e.Mesero.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/detalles",
            new { detalles = new[] { new { productoId = e.Lomo, cantidad = 1 } } });
        var cuenta = await e.Mesero.PostAsync($"/api/pedidos/{pedido.Id}/pedir-cuenta", null);
        var nuevo = await ParaLlevarAsync(e.Mesero, e.Lomo);

        Assert.True(agregar.IsSuccessStatusCode, await agregar.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, cuenta.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, nuevo.StatusCode);
    }

    [Fact]
    public async Task La_ultima_caja_con_pedidos_sin_cobrar_no_se_cierra_422()
    {
        var e = await PrepararAsync();
        await AbrirCajaAsync(e.Cajero);
        await PedidoAsync(SalonAsync(e.Mesero, e.Mesa.Id));             // #1, Abierto
        var porCobrar = await PedidoAsync(ParaLlevarAsync(e.Mesero, e.Lomo)); // #2, PorCobrar
        (await e.Mesero.PostAsync($"/api/pedidos/{porCobrar.Id}/pedir-cuenta", null)).EnsureSuccessStatusCode();

        var resp = await CerrarAsync(e.Cajero);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        var detalle = await resp.Content.ReadAsStringAsync();
        Assert.Contains("quedan 2 pedidos sin cobrar", detalle);
        Assert.Contains("#1 del", detalle);
        Assert.Contains("#2 del", detalle);
        Assert.Equal(HttpStatusCode.OK, (await e.Cajero.GetAsync($"{Turnos}/actual")).StatusCode); // sigue abierta
    }

    [Fact]
    public async Task Con_otra_caja_abierta_si_se_cierra_y_la_ultima_no()
    {
        var e = await PrepararAsync();
        await AbrirCajaAsync(e.Cajero);
        await AbrirCajaAsync(e.Cajero2);
        await api.CrearCajaAsync(await api.CrearLocalAsync()); // la de otro local no ayuda
        await PedidoAsync(SalonAsync(e.Mesero, e.Mesa.Id));

        Assert.Equal(HttpStatusCode.OK, (await CerrarAsync(e.Cajero)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await CerrarAsync(e.Cajero2)).StatusCode);
    }

    [Fact]
    public async Task Al_cancelar_con_motivo_una_mesa_sin_platos_se_puede_cerrar()
    {
        // CU-21 ya existía: el cliente se fue sin pedir. El motivo queda en el pedido.
        var e = await PrepararAsync();
        await AbrirCajaAsync(e.Cajero);
        var pedido = await PedidoAsync(SalonAsync(e.Mesero, e.Mesa.Id));
        await Exige422Async(CerrarAsync(e.Cajero), "queda 1 pedido sin cobrar");

        var ruta = $"/api/pedidos/{pedido.Id}/cancelar";
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Cajero.PostAsJsonAsync(ruta, new { motivo = "Se fue" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await e.Admin.PostAsJsonAsync(ruta, new { motivo = "" })).StatusCode);
        (await e.Admin.PostAsJsonAsync(ruta, new { motivo = "El cliente se fue sin pedir" })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, (await CerrarAsync(e.Cajero)).StatusCode);
        Assert.Equal("El cliente se fue sin pedir", await api.ConDbAsync(db =>
            db.Pedidos.Where(p => p.Id == pedido.Id).Select(p => p.MotivoCancelacion).SingleAsync()));
    }

    [Fact]
    public async Task Dos_cierres_a_la_vez_no_dejan_pedidos_sin_caja()
    {
        // Sin el candado, cada cierre vería abierta la caja del otro y los dos pasarían. Varias vueltas: es una carrera.
        var e = await PrepararAsync();
        await AbrirCajaAsync(e.Cajero);
        await PedidoAsync(SalonAsync(e.Mesero, e.Mesa.Id));
        for (var vuelta = 0; vuelta < 10; vuelta++)
        {
            await AbrirCajaAsync(e.Cajero2);
            var respuestas = await Task.WhenAll(CerrarAsync(e.Cajero), CerrarAsync(e.Cajero2));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.UnprocessableEntity], respuestas.Select(r => r.StatusCode).Order());
            if (respuestas[0].IsSuccessStatusCode)
            {
                e = e with { Cajero = e.Cajero2, Cajero2 = e.Cajero }; // la que quedó abierta pasa a ser la primera
            }
        }
    }

    [Fact]
    public async Task Abrir_pedido_y_cerrar_la_caja_a_la_vez_no_deja_pedidos_sin_caja()
    {
        var e = await PrepararAsync();
        for (var vuelta = 0; vuelta < 10; vuelta++)
        {
            await AbrirCajaAsync(e.Cajero);
            var pedir = ParaLlevarAsync(e.Mesero, e.Lomo);
            var cerrar = CerrarAsync(e.Cajero);
            await Task.WhenAll(pedir, cerrar);

            // Uno gana y el otro recibe 422: nunca los dos.
            Assert.NotEqual((await pedir).IsSuccessStatusCode, (await cerrar).IsSuccessStatusCode);
            if ((await pedir).IsSuccessStatusCode)
            {
                var pedido = await PedidoAsync(pedir);
                (await e.Admin.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/cancelar", new { motivo = "Prueba" })).EnsureSuccessStatusCode();
                (await CerrarAsync(e.Cajero)).EnsureSuccessStatusCode();
            }
        }
    }

    // ---------- CU-69 ----------

    [Fact]
    public async Task Ventas_por_caja_cuadran_con_el_total()
    {
        var e = await PrepararAsync();
        var cobra = await AbrirCajaAsync(e.Cajero2);
        var atiende = await AbrirCajaAsync(e.Cajero); // la más reciente: referencia de los pedidos del mesero
        var enOtra = await PedidoAsync(ParaLlevarAsync(e.Mesero, e.Lomo));
        var antiguo = await PedidoAsync(ParaLlevarAsync(e.Mesero, e.Lomo));
        await PedidoAsync(ParaLlevarAsync(e.Mesero, e.Lomo)); // sin pagar: no es venta
        await CobrarAsync(e, e.Cajero2, enOtra.Id);
        await CobrarAsync(e, e.Cajero, antiguo.Id);
        await api.ConDbAsync(db => db.Pedidos.Where(p => p.Id == antiguo.Id) // como los anteriores a RN-153
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.TurnoAperturaId, (Guid?)null)));

        var cajas = (await e.Admin.GetFromJsonAsync<List<VentaCajaDto>>("/api/reportes/cajas", Json.Opciones))!;
        var ventas = (await e.Admin.GetFromJsonAsync<ResumenVentasDto>("/api/reportes/ventas", Json.Opciones))!;

        Assert.Equal([atiende.Id, cobra.Id, null], cajas.Select(c => c.TurnoId));
        Assert.Equal([(1, 60m, 60m), (0, 0m, 60m), (1, 60m, 0m)], cajas.Select(c => (c.Pedidos, c.Atendido, c.Cobrado)));
        Assert.Null(cajas[2].Cajero);
        Assert.Equal(120m, ventas.Total);
        Assert.Equal(ventas.Total, cajas.Sum(c => c.Atendido)); // RN-98
        Assert.Equal(ventas.Total, cajas.Sum(c => c.Cobrado));
        Assert.Equal(ventas.Pedidos, cajas.Sum(c => c.Pedidos));
    }

    [Fact]
    public async Task Ventas_por_caja_rango_invalido_400_y_cajero_403()
    {
        var e = await PrepararAsync();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await e.Admin.GetAsync("/api/reportes/cajas?desde=2026-12-15&hasta=2026-12-01")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Cajero.GetAsync("/api/reportes/cajas")).StatusCode);
        Assert.Empty((await e.Admin.GetFromJsonAsync<List<VentaCajaDto>>("/api/reportes/cajas", Json.Opciones))!);
    }
}
