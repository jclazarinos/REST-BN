using System.Net;
using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Categorias;
using RestSistem.Application.Common.Models;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Application.Mesas;
using RestSistem.Application.Pedidos;
using RestSistem.Application.Productos;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// CU-17 Tomar pedido · CU-18 Agregar platos · RN-24/27/28/29 · RN-64 (una mesa, un pedido) · RN-65 (mesa válida)
/// · RN-66 (sin cocina nace Listo) · RN-70 (número por local y día) · RN-72 (delivery aparte)
/// · CU-19 Ver pedidos · RN-23 (solo el local de la sesión) · RN-31 (total calculado) · RN-32 (sin ver_todos, solo los propios)
/// · CU-20 Pedir la cuenta · CU-21 Cancelar · CU-22 Descuento · CU-42 Quitar un plato · RN-30/67/68/69/71.
/// Cada test usa un local NUEVO: su numeración del día empieza en #1 y su carta solo tiene lo que el test publica.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class PedidosTests(ApiFactory api)
{
    private const string Ruta = "/api/pedidos";

    /// <summary>Un local listo para atender: carta con un plato (35 en la sede) y una gaseosa sin cocina (5), y la mesa 1.</summary>
    private sealed record Escenario(
        Guid LocalId, HttpClient SuperAdmin, HttpClient Admin, HttpClient Mesero, Guid Plato, Guid Gaseosa, MesaDto Mesa);

    private async Task<HttpClient> PersonalDeAsync(string rol, Guid localId) =>
        await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync(rol, localId), ApiFactory.PasswordPersonal);

    private async Task<Escenario> PrepararAsync()
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync();
        await api.CrearCajaAsync(localId); // RN-152: sin caja abierta no se abren pedidos

        var categoria = (await (await superAdmin.PostAsJsonAsync("/api/categorias", new { nombre = Json.Unico("Pedidos") }))
            .Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones))!;
        var plato = await PublicarAsync(superAdmin, categoria.Id, localId, "Ají de gallina", precioBase: 30m, precioSede: 35m, requiereCocina: true);
        var gaseosa = await PublicarAsync(superAdmin, categoria.Id, localId, "Gaseosa", precioBase: 5m, precioSede: 5m, requiereCocina: false);

        var admin = await PersonalDeAsync("Administrador de local", localId);
        var mesa = (await (await admin.PostAsJsonAsync("/api/mesas", new { numero = 1, capacidad = 4 }))
            .Content.ReadFromJsonAsync<MesaDto>(Json.Opciones))!;

        return new Escenario(localId, superAdmin, admin, await PersonalDeAsync("Mesero", localId), plato, gaseosa, mesa);
    }

    private static async Task<Guid> PublicarAsync(
        HttpClient superAdmin, Guid categoriaId, Guid localId, string nombre, decimal precioBase, decimal precioSede, bool requiereCocina)
    {
        var resp = await superAdmin.PostAsJsonAsync("/api/productos",
            new { categoriaId, nombre = Json.Unico(nombre), precioBase, requiereCocina });
        var producto = (await resp.Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones))!;
        (await superAdmin.PutAsJsonAsync($"/api/productos/{producto.Id}/locales/{localId}", new { precio = precioSede, anterior = (object?)null })).EnsureSuccessStatusCode();
        return producto.Id;
    }

    private static async Task<PedidoDto> CrearAsync(HttpClient cliente, object cuerpo)
    {
        var resp = await cliente.PostAsJsonAsync(Ruta, cuerpo, Json.Opciones);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
    }

    private static Task<PedidoDto> ParaLlevarAsync(HttpClient cliente, Guid productoId) =>
        CrearAsync(cliente, new { tipo = "ParaLlevar", detalles = new[] { new { productoId } } });

    private static async Task<ResultadoPaginado<PedidoResumenDto>> ListarAsync(HttpClient cliente, string filtros = "")
    {
        var resp = await cliente.GetAsync($"{Ruta}{filtros}");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<ResultadoPaginado<PedidoResumenDto>>(Json.Opciones))!;
    }

    private static async Task PedirCuentaAsync(HttpClient cliente, Guid pedidoId) =>
        Assert.Equal(HttpStatusCode.OK, (await cliente.PostAsync($"{Ruta}/{pedidoId}/pedir-cuenta", null)).StatusCode);

    /// <summary>
    /// Lleva un plato al estado pedido por los caminos reales: la cocina lo avanza (CU-24) y el administrador lo
    /// entrega (CU-43). Lo que nace Listo (una gaseosa) no pasa por la cocina.
    /// </summary>
    private async Task PonerEnCocinaAsync(Escenario e, PedidoDto pedido, Guid detalleId, EstadoCocina estado)
    {
        var cocinero = await PersonalDeAsync("Cocinero", e.LocalId);
        async Task MarcarAsync(EstadoCocina destino) =>
            (await cocinero.PutAsJsonAsync($"/api/cocina/platos/{detalleId}/estado", new { estado = destino.ToString() }))
                .EnsureSuccessStatusCode();

        if (estado == EstadoCocina.EnPreparacion)
        {
            await MarcarAsync(EstadoCocina.EnPreparacion);
            return;
        }

        if (pedido.Detalles.Single(d => d.Id == detalleId).EstadoCocina != EstadoCocina.Listo)
        {
            await MarcarAsync(EstadoCocina.Listo);
        }

        if (estado == EstadoCocina.Entregado)
        {
            (await e.Admin.PostAsync($"{Ruta}/{pedido.Id}/detalles/{detalleId}/entregar", null)).EnsureSuccessStatusCode();
        }
    }

    private static Task<HttpResponseMessage> CancelarPlatoAsync(HttpClient cliente, PedidoDto pedido, Guid productoId, string? motivo) =>
        cliente.PostAsJsonAsync($"{Ruta}/{pedido.Id}/detalles/{pedido.Detalles.Single(d => d.ProductoId == productoId).Id}/cancelar",
            new { motivo });

    private static async Task<string> DetalleDelErrorAsync(HttpResponseMessage resp) => await resp.Content.ReadAsStringAsync();

    // ---------- CU-17: tomar pedido ----------

    [Fact]
    public async Task Crear_pedido_de_salon_201()
    {
        var e = await PrepararAsync();

        var resp = await e.Mesero.PostAsJsonAsync(Ruta, new
        {
            tipo = "Salon",
            mesaId = e.Mesa.Id,
            observaciones = "Cumpleaños",
            detalles = new object[]
            {
                new { productoId = e.Plato, cantidad = 2, nota = "sin ají" },
                new { productoId = e.Gaseosa, cantidad = 3 },
            },
        });

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var pedido = (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
        Assert.Equal($"/api/pedidos/{pedido.Id}", resp.Headers.Location?.AbsolutePath);
        Assert.Equal((TipoPedido.Salon, EstadoPedido.Abierto, 1), (pedido.Tipo, pedido.Estado, pedido.Numero));
        Assert.Equal(TimeProvider.System.HoyEnLima(), pedido.Fecha);
        Assert.Equal(1, pedido.MesaNumero);
        Assert.Equal("Mesero", pedido.Mesero);
        Assert.Equal(2 * 35m + 3 * 5m, pedido.Total); // precio de la SEDE (35), no el precio base (30)

        var plato = Assert.Single(pedido.Detalles, d => d.ProductoId == e.Plato);
        Assert.Equal(("sin ají", 35m, 70m), (plato.Nota, plato.PrecioUnitario, plato.Importe));

        // La mesa queda ocupada con este pedido (RN-25).
        var mesa = await e.Mesero.GetFromJsonAsync<MesaDto>($"/api/mesas/{e.Mesa.Id}", Json.Opciones);
        Assert.Equal(pedido.Id, mesa!.PedidoActivoId);
    }

    [Fact]
    public async Task Crear_para_llevar_sin_mesa_201()
    {
        var e = await PrepararAsync();

        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);

        Assert.Equal(TipoPedido.ParaLlevar, pedido.Tipo);
        Assert.Null(pedido.MesaId);
    }

    [Fact]
    public async Task Abrir_mesa_sin_platos_201()
    {
        var e = await PrepararAsync();

        var pedido = await CrearAsync(e.Mesero, new { tipo = "Salon", mesaId = e.Mesa.Id });

        Assert.Empty(pedido.Detalles);
        Assert.Equal(0m, pedido.Total);
        Assert.True((await e.Mesero.GetFromJsonAsync<MesaDto>($"/api/mesas/{e.Mesa.Id}", Json.Opciones))!.Ocupada);
    }

    [Fact]
    public async Task Cocinero_no_toma_pedidos_403()
    {
        var e = await PrepararAsync();
        var cocinero = await PersonalDeAsync("Cocinero", e.LocalId);

        var resp = await cocinero.PostAsJsonAsync(Ruta, new { tipo = "ParaLlevar" });

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Sin_token_401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().PostAsJsonAsync(Ruta, new { tipo = "ParaLlevar" })).StatusCode);
    }

    [Theory]
    [InlineData("{}")]                                                       // sin tipo
    [InlineData("""{ "tipo": "Banquete" }""")]                               // tipo inexistente
    [InlineData("""{ "tipo": "ParaLlevar", "detalles": [ { "cantidad": 1 } ] }""")] // plato sin producto
    public async Task Cuerpo_invalido_400(string json)
    {
        var e = await PrepararAsync();

        var resp = await e.Mesero.PostAsync(Ruta, new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Cantidad_cero_400()
    {
        var e = await PrepararAsync();

        var resp = await e.Mesero.PostAsJsonAsync(Ruta, new { tipo = "ParaLlevar", detalles = new[] { new { productoId = e.Plato, cantidad = 0 } } });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    // ---------- RN-27, RN-65, RN-64: la mesa ----------

    [Fact]
    public async Task Salon_sin_mesa_422()
    {
        var e = await PrepararAsync();

        var resp = await e.Mesero.PostAsJsonAsync(Ruta, new { tipo = "Salon" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Para_llevar_con_mesa_422()
    {
        var e = await PrepararAsync();

        var resp = await e.Mesero.PostAsJsonAsync(Ruta, new { tipo = "ParaLlevar", mesaId = e.Mesa.Id });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Mesa_de_otro_local_404()
    {
        var e = await PrepararAsync();
        var otro = await PrepararAsync();

        var resp = await e.Mesero.PostAsJsonAsync(Ruta, new { tipo = "Salon", mesaId = otro.Mesa.Id });

        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task Mesa_inactiva_422()
    {
        var e = await PrepararAsync();
        (await e.Admin.PutAsJsonAsync($"/api/mesas/{e.Mesa.Id}", new { numero = 1, capacidad = 4, activa = false, version = e.Mesa.Version })).EnsureSuccessStatusCode();

        var resp = await e.Mesero.PostAsJsonAsync(Ruta, new { tipo = "Salon", mesaId = e.Mesa.Id });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains("desactivada", await DetalleDelErrorAsync(resp));
    }

    [Fact]
    public async Task Segundo_pedido_en_mesa_ocupada_409()
    {
        var e = await PrepararAsync();
        await CrearAsync(e.Mesero, new { tipo = "Salon", mesaId = e.Mesa.Id });

        var resp = await e.Admin.PostAsJsonAsync(Ruta, new { tipo = "Salon", mesaId = e.Mesa.Id });

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        Assert.Contains("ya tiene un pedido abierto", await DetalleDelErrorAsync(resp));
    }

    [Fact]
    public async Task Delivery_por_aqui_422()
    {
        var e = await PrepararAsync();

        var resp = await e.Mesero.PostAsJsonAsync(Ruta, new { tipo = "Delivery" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    // ---------- RN-24: solo lo que está en la carta de hoy ----------

    [Fact]
    public async Task Producto_agotado_hoy_422()
    {
        var e = await PrepararAsync();
        (await e.Admin.PatchAsJsonAsync($"/api/carta/{e.Plato}/disponibilidad", new { agotado = true })).EnsureSuccessStatusCode();

        var resp = await e.Mesero.PostAsJsonAsync(Ruta, new { tipo = "ParaLlevar", detalles = new[] { new { productoId = e.Plato } } });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains("Ají de gallina", await DetalleDelErrorAsync(resp));
    }

    [Fact]
    public async Task Producto_no_publicado_en_el_local_422()
    {
        var e = await PrepararAsync();
        var otro = await PrepararAsync(); // su plato solo está publicado en SU local

        var resp = await e.Mesero.PostAsJsonAsync(Ruta, new { tipo = "ParaLlevar", detalles = new[] { new { productoId = otro.Plato } } });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Producto_inexistente_422_y_no_gasta_numero()
    {
        var e = await PrepararAsync();

        var resp = await e.Mesero.PostAsJsonAsync(Ruta, new { tipo = "ParaLlevar", detalles = new[] { new { productoId = Guid.NewGuid() } } });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains("inexistente", await DetalleDelErrorAsync(resp));
        Assert.Equal(1, (await ParaLlevarAsync(e.Mesero, e.Plato)).Numero); // se valida antes de pedir el número
    }

    // ---------- RN-28 y RN-66: precio congelado y lo que no se cocina ----------

    [Fact]
    public async Task Cambiar_precio_de_sede_no_cambia_el_pedido()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);

        (await e.SuperAdmin.PutAsJsonAsync($"/api/productos/{e.Plato}/locales/{e.LocalId}", new { precio = 50m, anterior = new { precio = 35m, visible = true } })).EnsureSuccessStatusCode();

        var despues = await e.Mesero.GetFromJsonAsync<PedidoDto>($"{Ruta}/{pedido.Id}", Json.Opciones);
        Assert.Equal(35m, Assert.Single(despues!.Detalles).PrecioUnitario);
    }

    [Fact]
    public async Task Bebida_sin_cocina_nace_Listo()
    {
        var e = await PrepararAsync();

        var pedido = await CrearAsync(e.Mesero, new
        {
            tipo = "ParaLlevar",
            detalles = new[] { new { productoId = e.Plato }, new { productoId = e.Gaseosa } },
        });

        Assert.Equal(EstadoCocina.Pendiente, pedido.Detalles.Single(d => d.ProductoId == e.Plato).EstadoCocina);
        Assert.Equal(EstadoCocina.Listo, pedido.Detalles.Single(d => d.ProductoId == e.Gaseosa).EstadoCocina);
    }

    // ---------- RN-70: número por local y día ----------

    [Fact]
    public async Task Numeros_correlativos_por_local_y_dia()
    {
        var e = await PrepararAsync();

        var primero = await ParaLlevarAsync(e.Mesero, e.Plato);
        var segundo = await CrearAsync(e.Admin, new { tipo = "Salon", mesaId = e.Mesa.Id });

        Assert.Equal((1, 2), (primero.Numero, segundo.Numero));
    }

    [Fact]
    public async Task Otro_local_empieza_en_1()
    {
        var a = await PrepararAsync();
        await ParaLlevarAsync(a.Mesero, a.Plato);
        await ParaLlevarAsync(a.Mesero, a.Plato);
        var b = await PrepararAsync();

        Assert.Equal(1, (await ParaLlevarAsync(b.Mesero, b.Plato)).Numero);
    }

    [Fact]
    public async Task Lo_de_ayer_no_cuenta_hoy_empieza_en_1()
    {
        var e = await PrepararAsync();
        var hoy = TimeProvider.System.HoyEnLima();
        await api.ConDbAsync(async db =>
        {
            db.ContadoresPedido.Add(new ContadorPedido { LocalId = e.LocalId, Fecha = hoy.AddDays(-1), Ultimo = 41 });
            return await db.SaveChangesAsync();
        });

        Assert.Equal(1, (await ParaLlevarAsync(e.Mesero, e.Plato)).Numero);
    }

    [Fact]
    public async Task Pedidos_simultaneos_no_repiten_numero()
    {
        var e = await PrepararAsync();

        // 15 peticiones a la vez: con MAX(numero) + 1 varias leerían el mismo máximo.
        var pedidos = await Task.WhenAll(Enumerable.Range(0, 15).Select(_ => ParaLlevarAsync(e.Mesero, e.Plato)));

        Assert.Equal(Enumerable.Range(1, 15), pedidos.Select(p => p.Numero).Order());
    }

    // ---------- CU-18: agregar platos ----------

    [Fact]
    public async Task Agregar_platos_200()
    {
        var e = await PrepararAsync();
        var pedido = await CrearAsync(e.Mesero, new { tipo = "Salon", mesaId = e.Mesa.Id });

        var resp = await e.Mesero.PostAsJsonAsync($"{Ruta}/{pedido.Id}/detalles",
            new { detalles = new object[] { new { productoId = e.Plato, cantidad = 2 }, new { productoId = e.Gaseosa } } });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var actualizado = (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
        Assert.Equal(2, actualizado.Detalles.Count);
        Assert.Equal(75m, actualizado.Total);
    }

    [Fact]
    public async Task Agregar_lista_vacia_400()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);

        var resp = await e.Mesero.PostAsJsonAsync($"{Ruta}/{pedido.Id}/detalles", new { detalles = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Agregar_a_pedido_inexistente_404()
    {
        var e = await PrepararAsync();

        var resp = await e.Mesero.PostAsJsonAsync($"{Ruta}/{Guid.NewGuid()}/detalles", new { detalles = new[] { new { productoId = e.Plato } } });

        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task Agregar_a_pedido_por_cobrar_422()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);
        await PedirCuentaAsync(e.Mesero, pedido.Id);

        var resp = await e.Mesero.PostAsJsonAsync($"{Ruta}/{pedido.Id}/detalles", new { detalles = new[] { new { productoId = e.Gaseosa } } });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains("PorCobrar", await DetalleDelErrorAsync(resp));
    }

    [Fact]
    public async Task Mesero_no_agrega_a_pedido_ajeno_404()
    {
        // RN-32: sin pedidos.ver_todos, el pedido de otro mesero "no existe" para él.
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);
        var otroMesero = await PersonalDeAsync("Mesero", e.LocalId);

        var resp = await otroMesero.PostAsJsonAsync($"{Ruta}/{pedido.Id}/detalles", new { detalles = new[] { new { productoId = e.Gaseosa } } });

        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    // ---------- CU-19: ver pedidos (bloque C) ----------

    [Fact]
    public async Task Listar_filtra_por_estado_y_pagina()
    {
        var e = await PrepararAsync();
        var p1 = await ParaLlevarAsync(e.Mesero, e.Plato);
        var p2 = await ParaLlevarAsync(e.Mesero, e.Plato);
        var p3 = await ParaLlevarAsync(e.Mesero, e.Gaseosa);
        await PedirCuentaAsync(e.Mesero, p2.Id);

        var pagina1 = await ListarAsync(e.Mesero, "?estado=Abierto&tamano=1");
        var pagina2 = await ListarAsync(e.Mesero, "?estado=Abierto&tamano=1&pagina=2");
        var porCobrar = await ListarAsync(e.Mesero, "?estado=PorCobrar");

        // Del más reciente al más antiguo; el PorCobrar no aparece entre los Abiertos.
        Assert.Equal(2, pagina1.Total);
        Assert.Equal(2, pagina1.TotalPaginas);
        Assert.Equal(p3.Id, Assert.Single(pagina1.Items).Id);
        Assert.Equal(p1.Id, Assert.Single(pagina2.Items).Id);
        Assert.Equal(p2.Id, Assert.Single(porCobrar.Items).Id);
    }

    [Fact]
    public async Task Listar_filtra_por_mesa_y_fecha()
    {
        var e = await PrepararAsync();
        var enMesa = await CrearAsync(e.Mesero, new { tipo = "Salon", mesaId = e.Mesa.Id, detalles = new[] { new { productoId = e.Plato, cantidad = 2 } } });
        await ParaLlevarAsync(e.Mesero, e.Gaseosa);
        var hoy = TimeProvider.System.HoyEnLima();

        var deLaMesa = await ListarAsync(e.Mesero, $"?mesaId={e.Mesa.Id}");
        var deHoy = await ListarAsync(e.Mesero, $"?fecha={hoy:yyyy-MM-dd}");
        var deAyer = await ListarAsync(e.Mesero, $"?fecha={hoy.AddDays(-1):yyyy-MM-dd}");

        var fila = Assert.Single(deLaMesa.Items);
        Assert.Equal(enMesa.Id, fila.Id);
        Assert.Equal(1, fila.MesaNumero);
        Assert.Equal(2, fila.CantidadPlatos);
        Assert.Equal(70m, fila.Total);
        Assert.Equal(2, deHoy.Total);
        Assert.Equal(0, deAyer.Total);
    }

    [Fact]
    public async Task Listar_sin_token_401()
    {
        var resp = await api.CreateClient().GetAsync(Ruta);

        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Cocinero_no_ve_pedidos_403()
    {
        // Ni pedidos.crear ni pedidos.ver_todos (su vista es la cola de cocina).
        var e = await PrepararAsync();
        var cocinero = await PersonalDeAsync("Cocinero", e.LocalId);

        var resp = await cocinero.GetAsync(Ruta);

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Listar_con_estado_invalido_400()
    {
        var e = await PrepararAsync();

        var resp = await e.Mesero.GetAsync($"{Ruta}?estado=Volando");

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Obtener_inexistente_404()
    {
        var e = await PrepararAsync();

        var resp = await e.Mesero.GetAsync($"{Ruta}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    // ---------- RN-32: sin pedidos.ver_todos, solo los propios ----------

    [Fact]
    public async Task Mesero_solo_ve_sus_pedidos()
    {
        var e = await PrepararAsync();
        var mio = await ParaLlevarAsync(e.Mesero, e.Plato);
        var otroMesero = await PersonalDeAsync("Mesero", e.LocalId);
        var ajeno = await ParaLlevarAsync(otroMesero, e.Gaseosa);

        var lista = await ListarAsync(e.Mesero);
        var verAjeno = await e.Mesero.GetAsync($"{Ruta}/{ajeno.Id}");

        Assert.Equal(mio.Id, Assert.Single(lista.Items).Id);
        Assert.Equal(HttpStatusCode.NotFound, verAjeno.StatusCode);
    }

    [Fact]
    public async Task Cajero_con_ver_todos_ve_los_del_local()
    {
        var e = await PrepararAsync();
        var deUno = await ParaLlevarAsync(e.Mesero, e.Plato);
        var deOtro = await ParaLlevarAsync(await PersonalDeAsync("Mesero", e.LocalId), e.Gaseosa);
        var cajero = await PersonalDeAsync("Cajero", e.LocalId);

        var lista = await ListarAsync(cajero);
        var verAjeno = await cajero.GetAsync($"{Ruta}/{deUno.Id}");

        Assert.Equal([deOtro.Id, deUno.Id], lista.Items.Select(p => p.Id));
        Assert.Equal(HttpStatusCode.OK, verAjeno.StatusCode);
    }

    // ---------- RN-23: todo pertenece al local de la sesión ----------

    [Fact]
    public async Task Pedido_de_otro_local_404()
    {
        // Aunque tenga pedidos.ver_todos, el cajero de otra sede no ve (ni lista) los pedidos de esta.
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);
        var cajeroDeOtroLocal = await PersonalDeAsync("Cajero", await api.CrearLocalAsync());

        var resp = await cajeroDeOtroLocal.GetAsync($"{Ruta}/{pedido.Id}");
        var lista = await ListarAsync(cajeroDeOtroLocal);

        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
        Assert.DoesNotContain(lista.Items, p => p.Id == pedido.Id);
    }

    // ---------- RN-31: total calculado, no guardado ----------

    [Fact]
    public async Task Total_excluye_platos_cancelados()
    {
        var e = await PrepararAsync();
        var pedido = await CrearAsync(e.Mesero, new
        {
            tipo = "ParaLlevar",
            detalles = new object[] { new { productoId = e.Plato, cantidad = 2 }, new { productoId = e.Gaseosa, cantidad = 1 } },
        });
        Assert.Equal(75m, pedido.Total);
        // La gaseosa nace Listo: cancelarla exige pedidos.cancelar y motivo (lo hace el administrador).
        (await CancelarPlatoAsync(e.Admin, pedido, e.Gaseosa, "Se equivocó de bebida")).EnsureSuccessStatusCode();
        (await e.Admin.PutAsJsonAsync($"{Ruta}/{pedido.Id}/descuento", new { monto = 10m })).EnsureSuccessStatusCode();

        var detalle = (await e.Mesero.GetFromJsonAsync<PedidoDto>($"{Ruta}/{pedido.Id}", Json.Opciones))!;
        var fila = Assert.Single((await ListarAsync(e.Mesero)).Items);

        // El plato cancelado sigue en el detalle, pero no suma: 2 × 35 = 70; 70 − 10 = 60.
        Assert.Equal(2, detalle.Detalles.Count);
        Assert.Equal(70m, detalle.Subtotal);
        Assert.Equal(60m, detalle.Total);
        Assert.Equal(70m, fila.Subtotal);
        Assert.Equal(10m, fila.Descuento);
        Assert.Equal(60m, fila.Total);
        Assert.Equal(2, fila.CantidadPlatos);
    }

    // ---------- CU-20: pedir la cuenta (bloque D) ----------

    [Fact]
    public async Task Pedir_cuenta_pasa_a_PorCobrar()
    {
        var e = await PrepararAsync();
        var pedido = await CrearAsync(e.Mesero, new { tipo = "Salon", mesaId = e.Mesa.Id, detalles = new[] { new { productoId = e.Plato } } });

        var resp = await e.Mesero.PostAsync($"{Ruta}/{pedido.Id}/pedir-cuenta", null);
        var mesa = (await e.Mesero.GetFromJsonAsync<MesaDto>($"/api/mesas/{e.Mesa.Id}", Json.Opciones))!;

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(EstadoPedido.PorCobrar, (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!.Estado);
        // La mesa sigue ocupada hasta que Caja lo cobre.
        Assert.Equal(pedido.Id, mesa.PedidoActivoId);
    }

    [Fact]
    public async Task Pedir_cuenta_dos_veces_422()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);
        await PedirCuentaAsync(e.Mesero, pedido.Id);

        var resp = await e.Mesero.PostAsync($"{Ruta}/{pedido.Id}/pedir-cuenta", null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Pedir_cuenta_sin_platos_422()
    {
        // RN-68: una mesa abierta sin platos se cancela, no se cobra.
        var e = await PrepararAsync();
        var pedido = await CrearAsync(e.Mesero, new { tipo = "Salon", mesaId = e.Mesa.Id });

        var resp = await e.Mesero.PostAsync($"{Ruta}/{pedido.Id}/pedir-cuenta", null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains("no tiene platos", await DetalleDelErrorAsync(resp));
    }

    [Fact]
    public async Task Pedir_cuenta_de_pedido_inexistente_404()
    {
        var e = await PrepararAsync();

        var resp = await e.Mesero.PostAsync($"{Ruta}/{Guid.NewGuid()}/pedir-cuenta", null);

        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    // ---------- CU-21: cancelar el pedido · RN-30 · RN-69 ----------

    [Fact]
    public async Task Cancelar_pedido_200()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);

        var resp = await e.Admin.PostAsJsonAsync($"{Ruta}/{pedido.Id}/cancelar", new { motivo = "Los clientes se retiraron" });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(EstadoPedido.Cancelado, (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!.Estado);
    }

    [Fact]
    public async Task Mesero_no_cancela_pedidos_403()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);

        var resp = await e.Mesero.PostAsJsonAsync($"{Ruta}/{pedido.Id}/cancelar", new { motivo = "Me equivoqué" });

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"motivo\":\"   \"}")]
    public async Task Cancelar_sin_motivo_400(string json)
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);

        var resp = await e.Admin.PostAsync($"{Ruta}/{pedido.Id}/cancelar",
            new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Cancelar_libera_la_mesa_y_cancela_sus_platos()
    {
        var e = await PrepararAsync();
        var pedido = await CrearAsync(e.Mesero, new
        {
            tipo = "Salon",
            mesaId = e.Mesa.Id,
            detalles = new object[] { new { productoId = e.Plato }, new { productoId = e.Gaseosa } },
        });
        await PonerEnCocinaAsync(e, pedido, pedido.Detalles.Single(d => d.ProductoId == e.Gaseosa).Id, EstadoCocina.Entregado);

        var cancelado = (await (await e.Admin.PostAsJsonAsync($"{Ruta}/{pedido.Id}/cancelar", new { motivo = "Se fueron" }))
            .Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
        var mesa = (await e.Mesero.GetFromJsonAsync<MesaDto>($"/api/mesas/{e.Mesa.Id}", Json.Opciones))!;

        // El plato que no salió se cancela; lo ya entregado se consumió y queda como estaba.
        Assert.Equal(EstadoCocina.Cancelado, cancelado.Detalles.Single(d => d.ProductoId == e.Plato).EstadoCocina);
        Assert.Equal(EstadoCocina.Entregado, cancelado.Detalles.Single(d => d.ProductoId == e.Gaseosa).EstadoCocina);
        Assert.False(mesa.Ocupada);
        // Y la mesa se puede volver a abrir.
        await CrearAsync(e.Mesero, new { tipo = "Salon", mesaId = e.Mesa.Id });
    }

    [Fact]
    public async Task Cancelar_pedido_ya_cancelado_422()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);
        (await e.Admin.PostAsJsonAsync($"{Ruta}/{pedido.Id}/cancelar", new { motivo = "Uno" })).EnsureSuccessStatusCode();

        var resp = await e.Admin.PostAsJsonAsync($"{Ruta}/{pedido.Id}/cancelar", new { motivo = "Dos" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    // ---------- CU-22: descuento · RN-67 ----------

    [Fact]
    public async Task Aplicar_descuento_200()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);

        var resp = await e.Admin.PutAsJsonAsync($"{Ruta}/{pedido.Id}/descuento", new { monto = 10m });
        var conDescuento = (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
        var sinDescuento = (await (await e.Admin.PutAsJsonAsync($"{Ruta}/{pedido.Id}/descuento", new { monto = 0m }))
            .Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(10m, conDescuento.Descuento);
        Assert.Equal(25m, conDescuento.Total);
        Assert.Equal(35m, sinDescuento.Total); // 0 quita el descuento
    }

    [Fact]
    public async Task Mesero_no_aplica_descuentos_403()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);

        var resp = await e.Mesero.PutAsJsonAsync($"{Ruta}/{pedido.Id}/descuento", new { monto = 5m });

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Descuento_mayor_al_subtotal_422()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);

        var resp = await e.Admin.PutAsJsonAsync($"{Ruta}/{pedido.Id}/descuento", new { monto = 35.01m });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains("35.01", await DetalleDelErrorAsync(resp));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"monto\":-1}")]
    [InlineData("{\"monto\":1.234}")]
    public async Task Descuento_invalido_400(string json)
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);

        var resp = await e.Admin.PutAsync($"{Ruta}/{pedido.Id}/descuento",
            new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    // ---------- CU-42: quitar o cancelar un plato · RN-71 ----------

    [Fact]
    public async Task Mesero_quita_plato_pendiente_200()
    {
        // Sin cuerpo: un plato que cocina no empezó se quita sin motivo.
        var e = await PrepararAsync();
        var pedido = await CrearAsync(e.Mesero, new
        {
            tipo = "ParaLlevar",
            detalles = new object[] { new { productoId = e.Plato }, new { productoId = e.Gaseosa } },
        });
        var plato = pedido.Detalles.Single(d => d.ProductoId == e.Plato);

        var resp = await e.Mesero.PostAsync($"{Ruta}/{pedido.Id}/detalles/{plato.Id}/cancelar", null);
        var actualizado = (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(EstadoCocina.Cancelado, actualizado.Detalles.Single(d => d.Id == plato.Id).EstadoCocina);
        Assert.Equal(5m, actualizado.Total);
    }

    [Theory]
    [InlineData(EstadoCocina.EnPreparacion)]
    [InlineData(EstadoCocina.Listo)]
    public async Task Mesero_no_cancela_plato_en_preparacion_403(EstadoCocina estado)
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);
        await PonerEnCocinaAsync(e, pedido, pedido.Detalles.Single().Id, estado);

        var resp = await CancelarPlatoAsync(e.Mesero, pedido, e.Plato, "Lo pidió por error");

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        Assert.Contains("pedidos.cancelar", await DetalleDelErrorAsync(resp));
    }

    [Fact]
    public async Task Admin_cancela_plato_en_preparacion_con_motivo_200()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);
        await PonerEnCocinaAsync(e, pedido, pedido.Detalles.Single().Id, EstadoCocina.EnPreparacion);

        var resp = await CancelarPlatoAsync(e.Admin, pedido, e.Plato, "Se acabó el pollo");
        var plato = (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!.Detalles.Single();

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(EstadoCocina.Cancelado, plato.EstadoCocina);
        Assert.Equal("Se acabó el pollo", plato.MotivoCancelacion);
    }

    [Fact]
    public async Task Admin_cancela_plato_en_preparacion_sin_motivo_422()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);
        await PonerEnCocinaAsync(e, pedido, pedido.Detalles.Single().Id, EstadoCocina.EnPreparacion);

        var resp = await CancelarPlatoAsync(e.Admin, pedido, e.Plato, motivo: null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Plato_entregado_no_se_cancela_422()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);
        await PonerEnCocinaAsync(e, pedido, pedido.Detalles.Single().Id, EstadoCocina.Entregado);

        var resp = await CancelarPlatoAsync(e.Admin, pedido, e.Plato, "Ya se lo comió");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains("entregado", await DetalleDelErrorAsync(resp));
    }

    [Fact]
    public async Task Quitar_plato_que_deja_el_descuento_sobre_el_subtotal_422()
    {
        var e = await PrepararAsync();
        var pedido = await CrearAsync(e.Mesero, new
        {
            tipo = "ParaLlevar",
            detalles = new object[] { new { productoId = e.Plato }, new { productoId = e.Gaseosa } },
        });
        (await e.Admin.PutAsJsonAsync($"{Ruta}/{pedido.Id}/descuento", new { monto = 20m })).EnsureSuccessStatusCode();

        var resp = await CancelarPlatoAsync(e.Mesero, pedido, e.Plato, motivo: null); // quedaría 5 de subtotal con 20 de descuento

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Cancelar_plato_inexistente_404()
    {
        var e = await PrepararAsync();
        var pedido = await ParaLlevarAsync(e.Mesero, e.Plato);

        var resp = await e.Mesero.PostAsync($"{Ruta}/{pedido.Id}/detalles/{Guid.NewGuid()}/cancelar", null);

        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    // ---------- CU-60: reabrir pedido (RN-123) ----------

    private static Task<HttpResponseMessage> ReabrirAsync(HttpClient cliente, Guid pedidoId) =>
        cliente.PostAsync($"{Ruta}/{pedidoId}/reabrir", null);

    private Task<PedidoDto> EnMesaAsync(Escenario e, Guid mesaId) =>
        CrearAsync(e.Mesero, new { tipo = "Salon", mesaId, detalles = new[] { new { productoId = e.Plato } } });

    /// <summary>El administrador abre su turno y cobra el pedido completo: queda Pagado y su mesa, libre.</summary>
    private static async Task PagarTodoAsync(Escenario e, PedidoDto pedido)
    {
        (await e.Admin.PostAsJsonAsync("/api/caja/turnos", new { montoInicial = 0m })).EnsureSuccessStatusCode();
        (await e.Admin.PostAsJsonAsync($"{Ruta}/{pedido.Id}/pagos", new { metodo = "Efectivo", monto = pedido.Total }, Json.Opciones))
            .EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Reabrir_pedido_por_cobrar_200_y_admite_platos()
    {
        var e = await PrepararAsync();
        var pedido = await EnMesaAsync(e, e.Mesa.Id);
        await PedirCuentaAsync(e.Mesero, pedido.Id);

        var resp = await ReabrirAsync(e.Mesero, pedido.Id);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(EstadoPedido.Abierto, (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!.Estado);
        var postre = await e.Mesero.PostAsJsonAsync($"{Ruta}/{pedido.Id}/detalles", new { detalles = new[] { new { productoId = e.Gaseosa } } });
        Assert.Equal(HttpStatusCode.OK, postre.StatusCode);
    }

    [Fact]
    public async Task Reabrir_abierto_o_pagado_422()
    {
        var e = await PrepararAsync();
        var abierto = await EnMesaAsync(e, e.Mesa.Id);
        var pagado = await ParaLlevarAsync(e.Mesero, e.Plato);
        await PedirCuentaAsync(e.Mesero, pagado.Id);
        await PagarTodoAsync(e, pagado);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await ReabrirAsync(e.Mesero, abierto.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await ReabrirAsync(e.Mesero, pagado.Id)).StatusCode);
    }

    [Fact]
    public async Task Reabrir_dividido_422()
    {
        // RN-123: las cuentas congelaron el total; primero se deshace la división.
        var e = await PrepararAsync();
        var pedido = await EnMesaAsync(e, e.Mesa.Id);
        await PedirCuentaAsync(e.Mesero, pedido.Id);
        (await e.Admin.PutAsJsonAsync($"{Ruta}/{pedido.Id}/division", new { modo = "Unica" }, Json.Opciones)).EnsureSuccessStatusCode();

        var resp = await ReabrirAsync(e.Mesero, pedido.Id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains("deshaz la división", await DetalleDelErrorAsync(resp));
    }

    [Fact]
    public async Task Reabrir_con_pago_parcial_422_dice_que_tiene_pagos()
    {
        // RN-123: hay una cuenta única por el pago (RN-39), pero nadie dividió: no se pide deshacer nada.
        var e = await PrepararAsync();
        var pedido = await EnMesaAsync(e, e.Mesa.Id);
        await PedirCuentaAsync(e.Mesero, pedido.Id);
        (await e.Admin.PostAsJsonAsync("/api/caja/turnos", new { montoInicial = 0m })).EnsureSuccessStatusCode();
        (await e.Admin.PostAsJsonAsync($"{Ruta}/{pedido.Id}/pagos", new { metodo = "Efectivo", monto = 1m }, Json.Opciones))
            .EnsureSuccessStatusCode();

        var resp = await ReabrirAsync(e.Mesero, pedido.Id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains("El pedido ya tiene pagos: no se puede reabrir el pedido.", await DetalleDelErrorAsync(resp));
    }

    [Fact]
    public async Task Reabrir_pedido_ajeno_404_y_cocinero_403()
    {
        var e = await PrepararAsync();
        var pedido = await EnMesaAsync(e, e.Mesa.Id);
        await PedirCuentaAsync(e.Mesero, pedido.Id);
        var otroMesero = await PersonalDeAsync("Mesero", e.LocalId);
        var cocinero = await PersonalDeAsync("Cocinero", e.LocalId);

        Assert.Equal(HttpStatusCode.NotFound, (await ReabrirAsync(otroMesero, pedido.Id)).StatusCode); // RN-32
        Assert.Equal(HttpStatusCode.Forbidden, (await ReabrirAsync(cocinero, pedido.Id)).StatusCode);
    }

    // ---------- CU-61: cambiar de mesa (RN-27, RN-64, RN-65) ----------

    private static Task<HttpResponseMessage> CambiarMesaAsync(HttpClient cliente, Guid pedidoId, object cuerpo) =>
        cliente.PutAsJsonAsync($"{Ruta}/{pedidoId}/mesa", cuerpo, Json.Opciones);

    private static async Task<MesaDto> MesaAsync(HttpClient admin, int numero) =>
        (await (await admin.PostAsJsonAsync("/api/mesas", new { numero, capacidad = 4 })).Content.ReadFromJsonAsync<MesaDto>(Json.Opciones))!;

    [Fact]
    public async Task Cambiar_mesa_200_libera_la_anterior_y_ocupa_la_nueva()
    {
        var e = await PrepararAsync();
        var mesa2 = await MesaAsync(e.Admin, 2);
        var pedido = await EnMesaAsync(e, e.Mesa.Id);

        var resp = await CambiarMesaAsync(e.Mesero, pedido.Id, new { mesaId = mesa2.Id });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var movido = await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones);
        Assert.Equal(mesa2.Id, movido!.MesaId);
        Assert.Equal(2, movido.MesaNumero);
        await EnMesaAsync(e, e.Mesa.Id); // la mesa 1 quedó libre: se abre otro pedido en ella (201)
        var enLaNueva = await e.Mesero.PostAsJsonAsync(Ruta, new { tipo = "Salon", mesaId = mesa2.Id }, Json.Opciones);
        Assert.Equal(HttpStatusCode.Conflict, enLaNueva.StatusCode); // la 2 está ocupada por el pedido movido
    }

    [Fact]
    public async Task Cambiar_a_mesa_ocupada_409_de_otro_local_404_o_inactiva_422()
    {
        var e = await PrepararAsync();
        var pedido = await EnMesaAsync(e, e.Mesa.Id);
        var ocupada = await MesaAsync(e.Admin, 2);
        await EnMesaAsync(e, ocupada.Id);
        var inactiva = await MesaAsync(e.Admin, 3);
        await api.ConDbAsync(db => db.Mesas.Where(m => m.Id == inactiva.Id).ExecuteUpdateAsync(s => s.SetProperty(m => m.Activa, false)));
        var otroLocal = await api.CrearLocalAsync();
        var deOtroLocal = await MesaAsync(await PersonalDeAsync("Administrador de local", otroLocal), 1);

        Assert.Equal(HttpStatusCode.Conflict, (await CambiarMesaAsync(e.Mesero, pedido.Id, new { mesaId = ocupada.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await CambiarMesaAsync(e.Mesero, pedido.Id, new { mesaId = deOtroLocal.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await CambiarMesaAsync(e.Mesero, pedido.Id, new { mesaId = inactiva.Id })).StatusCode);

        var sigue = await e.Mesero.GetFromJsonAsync<PedidoDto>($"{Ruta}/{pedido.Id}", Json.Opciones);
        Assert.Equal(e.Mesa.Id, sigue!.MesaId); // ningún intento fallido lo movió
    }

    [Fact]
    public async Task Cambiar_mesa_de_para_llevar_o_pagado_422_y_sin_mesaId_400()
    {
        var e = await PrepararAsync();
        var mesa2 = await MesaAsync(e.Admin, 2);
        var paraLlevar = await ParaLlevarAsync(e.Mesero, e.Plato);
        var pagado = await EnMesaAsync(e, e.Mesa.Id);
        await PedirCuentaAsync(e.Mesero, pagado.Id);
        await PagarTodoAsync(e, pagado);
        var abierto = await EnMesaAsync(e, e.Mesa.Id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await CambiarMesaAsync(e.Mesero, paraLlevar.Id, new { mesaId = mesa2.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await CambiarMesaAsync(e.Mesero, pagado.Id, new { mesaId = mesa2.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await CambiarMesaAsync(e.Mesero, abierto.Id, new { })).StatusCode);
    }

    [Fact]
    public async Task Cambiar_a_la_misma_mesa_200_y_pedido_ajeno_404()
    {
        var e = await PrepararAsync();
        var mesa2 = await MesaAsync(e.Admin, 2);
        var pedido = await EnMesaAsync(e, e.Mesa.Id);
        var otroMesero = await PersonalDeAsync("Mesero", e.LocalId);

        var misma = await CambiarMesaAsync(e.Mesero, pedido.Id, new { mesaId = e.Mesa.Id });
        var ajeno = await CambiarMesaAsync(otroMesero, pedido.Id, new { mesaId = mesa2.Id });

        Assert.Equal(HttpStatusCode.OK, misma.StatusCode);
        Assert.Equal(e.Mesa.Id, (await misma.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!.MesaId);
        Assert.Equal(HttpStatusCode.NotFound, ajeno.StatusCode); // RN-32
    }
}
