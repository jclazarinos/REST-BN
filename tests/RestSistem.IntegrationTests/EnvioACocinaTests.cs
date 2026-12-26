using System.Net;
using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Categorias;
using RestSistem.Application.Cocina;
using RestSistem.Application.Locales;
using RestSistem.Application.Mesas;
using RestSistem.Application.Pedidos;
using RestSistem.Application.Productos;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// RN-160 (el stock baja al enviar), RN-161 (anular un plato enviado) y RN-162 (pantalla de cocina opcional).
/// Cada test usa un local nuevo con 1000 g de carne: el lomo gasta 200 y la papa rellena, 50.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class EnvioACocinaTests(ApiFactory api)
{
    private sealed record Escenario(
        Guid LocalId, HttpClient Duenio, HttpClient Admin, HttpClient Mesero, HttpClient Cajero, Guid Mesa, Guid Lomo, Guid PapaRellena,
        Guid SinReceta, Guid Carne);

    private async Task<Escenario> PrepararAsync(bool pantallaCocina = false)
    {
        var local = await api.CrearLocalAsync(deliveryHabilitado: true, pantallaCocina: pantallaCocina);
        await api.CrearCajaAsync(local);
        var duenio = await api.CrearClienteAutenticadoAsync(localId: local);
        var admin = await PersonalAsync("Administrador de local", local);
        var mesa = await LeerAsync<MesaDto>(await admin.PostAsJsonAsync("/api/mesas", new { numero = 1, capacidad = 4 }));
        var categoria = await LeerAsync<CategoriaDto>(await duenio.PostAsJsonAsync("/api/categorias", new { nombre = Json.Unico("Envío") }));

        var carne = await api.ConDbAsync(async db =>
        {
            var insumo = new Insumo { Nombre = Json.Unico("Carne"), Unidad = UnidadInsumo.Gramo };
            db.Insumos.Add(insumo);
            await db.SaveChangesAsync();
            return insumo.Id;
        });
        (await admin.PostAsJsonAsync("/api/inventario/compras",
            new { motivo = "Mercado", lineas = new[] { new { insumoId = carne, cantidad = 1000, costoTotal = 30 } } })).EnsureSuccessStatusCode();

        async Task<Guid> PlatoAsync(string nombre, decimal gramos)
        {
            var producto = await LeerAsync<ProductoDetalleDto>(await duenio.PostAsJsonAsync("/api/productos",
                new { categoriaId = categoria.Id, nombre = Json.Unico(nombre), precioBase = 30, requiereCocina = true }));
            (await duenio.PutAsJsonAsync($"/api/productos/{producto.Id}/locales/{local}", new { precio = 30, anterior = (object?)null }))
                .EnsureSuccessStatusCode();
            await GuardarRecetaAsync(producto.Id, carne, gramos);
            return producto.Id;
        }

        return new Escenario(local, duenio, admin, await PersonalAsync("Mesero", local), await PersonalAsync("Cajero", local), mesa.Id,
            await PlatoAsync("Lomo", 200), await PlatoAsync("Papa rellena", 50), await PlatoAsync("Sin receta", 0), carne);
    }

    private async Task<HttpClient> PersonalAsync(string rol, Guid local) =>
        await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync(rol, local), ApiFactory.PasswordPersonal);

    /// <summary>Reemplaza la receta del producto; 0 gramos la deja vacía.</summary>
    private Task GuardarRecetaAsync(Guid productoId, Guid insumoId, decimal gramos) => api.ConDbAsync(async db =>
    {
        await db.RecetaItems.Where(r => r.ProductoId == productoId).ExecuteDeleteAsync();
        if (gramos > 0)
        {
            db.RecetaItems.Add(new RecetaItem { ProductoId = productoId, InsumoId = insumoId, Cantidad = gramos });
        }

        return await db.SaveChangesAsync();
    });

    private static async Task<T> LeerAsync<T>(HttpResponseMessage resp)
    {
        Assert.True(resp.IsSuccessStatusCode, $"{(int)resp.StatusCode}: {await resp.Content.ReadAsStringAsync()}");
        return (await resp.Content.ReadFromJsonAsync<T>(Json.Opciones))!;
    }

    private static object[] Platos(params Guid[] productos) => [.. productos.Select(id => new { productoId = id, cantidad = 1 })];

    private static async Task<PedidoDto> EnMesaAsync(Escenario e, params Guid[] productos) => await LeerAsync<PedidoDto>(
        await e.Mesero.PostAsJsonAsync("/api/pedidos", new { tipo = "Salon", mesaId = e.Mesa, detalles = Platos(productos) }));

    private static async Task<PedidoDto> DeliveryAsync(Escenario e, params Guid[] productos) => await LeerAsync<PedidoDto>(
        await e.Cajero.PostAsJsonAsync("/api/delivery", new
        {
            direccion = "Av. Larco 345",
            nombreContacto = "Rosa",
            telefonoContacto = "987654321",
            detalles = Platos(productos),
        }));

    private static Task<HttpResponseMessage> AnularAsync(HttpClient quien, PedidoDto pedido, Guid detalleId, bool preparado) =>
        quien.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/detalles/{detalleId}/cancelar", new { motivo = "Lo devolvió", preparado });

    private Task<decimal> StockAsync(Escenario e) =>
        api.ConDbAsync(db => db.InsumoLocales.Where(x => x.LocalId == e.LocalId && x.InsumoId == e.Carne).Select(x => x.Stock).SingleAsync());

    /// <summary>Suma de las cantidades (con signo) de ese tipo de movimiento en el local.</summary>
    private Task<decimal> SumaAsync(Escenario e, TipoMovimiento tipo) =>
        api.ConDbAsync(db => db.MovimientosInventario.Where(m => m.LocalId == e.LocalId && m.Tipo == tipo).SumAsync(m => m.Cantidad));

    private static async Task<LocalDto> CambiarPantallaAsync(Escenario e, bool encendida)
    {
        var local = await LeerAsync<LocalDto>(await e.Duenio.GetAsync($"/api/locales/{e.LocalId}"));
        return await LeerAsync<LocalDto>(await e.Duenio.PutAsJsonAsync($"/api/locales/{e.LocalId}", new
        {
            local.Nombre,
            local.Direccion,
            local.DeliveryHabilitado,
            pantallaCocina = encendida,
            local.Activo,
            local.Version,
        }));
    }

    // ---------- RN-160: enviar descuenta ----------

    [Fact]
    public async Task Enviar_descuenta_la_receta()
    {
        var e = await PrepararAsync();

        var salon = await EnMesaAsync(e, e.Lomo, e.PapaRellena);
        Assert.Equal(750m, await StockAsync(e));

        await LeerAsync<PedidoDto>(await e.Mesero.PostAsJsonAsync($"/api/pedidos/{salon.Id}/detalles",
            new { detalles = new[] { new { productoId = e.Lomo, cantidad = 2 } } }));
        Assert.Equal(350m, await StockAsync(e)); // platos agregados: solo los nuevos

        await LeerAsync<PedidoDto>(await e.Mesero.PostAsJsonAsync("/api/pedidos", new { tipo = "ParaLlevar", detalles = Platos(e.Lomo) }));
        Assert.Equal(150m, await StockAsync(e));

        await DeliveryAsync(e, e.Lomo);
        Assert.Equal(-50m, await StockAsync(e)); // RN-157: que falte stock no frena el envío

        var movimientos = await api.ConDbAsync(db => db.MovimientosInventario
            .Where(m => m.LocalId == e.LocalId && m.Tipo == TipoMovimiento.Venta).Include(m => m.Usuario).ToListAsync());
        Assert.Equal(5, movimientos.Count);
        Assert.Contains(movimientos, m => m.Motivo.StartsWith($"Pedido #{salon.Numero}: 2 × Lomo") && m.Cantidad == -400m);
        Assert.Equal("Cajero", movimientos.Single(m => m.StockResultante == -50m).Usuario.Nombre); // quien lo envió
    }

    [Fact]
    public async Task Abrir_la_mesa_sin_platos_no_descuenta()
    {
        var e = await PrepararAsync();

        await EnMesaAsync(e);

        Assert.Equal(1000m, await StockAsync(e));
    }

    [Fact]
    public async Task Sin_receta_se_envia_igual()
    {
        var e = await PrepararAsync();

        var pedido = await EnMesaAsync(e, e.SinReceta);

        Assert.Single(pedido.Detalles);
        Assert.Equal(0m, await SumaAsync(e, TipoMovimiento.Venta));
    }

    /// <summary>La mesa ya tiene pedido: la BD rechaza el segundo cuando los dos se abren a la vez.</summary>
    [Fact]
    public async Task Si_el_pedido_no_se_guarda_no_se_descuenta()
    {
        var e = await PrepararAsync();

        var respuestas = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            e.Mesero.PostAsJsonAsync("/api/pedidos", new { tipo = "Salon", mesaId = e.Mesa, detalles = Platos(e.Lomo) })));

        Assert.Single(respuestas, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(800m, await StockAsync(e));
    }

    /// <summary>
    /// Al revés: si el descuento falla, el pedido tampoco queda. La receta gasta más de lo que cabe en la columna del stock.
    /// </summary>
    [Fact]
    public async Task Si_el_descuento_falla_no_queda_el_pedido_ni_los_platos_agregados()
    {
        var e = await PrepararAsync();
        var pedido = await EnMesaAsync(e, e.SinReceta);
        await api.ConDbAsync(db => db.InsumoLocales.Where(x => x.LocalId == e.LocalId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Stock, -99_999_999_999m)));

        var nuevo = await e.Mesero.PostAsJsonAsync("/api/pedidos", new { tipo = "ParaLlevar", detalles = Platos(e.Lomo) });
        var agregado = await e.Mesero.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/detalles", new { detalles = Platos(e.Lomo) });
        var delivery = await e.Cajero.PostAsJsonAsync("/api/delivery",
            new { direccion = "Av. Larco 345", nombreContacto = "Rosa", telefonoContacto = "987654321", detalles = Platos(e.Lomo) });

        Assert.All([nuevo, agregado, delivery], r => Assert.False(r.IsSuccessStatusCode));
        Assert.Equal(1, await api.ConDbAsync(db => db.PedidoDetalles.CountAsync(d => d.Pedido.LocalId == e.LocalId)));
        Assert.Equal(1, await api.ConDbAsync(db => db.Pedidos.CountAsync(p => p.LocalId == e.LocalId)));
    }

    // ---------- RN-161: anular ----------

    [Fact]
    public async Task No_preparado_vuelve_al_stock()
    {
        var e = await PrepararAsync();
        var pedido = await EnMesaAsync(e, e.Lomo, e.Lomo);
        await GuardarRecetaAsync(e.Lomo, e.Carne, 999); // la receta cambió después: vuelve lo que se gastó, no esto

        await LeerAsync<PedidoDto>(await AnularAsync(e.Cajero, pedido, pedido.Detalles[0].Id, preparado: false));

        Assert.Equal(800m, await StockAsync(e)); // solo el anulado
        Assert.Equal(200m, await SumaAsync(e, TipoMovimiento.Anulacion));
        Assert.Equal(0m, await SumaAsync(e, TipoMovimiento.Merma));
    }

    [Fact]
    public async Task Preparado_va_a_merma()
    {
        var e = await PrepararAsync();
        await api.ConDbAsync(db => db.InsumoLocales.Where(x => x.LocalId == e.LocalId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Stock, 0m))); // la merma no tiene el tope de CU-74
        var pedido = await EnMesaAsync(e, e.Lomo);

        await LeerAsync<PedidoDto>(await AnularAsync(e.Admin, pedido, pedido.Detalles[0].Id, preparado: true));

        Assert.Equal(-200m, await StockAsync(e)); // no vuelve
        Assert.Equal(0m, await SumaAsync(e, TipoMovimiento.Venta) + await SumaAsync(e, TipoMovimiento.Anulacion)); // no fue venta
        Assert.Equal(-200m, await SumaAsync(e, TipoMovimiento.Merma));
    }

    [Fact]
    public async Task Cancelar_la_mesa_manda_todo_a_merma()
    {
        var e = await PrepararAsync();
        var pedido = await EnMesaAsync(e, e.Lomo, e.PapaRellena, e.Lomo);
        await LeerAsync<PedidoDto>(await AnularAsync(e.Cajero, pedido, pedido.Detalles.First(d => d.ProductoId == e.Lomo).Id, preparado: false));
        var papa = pedido.Detalles.Single(d => d.ProductoId == e.PapaRellena).Id;
        await LeerAsync<PedidoDto>(await e.Mesero.PostAsync($"/api/pedidos/{pedido.Id}/detalles/{papa}/entregar", null));

        await LeerAsync<PedidoDto>(await e.Admin.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/cancelar", new { motivo = new string('x', 200) }));

        Assert.Equal(750m, await StockAsync(e));
        Assert.Equal(-250m, await SumaAsync(e, TipoMovimiento.Merma)); // el lomo vivo y la papa entregada; el ya anulado, no
    }

    [Fact]
    public async Task Anular_dos_veces_no_devuelve_dos_veces()
    {
        var e = await PrepararAsync();
        var pedido = await EnMesaAsync(e, e.Lomo, e.Lomo);
        var plato = pedido.Detalles[0].Id;

        var aLaVez = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => AnularAsync(e.Admin, pedido, plato, preparado: false)));
        var despues = await AnularAsync(e.Admin, pedido, plato, preparado: false);

        Assert.Single(aLaVez, r => r.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, despues.StatusCode);
        Assert.Equal(800m, await StockAsync(e));
    }

    [Fact]
    public async Task Si_la_anulacion_falla_el_plato_sigue_vivo_y_el_stock_igual()
    {
        var e = await PrepararAsync();
        var pedido = await EnMesaAsync(e, e.Lomo, e.SinReceta);
        await api.ConDbAsync(db => db.InsumoLocales.Where(x => x.LocalId == e.LocalId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Stock, 99_999_999_999m)));

        var plato = await AnularAsync(e.Admin, pedido, pedido.Detalles.Single(d => d.ProductoId == e.Lomo).Id, preparado: false);
        var mesa = await e.Admin.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/cancelar", new { motivo = "Se fue" });

        Assert.All([plato, mesa], r => Assert.False(r.IsSuccessStatusCode));
        var actual = await LeerAsync<PedidoDto>(await e.Admin.GetAsync($"/api/pedidos/{pedido.Id}"));
        Assert.Equal(EstadoPedido.Abierto, actual.Estado);
        Assert.DoesNotContain(actual.Detalles, d => d.EstadoCocina == EstadoCocina.Cancelado);
    }

    // ---------- RN-162: pantalla de cocina opcional ----------

    [Fact]
    public async Task Un_local_nuevo_nace_sin_pantalla()
    {
        var duenio = await api.CrearClienteAutenticadoAsync();

        var local = await LeerAsync<LocalDto>(await duenio.PostAsJsonAsync("/api/locales",
            new { nombre = Json.Unico("Local"), direccion = "Av. Larco 345" }));

        Assert.False(local.PantallaCocina);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task La_sesion_dice_si_el_local_tiene_pantalla(bool encendida)
    {
        var local = await api.CrearLocalAsync(pantallaCocina: encendida);
        var email = await api.CrearPersonalAsync("Mesero", local);

        var delMesero = await ApiFactory.LoginAsync(api.CreateClient(), email, ApiFactory.PasswordPersonal);
        var delDuenio = await ApiFactory.LoginAsync(api.CreateClient(), ApiFactory.AdminEmail, ApiFactory.AdminPassword);

        Assert.Equal(encendida, delMesero.LocalesDisponibles.Single(l => l.Id == local).PantallaCocina);
        Assert.Equal(encendida, delDuenio.LocalesDisponibles.Single(l => l.Id == local).PantallaCocina);
    }

    [Fact]
    public async Task Con_la_pantalla_apagada_nace_Listo_y_se_entrega()
    {
        var e = await PrepararAsync();
        var pedido = await EnMesaAsync(e, e.Lomo);
        var conMas = await LeerAsync<PedidoDto>(await e.Mesero.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/detalles", new { detalles = Platos(e.PapaRellena) }));

        Assert.All(conMas.Detalles, d => Assert.Equal(EstadoCocina.Listo, d.EstadoCocina));
        Assert.All(conMas.Detalles, d => Assert.True(d.RequiereCocina)); // sigue yendo en la comanda
        Assert.NotEqual(conMas.Detalles[0].EnviadoEn, conMas.Detalles[1].EnviadoEn); // dos envíos, dos comandas

        foreach (var plato in conMas.Detalles)
        {
            await LeerAsync<PedidoDto>(await e.Mesero.PostAsync($"/api/pedidos/{pedido.Id}/detalles/{plato.Id}/entregar", null));
        }

        var cuenta = await LeerAsync<PedidoDto>(await e.Mesero.PostAsync($"/api/pedidos/{pedido.Id}/pedir-cuenta", null));
        Assert.Equal(EstadoPedido.PorCobrar, cuenta.Estado);
    }

    [Fact]
    public async Task Con_la_pantalla_apagada_se_despacha_un_delivery()
    {
        var e = await PrepararAsync();
        var pedido = await DeliveryAsync(e, e.Lomo);

        var despachado = await LeerAsync<PedidoDto>(await e.Cajero.PostAsJsonAsync($"/api/delivery/{pedido.Id}/despachar", new { }));

        Assert.Equal(EstadoEntrega.EnCamino, despachado.Entrega!.Estado);
    }

    [Fact]
    public async Task Apagarla_libera_los_platos_en_curso()
    {
        var e = await PrepararAsync(pantallaCocina: true);
        var pedido = await EnMesaAsync(e, e.Lomo, e.PapaRellena);
        var cocinero = await PersonalAsync("Cocinero", e.LocalId);
        await LeerAsync<PlatoCocinaDto>(await cocinero.PutAsJsonAsync(
            $"/api/cocina/platos/{pedido.Detalles[0].Id}/estado", new { estado = "EnPreparacion" }));
        var otro = await PrepararAsync(pantallaCocina: true);
        var ajeno = await EnMesaAsync(otro, otro.Lomo);

        Assert.False((await CambiarPantallaAsync(e, encendida: false)).PantallaCocina);

        var liberado = await LeerAsync<PedidoDto>(await e.Mesero.GetAsync($"/api/pedidos/{pedido.Id}"));
        Assert.All(liberado.Detalles, d => Assert.Equal(EstadoCocina.Listo, d.EstadoCocina));
        var deOtroLocal = await LeerAsync<PedidoDto>(await otro.Mesero.GetAsync($"/api/pedidos/{ajeno.Id}"));
        Assert.Equal(EstadoCocina.Pendiente, deOtroLocal.Detalles.Single().EstadoCocina);
    }

    /// <summary>Mientras los mozos envían, el dueño apaga la pantalla: ningún plato puede quedar en una cola que nadie mira.</summary>
    [Fact]
    public async Task Apagarla_mientras_se_envia_no_deja_platos_trabados()
    {
        var e = await PrepararAsync(pantallaCocina: true);
        var pedido = await EnMesaAsync(e, e.SinReceta);
        async Task EnviarAsync()
        {
            for (var i = 0; i < 15; i++)
            {
                await e.Mesero.PostAsJsonAsync("/api/pedidos", new { tipo = "ParaLlevar", detalles = Platos(e.SinReceta) });
                await e.Mesero.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/detalles", new { detalles = Platos(e.SinReceta) });
            }
        }

        var envios = Task.WhenAll(EnviarAsync(), EnviarAsync());
        await Task.Delay(100);
        await CambiarPantallaAsync(e, encendida: false);
        await envios;

        Assert.Equal(0, await api.ConDbAsync(db => db.PedidoDetalles.CountAsync(d => d.Pedido.LocalId == e.LocalId
            && (d.EstadoCocina == EstadoCocina.Pendiente || d.EstadoCocina == EstadoCocina.EnPreparacion))));
    }

    /// <summary>Lo mismo sin depender de la suerte: el envío llega cuando apagar la pantalla aún no se confirmó, y espera.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Un_envio_espera_a_que_termine_de_apagarse_la_pantalla(bool platosAgregados)
    {
        var e = await PrepararAsync(pantallaCocina: true);
        var abierto = await EnMesaAsync(e);

        var envio = await api.ConDbAsync(async db =>
        {
            await using var apagado = await db.Database.BeginTransactionAsync();
            await db.Locales.Where(l => l.Id == e.LocalId).ExecuteUpdateAsync(s => s.SetProperty(l => l.PantallaCocina, false));
            var enCurso = platosAgregados
                ? e.Mesero.PostAsJsonAsync($"/api/pedidos/{abierto.Id}/detalles", new { detalles = Platos(e.Lomo) })
                : e.Mesero.PostAsJsonAsync("/api/pedidos", new { tipo = "ParaLlevar", detalles = Platos(e.Lomo) });
            await Task.WhenAny(enCurso, Task.Delay(1500));
            Assert.False(enCurso.IsCompleted);
            await apagado.CommitAsync();
            return await enCurso;
        });

        Assert.Equal(EstadoCocina.Listo, (await LeerAsync<PedidoDto>(envio)).Detalles.Single().EstadoCocina);
    }

    [Fact]
    public async Task Encendida_todo_sigue_igual()
    {
        var e = await PrepararAsync();
        Assert.True((await CambiarPantallaAsync(e, encendida: true)).PantallaCocina);
        var pedido = await EnMesaAsync(e, e.Lomo);
        var plato = pedido.Detalles.Single();

        Assert.Equal(EstadoCocina.Pendiente, plato.EstadoCocina);
        var entregar = await e.Mesero.PostAsync($"/api/pedidos/{pedido.Id}/detalles/{plato.Id}/entregar", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, entregar.StatusCode);
        Assert.Equal(800m, await StockAsync(e)); // descuenta al enviar, con o sin pantalla
    }
}
