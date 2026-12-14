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
/// · CU-19 Ver pedidos · RN-23 (solo el local de la sesión) · RN-31 (total calculado) · RN-32 (sin ver_todos, solo los propios).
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
        (await superAdmin.PutAsJsonAsync($"/api/productos/{producto.Id}/locales/{localId}", new { precio = precioSede })).EnsureSuccessStatusCode();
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

    /// <summary>Hasta que exista POST …/pedir-cuenta (bloque D): cambia el estado en la BD con la regla del dominio.</summary>
    private Task PedirCuentaEnBdAsync(Guid pedidoId) => api.ConDbAsync(async db =>
    {
        var p = await db.Pedidos.Include(x => x.Detalles).SingleAsync(x => x.Id == pedidoId);
        p.PedirCuenta();
        return await db.SaveChangesAsync();
    });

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
        (await e.Admin.PutAsJsonAsync($"/api/mesas/{e.Mesa.Id}", new { numero = 1, capacidad = 4, activa = false })).EnsureSuccessStatusCode();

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

        (await e.SuperAdmin.PutAsJsonAsync($"/api/productos/{e.Plato}/locales/{e.LocalId}", new { precio = 50m })).EnsureSuccessStatusCode();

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
        // Hasta que exista POST …/pedir-cuenta (bloque D), se cambia el estado directo en la BD con la regla del dominio.
        await api.ConDbAsync(async db =>
        {
            var p = await db.Pedidos.Include(x => x.Detalles).SingleAsync(x => x.Id == pedido.Id);
            p.PedirCuenta();
            return await db.SaveChangesAsync();
        });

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
        await PedirCuentaEnBdAsync(p2.Id);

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
        var gaseosa = pedido.Detalles.Single(d => d.ProductoId == e.Gaseosa);
        // Hasta que existan los endpoints del bloque D, se cancela el plato y se aplica el descuento en la BD con el dominio.
        await api.ConDbAsync(async db =>
        {
            var p = await db.Pedidos.Include(x => x.Detalles).SingleAsync(x => x.Id == pedido.Id);
            p.CancelarDetalle(gaseosa.Id, "Se equivocó de bebida");
            p.AplicarDescuento(10m);
            return await db.SaveChangesAsync();
        });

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
}
