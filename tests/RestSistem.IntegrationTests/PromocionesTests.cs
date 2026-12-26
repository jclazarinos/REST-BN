using System.Net;
using System.Net.Http.Json;

using RestSistem.Application.Caja;
using RestSistem.Application.Categorias;
using RestSistem.Application.Clientes;
using RestSistem.Application.Common.Models;
using RestSistem.Application.Pedidos;
using RestSistem.Application.Productos;
using RestSistem.Application.Promociones;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// CU-40 Gestionar promociones · CU-53 Cliente del pedido · CU-54 Aplicar promoción · RN-55, RN-103 a RN-107.
/// Cada test usa un local NUEVO: las promociones de un test no aparecen en otro.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class PromocionesTests(ApiFactory api)
{
    private const string Ruta = "/api/promociones";

    /// <summary>Un local con un lomo (60) y una gaseosa (5), sin cocina, y su personal.</summary>
    private sealed record Escenario(
        Guid LocalId, HttpClient Duenio, HttpClient Cajero, HttpClient Mesero, HttpClient Admin, Guid Lomo, Guid Gaseosa);

    private async Task<HttpClient> PersonalDeAsync(string rol, Guid localId) =>
        await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync(rol, localId), ApiFactory.PasswordPersonal);

    private async Task<Escenario> PrepararAsync()
    {
        var duenio = await api.CrearClienteAutenticadoAsync(); // super admin: los dueños
        var localId = await api.CrearLocalAsync();
        await api.CrearCajaAsync(localId); // RN-152: sin caja abierta no se abren pedidos
        var categoria = (await (await duenio.PostAsJsonAsync("/api/categorias", new { nombre = Json.Unico("Promos") }))
            .Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones))!;

        return new Escenario(localId, duenio, await PersonalDeAsync("Cajero", localId), await PersonalDeAsync("Mesero", localId),
            await PersonalDeAsync("Administrador de local", localId),
            await PublicarAsync(duenio, categoria.Id, localId, "Lomo", 60m),
            await PublicarAsync(duenio, categoria.Id, localId, "Gaseosa", 5m));
    }

    private static async Task<Guid> PublicarAsync(HttpClient duenio, Guid categoriaId, Guid localId, string nombre, decimal precio)
    {
        var producto = (await (await duenio.PostAsJsonAsync("/api/productos",
                new { categoriaId, nombre = Json.Unico(nombre), precioBase = precio, requiereCocina = false }))
            .Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones))!;
        (await duenio.PutAsJsonAsync($"/api/productos/{producto.Id}/locales/{localId}", new { anterior = (object?)null })).EnsureSuccessStatusCode();
        return producto.Id;
    }

    private static DateOnly Hoy => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-5)); // Lima

    private static object Promo(
        Guid[] locales,
        string tipoDescuento = "Porcentaje",
        decimal valor = 10m,
        string dirigidaA = "Todos",
        DateOnly? desde = null,
        DateOnly? hasta = null,
        bool activa = true,
        string? nombre = null,
        uint version = 0) => new
        {
            nombre = nombre ?? Json.Unico("Promo"),
            tipoDescuento,
            valor,
            vigenteDesde = desde ?? Hoy.AddDays(-1),
            vigenteHasta = hasta,
            dirigidaA,
            activa,
            locales,
            version,
        };

    private static async Task<PromocionDto> CrearPromoAsync(HttpClient duenio, object cuerpo)
    {
        var resp = await duenio.PostAsJsonAsync(Ruta, cuerpo, Json.Opciones);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<PromocionDto>(Json.Opciones))!;
    }

    private static Task<PromocionDto> CrearPromoAsync(Escenario e, string tipoDescuento = "Porcentaje", decimal valor = 10m,
        string dirigidaA = "Todos") =>
        CrearPromoAsync(e.Duenio, Promo([e.LocalId], tipoDescuento, valor, dirigidaA));

    /// <summary>Un pedido Para llevar Abierto con esos platos.</summary>
    private static async Task<PedidoDto> AbiertoAsync(Escenario e, params Guid[] productos)
    {
        var resp = await e.Mesero.PostAsJsonAsync("/api/pedidos",
            new { tipo = "ParaLlevar", detalles = productos.Select(p => new { productoId = p }).ToArray() }, Json.Opciones);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
    }

    private static Task<HttpResponseMessage> AplicarAsync(HttpClient cliente, Guid pedidoId, Guid promocionId) =>
        cliente.PutAsJsonAsync($"/api/pedidos/{pedidoId}/promocion", new { promocionId }, Json.Opciones);

    private static Task<HttpResponseMessage> AsignarClienteAsync(HttpClient cliente, Guid pedidoId, Guid? clienteId) =>
        cliente.PutAsJsonAsync($"/api/pedidos/{pedidoId}/cliente", new { clienteId }, Json.Opciones);

    private static async Task<PedidoDto> LeerPedidoAsync(HttpResponseMessage resp)
    {
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
    }

    private static async Task<ClienteDto> RegistrarClienteAsync(HttpClient cajero, string tipo = "Cliente")
    {
        var resp = await cajero.PostAsJsonAsync("/api/clientes",
            new { tipo, nombres = Json.Unico("Cliente promo"), telefono = "987654321" }, Json.Opciones);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<ClienteDto>(Json.Opciones))!;
    }

    // ---------- CU-40: catálogo (RN-103, RN-107) ----------

    [Fact]
    public async Task Crear_promocion_201()
    {
        var e = await PrepararAsync();

        var resp = await e.Duenio.PostAsJsonAsync(Ruta,
            Promo([e.LocalId], "MontoFijo", 12.50m, "Colaboradores", Hoy, Hoy.AddDays(15), nombre: "Fin de año"), Json.Opciones);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var promo = (await resp.Content.ReadFromJsonAsync<PromocionDto>(Json.Opciones))!;

        Assert.Equal($"{Ruta}/{promo.Id}", resp.Headers.Location!.AbsolutePath);
        Assert.Equal("Fin de año", promo.Nombre);
        Assert.Equal(TipoDescuento.MontoFijo, promo.TipoDescuento);
        Assert.Equal(12.50m, promo.Valor);
        Assert.Equal(PublicoPromocion.Colaboradores, promo.DirigidaA);
        Assert.Equal(Hoy.AddDays(15), promo.VigenteHasta);
        var sede = Assert.Single(promo.Sedes);
        Assert.Equal(e.LocalId, sede.LocalId);
        Assert.False(string.IsNullOrEmpty(sede.Nombre));
    }

    [Fact]
    public async Task Actualizar_reemplaza_sus_sedes_200()
    {
        var e = await PrepararAsync();
        var otroLocal = await api.CrearLocalAsync();
        var promo = await CrearPromoAsync(e);

        var resp = await e.Duenio.PutAsJsonAsync($"{Ruta}/{promo.Id}", Promo([otroLocal], valor: 25m, activa: false, version: promo.Version), Json.Opciones);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var editada = (await resp.Content.ReadFromJsonAsync<PromocionDto>(Json.Opciones))!;

        Assert.Equal(25m, editada.Valor);
        Assert.False(editada.Activa);
        Assert.Equal([otroLocal], editada.Sedes.Select(s => s.LocalId));
    }

    [Fact]
    public async Task Listar_vigentes_por_sede()
    {
        var e = await PrepararAsync();
        var vigente = await CrearPromoAsync(e);
        await CrearPromoAsync(e.Duenio, Promo([e.LocalId], desde: Hoy.AddDays(-10), hasta: Hoy.AddDays(-1))); // vencida
        await CrearPromoAsync(e.Duenio, Promo([e.LocalId], desde: Hoy.AddDays(3)));                          // aún no empieza
        await CrearPromoAsync(e.Duenio, Promo([e.LocalId], activa: false));                                   // desactivada

        var todas = await e.Duenio.GetFromJsonAsync<ResultadoPaginado<PromocionDto>>($"{Ruta}?localId={e.LocalId}", Json.Opciones);
        var vigentes = await e.Duenio.GetFromJsonAsync<ResultadoPaginado<PromocionDto>>(
            $"{Ruta}?localId={e.LocalId}&vigentesHoy=true", Json.Opciones);

        Assert.Equal(4, todas!.Total);
        Assert.Equal([vigente.Id], vigentes!.Items.Select(p => p.Id));
    }

    [Fact]
    public async Task Listar_filtra_por_situacion()
    {
        var e = await PrepararAsync();
        var ids = new Dictionary<SituacionPromocion, List<Guid>>
        {
            [SituacionPromocion.Vigente] =
            [
                (await CrearPromoAsync(e.Duenio, Promo([e.LocalId], desde: Hoy, hasta: Hoy))).Id, // empieza y termina hoy
                (await CrearPromoAsync(e)).Id,                                                     // sin fin
            ],
            [SituacionPromocion.Programada] = [(await CrearPromoAsync(e.Duenio, Promo([e.LocalId], desde: Hoy.AddDays(1)))).Id],
            [SituacionPromocion.Vencida] =
                [(await CrearPromoAsync(e.Duenio, Promo([e.LocalId], desde: Hoy.AddDays(-9), hasta: Hoy.AddDays(-1)))).Id],
            [SituacionPromocion.Inactiva] =
            [
                (await CrearPromoAsync(e.Duenio, Promo([e.LocalId], desde: Hoy.AddDays(-9), hasta: Hoy.AddDays(-1), activa: false))).Id,
                (await CrearPromoAsync(e.Duenio, Promo([e.LocalId], desde: Hoy.AddDays(1), activa: false))).Id,
            ],
        };

        foreach (var (situacion, esperadas) in ids)
        {
            var lista = await e.Duenio.GetFromJsonAsync<ResultadoPaginado<PromocionDto>>(
                $"{Ruta}?localId={e.LocalId}&situacion={situacion}", Json.Opciones);

            Assert.Equal(esperadas.Order(), lista!.Items.Select(p => p.Id).Order());
            Assert.Equal(esperadas.Count, lista.Total);
            Assert.All(lista.Items, p => Assert.Equal(situacion, p.Situacion)); // el filtro y el DTO no se contradicen
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await e.Duenio.GetAsync($"{Ruta}?situacion=Otra")).StatusCode);
    }

    [Theory]
    [InlineData("Porcentaje", 120, 0, 0, true)]   // porcentaje > 100
    [InlineData("MontoFijo", 10.555, 0, 0, true)] // 3 decimales
    [InlineData("MontoFijo", 0, 0, 0, true)]      // valor 0
    [InlineData("Porcentaje", 10, 0, -1, true)]   // fin antes del inicio
    [InlineData("Porcentaje", 10, 0, 0, false)]   // sin sedes
    public async Task Datos_invalidos_400(string tipo, double valor, int desde, int hasta, bool conSede)
    {
        var e = await PrepararAsync();

        var resp = await e.Duenio.PostAsJsonAsync(Ruta,
            Promo(conSede ? [e.LocalId] : [], tipo, (decimal)valor, desde: Hoy.AddDays(desde), hasta: Hoy.AddDays(hasta)),
            Json.Opciones);

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Sede_inexistente_404()
    {
        var e = await PrepararAsync();

        var resp = await e.Duenio.PostAsJsonAsync(Ruta, Promo([e.LocalId, Guid.NewGuid()]), Json.Opciones);

        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task Personal_del_local_no_gestiona_promociones_403()
    {
        var e = await PrepararAsync();

        foreach (var personal in new[] { e.Admin, e.Cajero, e.Mesero })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await personal.GetAsync(Ruta)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await personal.PostAsJsonAsync(Ruta, Promo([e.LocalId]), Json.Opciones)).StatusCode);
        }
    }

    [Fact]
    public async Task Promocion_inexistente_404()
    {
        var e = await PrepararAsync();
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await e.Duenio.GetAsync($"{Ruta}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await e.Duenio.PutAsJsonAsync($"{Ruta}/{id}", Promo([e.LocalId]), Json.Opciones)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await e.Duenio.DeleteAsync($"{Ruta}/{id}")).StatusCode);
    }

    [Fact]
    public async Task Eliminar_sin_uso_204()
    {
        var e = await PrepararAsync();
        var promo = await CrearPromoAsync(e);

        Assert.Equal(HttpStatusCode.NoContent, (await e.Duenio.DeleteAsync($"{Ruta}/{promo.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await e.Duenio.GetAsync($"{Ruta}/{promo.Id}")).StatusCode);
    }

    [Fact]
    public async Task Eliminar_en_uso_409()
    {
        var e = await PrepararAsync();
        var promo = await CrearPromoAsync(e);
        var pedido = await AbiertoAsync(e, e.Lomo);
        await LeerPedidoAsync(await AplicarAsync(e.Cajero, pedido.Id, promo.Id));

        Assert.Equal(HttpStatusCode.Conflict, (await e.Duenio.DeleteAsync($"{Ruta}/{promo.Id}")).StatusCode);
    }

    [Fact]
    public async Task Usada_en_la_lista_y_en_el_detalle()
    {
        var e = await PrepararAsync();
        var usada = await CrearPromoAsync(e);
        var libre = await CrearPromoAsync(e);
        Assert.False(usada.Usada);
        await LeerPedidoAsync(await AplicarAsync(e.Cajero, (await AbiertoAsync(e, e.Lomo)).Id, usada.Id));

        var lista = await e.Duenio.GetFromJsonAsync<ResultadoPaginado<PromocionDto>>($"{Ruta}?localId={e.LocalId}", Json.Opciones);
        var detalle = await e.Duenio.GetFromJsonAsync<PromocionDto>($"{Ruta}/{usada.Id}", Json.Opciones);

        Assert.True(lista!.Items.Single(p => p.Id == usada.Id).Usada);
        Assert.False(lista.Items.Single(p => p.Id == libre.Id).Usada);
        Assert.True(detalle!.Usada);
    }

    [Fact]
    public async Task Quitada_del_pedido_deja_de_estar_usada_y_se_borra_204()
    {
        var e = await PrepararAsync();
        var promo = await CrearPromoAsync(e);
        var pedido = await AbiertoAsync(e, e.Lomo);
        await LeerPedidoAsync(await AplicarAsync(e.Cajero, pedido.Id, promo.Id));
        await LeerPedidoAsync(await e.Cajero.DeleteAsync($"/api/pedidos/{pedido.Id}/promocion"));

        Assert.False((await e.Duenio.GetFromJsonAsync<PromocionDto>($"{Ruta}/{promo.Id}", Json.Opciones))!.Usada);
        Assert.Equal(HttpStatusCode.NoContent, (await e.Duenio.DeleteAsync($"{Ruta}/{promo.Id}")).StatusCode);
    }

    // ---------- CU-53: cliente del pedido (RN-106) ----------

    [Fact]
    public async Task Asignar_cliente_200_y_quitarlo()
    {
        var e = await PrepararAsync();
        var cliente = await RegistrarClienteAsync(e.Cajero);
        var pedido = await AbiertoAsync(e, e.Lomo);

        var conCliente = await LeerPedidoAsync(await AsignarClienteAsync(e.Cajero, pedido.Id, cliente.Id));
        Assert.Equal(new ClientePedidoDto(cliente.Id, cliente.Nombres, TipoCliente.Cliente), conCliente.Cliente);

        var leido = await e.Mesero.GetFromJsonAsync<PedidoDto>($"/api/pedidos/{pedido.Id}", Json.Opciones);
        Assert.Equal(cliente.Id, leido!.Cliente!.Id);

        var sinCliente = await LeerPedidoAsync(await AsignarClienteAsync(e.Cajero, pedido.Id, null));
        Assert.Null(sinCliente.Cliente);
    }

    [Fact]
    public async Task Cliente_anonimizado_422()
    {
        var e = await PrepararAsync();
        var cliente = await RegistrarClienteAsync(e.Cajero);
        (await e.Cajero.PostAsync($"/api/clientes/{cliente.Id}/anonimizar", null)).EnsureSuccessStatusCode();
        var pedido = await AbiertoAsync(e, e.Lomo);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await AsignarClienteAsync(e.Cajero, pedido.Id, cliente.Id)).StatusCode);
    }

    [Fact]
    public async Task Cliente_inexistente_404()
    {
        var e = await PrepararAsync();
        var pedido = await AbiertoAsync(e, e.Lomo);

        Assert.Equal(HttpStatusCode.NotFound, (await AsignarClienteAsync(e.Cajero, pedido.Id, Guid.NewGuid())).StatusCode);
    }

    [Fact]
    public async Task Pedido_cerrado_422()
    {
        var e = await PrepararAsync();
        var cliente = await RegistrarClienteAsync(e.Cajero);
        var promo = await CrearPromoAsync(e);
        var pedido = await AbiertoAsync(e, e.Lomo);
        (await e.Admin.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/cancelar", new { motivo = "Se fue" })).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await AsignarClienteAsync(e.Cajero, pedido.Id, cliente.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await AplicarAsync(e.Cajero, pedido.Id, promo.Id)).StatusCode);
    }

    [Fact]
    public async Task Mesero_sin_permiso_403()
    {
        var e = await PrepararAsync();
        var promo = await CrearPromoAsync(e);
        var pedido = await AbiertoAsync(e, e.Lomo);

        Assert.Equal(HttpStatusCode.Forbidden, (await AsignarClienteAsync(e.Mesero, pedido.Id, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await AplicarAsync(e.Mesero, pedido.Id, promo.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Mesero.GetAsync($"/api/pedidos/{pedido.Id}/promociones")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Mesero.DeleteAsync($"/api/pedidos/{pedido.Id}/promocion")).StatusCode);
    }

    [Fact]
    public async Task Pedido_de_otro_local_404()
    {
        var e = await PrepararAsync();
        var otro = await PrepararAsync();
        var promo = await CrearPromoAsync(e);
        var pedido = await AbiertoAsync(e, e.Lomo);

        Assert.Equal(HttpStatusCode.NotFound, (await AsignarClienteAsync(otro.Cajero, pedido.Id, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AplicarAsync(otro.Cajero, pedido.Id, promo.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otro.Cajero.GetAsync($"/api/pedidos/{pedido.Id}/promociones")).StatusCode);
    }

    [Fact]
    public async Task Quitar_cliente_con_promo_para_clientes_422()
    {
        var e = await PrepararAsync();
        var cliente = await RegistrarClienteAsync(e.Cajero);
        var promo = await CrearPromoAsync(e, dirigidaA: "Clientes");
        var pedido = await AbiertoAsync(e, e.Lomo);
        await LeerPedidoAsync(await AsignarClienteAsync(e.Cajero, pedido.Id, cliente.Id));
        await LeerPedidoAsync(await AplicarAsync(e.Cajero, pedido.Id, promo.Id));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await AsignarClienteAsync(e.Cajero, pedido.Id, null)).StatusCode);
    }

    // ---------- CU-54: aplicar (RN-55, RN-104, RN-105) ----------

    [Fact]
    public async Task Aplicar_porcentaje_200_y_se_recalcula_al_agregar_y_quitar_platos()
    {
        var e = await PrepararAsync();
        var promo = await CrearPromoAsync(e, valor: 10m);
        var pedido = await AbiertoAsync(e, e.Lomo);

        var aplicado = await LeerPedidoAsync(await AplicarAsync(e.Cajero, pedido.Id, promo.Id));
        Assert.Equal(6m, aplicado.Descuento);
        Assert.Equal(54m, aplicado.Total);
        Assert.Equal(new PromocionPedidoDto(promo.Id, promo.Nombre, TipoDescuento.Porcentaje, 10m, PublicoPromocion.Todos), aplicado.Promocion);

        var conGaseosa = await LeerPedidoAsync(await e.Mesero.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/detalles",
            new { detalles = new[] { new { productoId = e.Gaseosa, cantidad = 2 } } }, Json.Opciones));
        Assert.Equal(7m, conGaseosa.Descuento);   // 10 % de 70
        Assert.Equal(63m, conGaseosa.Total);

        var gaseosa = conGaseosa.Detalles.Single(d => d.ProductoId == e.Gaseosa);
        var sinGaseosa = await LeerPedidoAsync(await e.Admin.PostAsJsonAsync(
            $"/api/pedidos/{pedido.Id}/detalles/{gaseosa.Id}/cancelar", new { motivo = "Ya no quiere", preparado = false }, Json.Opciones));
        Assert.Equal(6m, sinGaseosa.Descuento);
    }

    [Fact]
    public async Task Aplicar_monto_fijo_200_con_tope_en_el_subtotal()
    {
        var e = await PrepararAsync();
        var promo = await CrearPromoAsync(e, "MontoFijo", 10m);
        var pedido = await AbiertoAsync(e, e.Gaseosa);

        var aplicado = await LeerPedidoAsync(await AplicarAsync(e.Cajero, pedido.Id, promo.Id));

        Assert.Equal(5m, aplicado.Descuento);
        Assert.Equal(0m, aplicado.Total);
    }

    [Fact]
    public async Task Promo_vencida_inactiva_o_de_otra_sede_422()
    {
        var e = await PrepararAsync();
        var otroLocal = await api.CrearLocalAsync();
        var vencida = await CrearPromoAsync(e.Duenio, Promo([e.LocalId], desde: Hoy.AddDays(-10), hasta: Hoy.AddDays(-1)));
        var inactiva = await CrearPromoAsync(e.Duenio, Promo([e.LocalId], activa: false));
        var deOtraSede = await CrearPromoAsync(e.Duenio, Promo([otroLocal]));
        var pedido = await AbiertoAsync(e, e.Lomo);

        foreach (var promo in new[] { vencida, inactiva, deOtraSede })
        {
            var resp = await AplicarAsync(e.Cajero, pedido.Id, promo.Id);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        }
    }

    [Fact]
    public async Task Promo_para_clientes_o_colaboradores_segun_el_cliente_del_pedido()
    {
        var e = await PrepararAsync();
        var paraClientes = await CrearPromoAsync(e, dirigidaA: "Clientes");
        var paraColaboradores = await CrearPromoAsync(e, dirigidaA: "Colaboradores");
        var cliente = await RegistrarClienteAsync(e.Cajero);
        var pedido = await AbiertoAsync(e, e.Lomo);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await AplicarAsync(e.Cajero, pedido.Id, paraClientes.Id)).StatusCode);

        await LeerPedidoAsync(await AsignarClienteAsync(e.Cajero, pedido.Id, cliente.Id));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await AplicarAsync(e.Cajero, pedido.Id, paraColaboradores.Id)).StatusCode);
        await LeerPedidoAsync(await AplicarAsync(e.Cajero, pedido.Id, paraClientes.Id));
    }

    [Fact]
    public async Task Pedido_dividido_422()
    {
        var e = await PrepararAsync();
        var promo = await CrearPromoAsync(e);
        var pedido = await AbiertoAsync(e, e.Lomo);
        (await e.Mesero.PostAsync($"/api/pedidos/{pedido.Id}/pedir-cuenta", null)).EnsureSuccessStatusCode();
        (await e.Cajero.PutAsJsonAsync($"/api/pedidos/{pedido.Id}/division", new { modo = "PartesIguales", partes = 2 }, Json.Opciones))
            .EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await AplicarAsync(e.Cajero, pedido.Id, promo.Id)).StatusCode);
    }

    [Fact]
    public async Task Promo_inexistente_404_y_sin_promocion_400()
    {
        var e = await PrepararAsync();
        var pedido = await AbiertoAsync(e, e.Lomo);

        Assert.Equal(HttpStatusCode.NotFound, (await AplicarAsync(e.Cajero, pedido.Id, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await e.Cajero.PutAsJsonAsync($"/api/pedidos/{pedido.Id}/promocion", new { }, Json.Opciones)).StatusCode);
    }

    [Fact]
    public async Task Listar_aplicables_solo_trae_las_que_cumplen_de_mayor_a_menor_descuento()
    {
        var e = await PrepararAsync();
        var diez = await CrearPromoAsync(e, valor: 10m);
        var quince = await CrearPromoAsync(e, "MontoFijo", 15m);
        await CrearPromoAsync(e, dirigidaA: "Colaboradores");
        await CrearPromoAsync(e.Duenio, Promo([e.LocalId], desde: Hoy.AddDays(-10), hasta: Hoy.AddDays(-1)));
        await CrearPromoAsync(e.Duenio, Promo([await api.CrearLocalAsync()]));
        var pedido = await AbiertoAsync(e, e.Lomo);

        var aplicables = (await e.Cajero.GetFromJsonAsync<List<PromocionAplicableDto>>(
            $"/api/pedidos/{pedido.Id}/promociones", Json.Opciones))!;

        Assert.Equal([quince.Id, diez.Id], aplicables.Select(p => p.Id));
        Assert.Equal([15m, 6m], aplicables.Select(p => p.Descuento));
    }

    [Fact]
    public async Task Descuento_manual_quita_la_promocion_200()
    {
        var e = await PrepararAsync();
        var promo = await CrearPromoAsync(e);
        var pedido = await AbiertoAsync(e, e.Lomo);
        await LeerPedidoAsync(await AplicarAsync(e.Cajero, pedido.Id, promo.Id));

        var manual = await LeerPedidoAsync(await e.Admin.PutAsJsonAsync($"/api/pedidos/{pedido.Id}/descuento", new { monto = 20m }, Json.Opciones));

        Assert.Null(manual.Promocion);
        Assert.Equal(20m, manual.Descuento);
    }

    [Fact]
    public async Task Quitar_promocion_200_deja_el_descuento_en_cero()
    {
        var e = await PrepararAsync();
        var promo = await CrearPromoAsync(e);
        var pedido = await AbiertoAsync(e, e.Lomo);
        await LeerPedidoAsync(await AplicarAsync(e.Cajero, pedido.Id, promo.Id));

        var sinPromo = await LeerPedidoAsync(await e.Cajero.DeleteAsync($"/api/pedidos/{pedido.Id}/promocion"));

        Assert.Null(sinPromo.Promocion);
        Assert.Equal(0m, sinPromo.Descuento);
        Assert.Equal(60m, sinPromo.Total);
    }

    [Fact]
    public async Task Editar_promocion_no_cambia_los_pedidos_que_la_tienen()
    {
        var e = await PrepararAsync();
        var promo = await CrearPromoAsync(e, valor: 10m);
        var pedido = await AbiertoAsync(e, e.Lomo);
        await LeerPedidoAsync(await AplicarAsync(e.Cajero, pedido.Id, promo.Id));

        (await e.Duenio.PutAsJsonAsync($"{Ruta}/{promo.Id}", Promo([e.LocalId], valor: 50m, activa: false, version: promo.Version), Json.Opciones))
            .EnsureSuccessStatusCode();
        var conGaseosa = await LeerPedidoAsync(await e.Mesero.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/detalles",
            new { detalles = new[] { new { productoId = e.Gaseosa } } }, Json.Opciones));

        Assert.Equal(10m, conGaseosa.Promocion!.Valor);
        Assert.Equal(6.5m, conGaseosa.Descuento); // 10 % de 65, no 50 %
    }

    [Fact]
    public async Task Pedido_con_promocion_se_cobra_por_su_total()
    {
        var e = await PrepararAsync();
        var promo = await CrearPromoAsync(e, valor: 25m);
        var pedido = await AbiertoAsync(e, e.Lomo);
        await LeerPedidoAsync(await AplicarAsync(e.Cajero, pedido.Id, promo.Id));
        (await e.Mesero.PostAsync($"/api/pedidos/{pedido.Id}/pedir-cuenta", null)).EnsureSuccessStatusCode();
        (await e.Cajero.PostAsJsonAsync("/api/caja/turnos", new { montoInicial = 0m })).EnsureSuccessStatusCode();

        var resp = await e.Cajero.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/pagos", new { metodo = "Efectivo", monto = 45m }, Json.Opciones);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var cuentas = (await resp.Content.ReadFromJsonAsync<CuentasDelPedidoDto>(Json.Opciones))!;
        Assert.Equal(45m, cuentas.Total);
        Assert.Equal(0m, cuentas.Saldo);
    }
}
