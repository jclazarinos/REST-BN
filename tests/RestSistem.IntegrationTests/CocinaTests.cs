using System.Net;
using System.Net.Http.Json;
using System.Text;

using RestSistem.Application.Categorias;
using RestSistem.Application.Cocina;
using RestSistem.Application.Mesas;
using RestSistem.Application.Pedidos;
using RestSistem.Application.Productos;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// CU-23 Ver la cola y el pase · CU-24 Cambiar el estado de un plato · CU-43 Entregar plato
/// · RN-33 (ciclo de cocina: solo avanza) · RN-34 (solo entra lo que se prepara).
/// Cada test usa un local NUEVO: su cola solo tiene los platos que el test pide.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class CocinaTests(ApiFactory api)
{
    private const string Ruta = "/api/cocina/platos";

    /// <summary>Un local con un plato de cocina (35), una gaseosa sin cocina (5) y la mesa 1; su mesero, cocinero y administrador.</summary>
    private sealed record Escenario(
        Guid LocalId, HttpClient Mesero, HttpClient Cocinero, HttpClient Admin, Guid Plato, Guid Gaseosa, MesaDto Mesa);

    private async Task<HttpClient> PersonalDeAsync(string rol, Guid localId) =>
        await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync(rol, localId), ApiFactory.PasswordPersonal);

    private async Task<Escenario> PrepararAsync()
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync();
        await api.CrearCajaAsync(localId); // RN-152: sin caja abierta no se abren pedidos

        var categoria = (await (await superAdmin.PostAsJsonAsync("/api/categorias", new { nombre = Json.Unico("Cocina") }))
            .Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones))!;
        var plato = await PublicarAsync(superAdmin, categoria.Id, localId, "Lomo saltado", 35m, requiereCocina: true);
        var gaseosa = await PublicarAsync(superAdmin, categoria.Id, localId, "Gaseosa", 5m, requiereCocina: false);

        var admin = await PersonalDeAsync("Administrador de local", localId);
        var mesa = (await (await admin.PostAsJsonAsync("/api/mesas", new { numero = 1, capacidad = 4 }))
            .Content.ReadFromJsonAsync<MesaDto>(Json.Opciones))!;

        return new Escenario(localId, await PersonalDeAsync("Mesero", localId), await PersonalDeAsync("Cocinero", localId),
            admin, plato, gaseosa, mesa);
    }

    private static async Task<Guid> PublicarAsync(HttpClient superAdmin, Guid categoriaId, Guid localId, string nombre, decimal precio, bool requiereCocina)
    {
        var producto = (await (await superAdmin.PostAsJsonAsync("/api/productos",
                new { categoriaId, nombre = Json.Unico(nombre), precioBase = precio, requiereCocina }))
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

    private static Task<PedidoDto> ParaLlevarAsync(HttpClient mesero, params Guid[] productos) =>
        PedirAsync(mesero, new { tipo = "ParaLlevar", detalles = productos.Select(p => new { productoId = p }).ToArray() });

    private static Guid PlatoDe(PedidoDto pedido, Guid productoId) => pedido.Detalles.Single(d => d.ProductoId == productoId).Id;

    private static async Task<List<PlatoCocinaDto>> ListarAsync(HttpClient cliente, string filtros = "")
    {
        var resp = await cliente.GetAsync($"{Ruta}{filtros}");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<List<PlatoCocinaDto>>(Json.Opciones))!;
    }

    private static Task<HttpResponseMessage> MarcarAsync(HttpClient cliente, Guid detalleId, string estado) =>
        cliente.PutAsJsonAsync($"{Ruta}/{detalleId}/estado", new { estado });

    private static Task<HttpResponseMessage> EntregarAsync(HttpClient cliente, PedidoDto pedido, Guid detalleId) =>
        cliente.PostAsync($"/api/pedidos/{pedido.Id}/detalles/{detalleId}/entregar", null);

    // ---------- CU-23: la cola y el pase · RN-34 ----------

    [Fact]
    public async Task Cola_muestra_pendientes_y_en_preparacion_en_orden_de_llegada()
    {
        var e = await PrepararAsync();
        var primero = await PedirAsync(e.Mesero, new { tipo = "Salon", mesaId = e.Mesa.Id, detalles = new[] { new { productoId = e.Plato, nota = "sin cebolla" } } });
        var segundo = await ParaLlevarAsync(e.Mesero, e.Plato);
        (await MarcarAsync(e.Cocinero, PlatoDe(segundo, e.Plato), "EnPreparacion")).EnsureSuccessStatusCode();

        var cola = await ListarAsync(e.Cocinero);

        Assert.Equal([PlatoDe(primero, e.Plato), PlatoDe(segundo, e.Plato)], cola.Select(p => p.Id));
        var dePrimero = cola[0];
        Assert.Equal(EstadoCocina.Pendiente, dePrimero.Estado);
        Assert.Equal(primero.Numero, dePrimero.PedidoNumero);
        Assert.Equal(1, dePrimero.MesaNumero);
        Assert.Equal("sin cebolla", dePrimero.Nota);
        Assert.Equal(EstadoCocina.EnPreparacion, cola[1].Estado);
        Assert.Equal(TipoPedido.ParaLlevar, cola[1].Tipo);
        Assert.Null(cola[1].MesaNumero);
        Assert.NotNull(cola[1].IniciadoEn);
    }

    [Fact]
    public async Task Bebida_no_entra_a_la_cola_pero_si_al_pase()
    {
        // RN-34: lo que no se prepara nace Listo (RN-66): no ocupa a la cocina, pero el mesero debe llevarlo.
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato, e.Gaseosa);

        var cola = await ListarAsync(e.Cocinero);
        var pase = await ListarAsync(e.Mesero, "?estado=Listo"); // el Mesero tiene cocina.ver

        Assert.Equal(PlatoDe(pedido, e.Plato), Assert.Single(cola).Id);
        Assert.Equal(PlatoDe(pedido, e.Gaseosa), Assert.Single(pase).Id);
    }

    // ---------- RN-134: el plato dice de qué mesero es ----------

    [Fact]
    public async Task Cola_y_pase_dicen_de_que_mesero_es_cada_plato()
    {
        // El pase muestra los platos de todo el local, pero cada mesero solo entrega los suyos (RN-32).
        var e = await PrepararAsync();
        var otroMesero = await PersonalDeAsync("Mesero", e.LocalId);
        var mio = await ParaLlevarAsync(e.Mesero, e.Plato, e.Gaseosa);
        var ajeno = await ParaLlevarAsync(otroMesero, e.Plato, e.Gaseosa);
        Assert.NotEqual(mio.MeseroId, ajeno.MeseroId);

        var cola = await ListarAsync(e.Cocinero);
        var pase = await ListarAsync(e.Mesero, "?estado=Listo");

        foreach (var platos in new[] { cola, pase })
        {
            Assert.Equal(2, platos.Count);
            foreach (var pedido in new[] { mio, ajeno })
            {
                var plato = platos.Single(p => p.PedidoId == pedido.Id);
                Assert.Equal(pedido.MeseroId, plato.MeseroId);
                Assert.Equal(pedido.Mesero, plato.Mesero);
            }
        }
    }

    [Fact]
    public async Task Avanzar_plato_responde_con_su_mesero()
    {
        // El mesero del pedido, no el cocinero que lo avanza.
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);

        var resp = await MarcarAsync(e.Cocinero, PlatoDe(pedido, e.Plato), "EnPreparacion");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var plato = (await resp.Content.ReadFromJsonAsync<PlatoCocinaDto>(Json.Opciones))!;

        Assert.Equal(pedido.MeseroId, plato.MeseroId);
        Assert.Equal(pedido.Mesero, plato.Mesero);
    }

    [Fact]
    public async Task Cola_excluye_cancelados_y_otros_locales()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato, e.Plato);
        var quitado = pedido.Detalles[0].Id;
        (await e.Admin.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/detalles/{quitado}/cancelar", new { motivo = "Se equivocó", preparado = false })).EnsureSuccessStatusCode();
        var otro = await PrepararAsync();
        await ParaLlevarAsync(otro.Mesero, otro.Plato);

        var cola = await ListarAsync(e.Cocinero);

        Assert.Equal(pedido.Detalles[1].Id, Assert.Single(cola).Id);
    }

    [Fact]
    public async Task Sin_token_401()
    {
        var resp = await api.CreateClient().GetAsync(Ruta);

        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Sin_cocina_ver_403()
    {
        var e = await PrepararAsync();
        var cajero = await PersonalDeAsync("Cajero", e.LocalId); // cobra, no mira la cocina

        var resp = await cajero.GetAsync(Ruta);

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Theory]
    [InlineData("Entregado")]
    [InlineData("Cancelado")]
    [InlineData("Volando")]
    public async Task Listar_estado_que_no_es_trabajo_pendiente_400(string estado)
    {
        var e = await PrepararAsync();

        var resp = await e.Cocinero.GetAsync($"{Ruta}?estado={estado}");

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    // ---------- CU-24: cambiar el estado · RN-33 ----------

    [Fact]
    public async Task Cocinero_avanza_plato_200()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);
        var plato = PlatoDe(pedido, e.Plato);

        var empezado = await MarcarAsync(e.Cocinero, plato, "EnPreparacion");
        var terminado = await MarcarAsync(e.Cocinero, plato, "Listo");
        var dto = (await terminado.Content.ReadFromJsonAsync<PlatoCocinaDto>(Json.Opciones))!;

        Assert.Equal(HttpStatusCode.OK, empezado.StatusCode);
        Assert.Equal(HttpStatusCode.OK, terminado.StatusCode);
        Assert.Equal(EstadoCocina.Listo, dto.Estado);
        Assert.NotNull(dto.IniciadoEn);
        Assert.NotNull(dto.ListoEn);
        Assert.Empty(await ListarAsync(e.Cocinero)); // salió de la cola…
        Assert.Equal(plato, Assert.Single(await ListarAsync(e.Cocinero, "?estado=Listo")).Id); // …y está en el pase
    }

    [Fact]
    public async Task Mesero_no_avanza_platos_403()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);

        var resp = await MarcarAsync(e.Mesero, PlatoDe(pedido, e.Plato), "Listo");

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Plato_de_otro_local_404()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);
        var cocineroDeOtroLocal = await PersonalDeAsync("Cocinero", await api.CrearLocalAsync());

        var ajeno = await MarcarAsync(cocineroDeOtroLocal, PlatoDe(pedido, e.Plato), "Listo");
        var inexistente = await MarcarAsync(e.Cocinero, Guid.NewGuid(), "Listo");

        Assert.Equal(HttpStatusCode.NotFound, ajeno.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, inexistente.StatusCode);
    }

    [Theory]
    [InlineData("{\"estado\":\"Entregado\"}")]
    [InlineData("{\"estado\":\"Pendiente\"}")]
    [InlineData("{}")]
    public async Task Destino_no_permitido_400(string json)
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);

        var resp = await e.Cocinero.PutAsync($"{Ruta}/{PlatoDe(pedido, e.Plato)}/estado",
            new StringContent(json, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Retroceder_un_plato_422()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);
        var plato = PlatoDe(pedido, e.Plato);
        (await MarcarAsync(e.Cocinero, plato, "Listo")).EnsureSuccessStatusCode();

        var resp = await MarcarAsync(e.Cocinero, plato, "EnPreparacion");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains("solo avanza", await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Avanzar_plato_cancelado_422()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);
        var plato = PlatoDe(pedido, e.Plato);
        (await e.Admin.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/detalles/{plato}/cancelar", new { motivo = "Se equivocó", preparado = false })).EnsureSuccessStatusCode();

        var resp = await MarcarAsync(e.Cocinero, plato, "EnPreparacion");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    // ---------- CU-43: entregar ----------

    [Fact]
    public async Task Mesero_entrega_plato_listo_200()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);
        var plato = PlatoDe(pedido, e.Plato);
        (await MarcarAsync(e.Cocinero, plato, "Listo")).EnsureSuccessStatusCode();

        var resp = await EntregarAsync(e.Mesero, pedido, plato);
        var entregado = (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!.Detalles.Single();

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(EstadoCocina.Entregado, entregado.EstadoCocina);
        Assert.Empty(await ListarAsync(e.Mesero, "?estado=Listo")); // salió del pase
        var tiempos = await api.ConDbAsync(db => Task.FromResult(db.PedidoDetalles.Single(d => d.Id == plato)));
        Assert.NotNull(tiempos.EntregadoEn);
    }

    [Fact]
    public async Task Entregar_plato_no_listo_422()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);

        var resp = await EntregarAsync(e.Mesero, pedido, PlatoDe(pedido, e.Plato));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains("Listo", await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Cocinero_no_entrega_403()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Gaseosa); // nace Listo

        var resp = await EntregarAsync(e.Cocinero, pedido, PlatoDe(pedido, e.Gaseosa));

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Mesero_no_entrega_en_pedido_ajeno_404()
    {
        // RN-32: sin pedidos.ver_todos, el pedido de otro mesero "no existe" para él.
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Gaseosa);
        var otroMesero = await PersonalDeAsync("Mesero", e.LocalId);

        var ajeno = await EntregarAsync(otroMesero, pedido, PlatoDe(pedido, e.Gaseosa));
        var platoInexistente = await EntregarAsync(e.Mesero, pedido, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.NotFound, ajeno.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, platoInexistente.StatusCode);
    }
}
