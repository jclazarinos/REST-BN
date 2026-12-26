using System.Net;
using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Models;
using RestSistem.Application.Inventario;
using RestSistem.Application.Productos;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>Inventario: CU-70 a CU-76 y RN-155 a RN-159. Cada test usa un local nuevo, así su stock empieza en 0.</summary>
[Collection(ApiCollection.Nombre)]
public sealed class InventarioTests(ApiFactory api)
{
    private const string Insumos = "/api/inventario/insumos";

    /// <summary>Duenio es el super admin y Encargado, un Administrador de local; los dos en el mismo local nuevo.</summary>
    private sealed record Escenario(Guid LocalId, HttpClient Duenio, HttpClient Encargado);

    private async Task<Escenario> PrepararAsync()
    {
        var local = await api.CrearLocalAsync();
        return new Escenario(local, await api.CrearClienteAutenticadoAsync(localId: local), await PersonalAsync("Administrador de local", local));
    }

    private async Task<HttpClient> PersonalAsync(string rol, Guid local) =>
        await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync(rol, local), ApiFactory.PasswordPersonal);

    private static async Task<T> LeerAsync<T>(HttpResponseMessage resp)
    {
        Assert.True(resp.IsSuccessStatusCode, $"{(int)resp.StatusCode}: {await resp.Content.ReadAsStringAsync()}");
        return (await resp.Content.ReadFromJsonAsync<T>(Json.Opciones))!;
    }

    private static async Task<InsumoDto> InsumoAsync(Escenario e, string nombre, UnidadInsumo unidad = UnidadInsumo.Gramo) =>
        await LeerAsync<InsumoDto>(await e.Duenio.PostAsJsonAsync(Insumos, new { nombre = Json.Unico(nombre), unidad }, Json.Opciones));

    private static Task<InsumoDto> VerAsync(HttpClient quien, Guid id) => VerRespuestaAsync(quien.GetAsync($"{Insumos}/{id}"));

    private static async Task<InsumoDto> VerRespuestaAsync(Task<HttpResponseMessage> resp) => await LeerAsync<InsumoDto>(await resp);

    private static Task<HttpResponseMessage> ComprarAsync(HttpClient quien, params (Guid Id, decimal Cantidad, decimal Costo)[] lineas) =>
        quien.PostAsJsonAsync("/api/inventario/compras", new
        {
            motivo = "Mercado, boleta 001-1",
            lineas = lineas.Select(l => new { insumoId = l.Id, cantidad = l.Cantidad, costoTotal = l.Costo }),
        });

    private static Task<HttpResponseMessage> ContarAsync(HttpClient quien, Guid id, decimal contado, decimal visto) =>
        quien.PostAsJsonAsync("/api/inventario/conteos",
            new { motivo = "Conteo del lunes", lineas = new[] { new { insumoId = id, contado, stockVisto = visto } } });

    private static async Task<ResultadoPaginado<MovimientoInventarioDto>> MovimientosAsync(HttpClient quien, string filtro = "") =>
        await LeerAsync<ResultadoPaginado<MovimientoInventarioDto>>(await quien.GetAsync($"/api/inventario/movimientos?tamano=100{filtro}"));

    private async Task<Guid> ProductoAsync(Escenario e, params (Guid Insumo, decimal Cantidad)[] receta)
    {
        var categoria = await api.ConDbAsync(async db =>
        {
            var c = new Categoria { Nombre = Json.Unico("Fondos") };
            db.Categorias.Add(c);
            await db.SaveChangesAsync();
            return c.Id;
        });
        var producto = await LeerAsync<ProductoDetalleDto>(await e.Duenio.PostAsJsonAsync("/api/productos",
            new { categoriaId = categoria, nombre = Json.Unico("Plato"), precioBase = 30 }));
        if (receta.Length > 0)
        {
            await LeerAsync<RecetaDto>(await GuardarRecetaAsync(e.Duenio, producto.Id, producto.Version, receta));
        }

        return producto.Id;
    }

    private static Task<HttpResponseMessage> GuardarRecetaAsync(
        HttpClient quien, Guid productoId, uint version, params (Guid Insumo, decimal Cantidad)[] receta) =>
        quien.PutAsJsonAsync($"/api/productos/{productoId}/receta",
            new { version, items = receta.Select(r => new { insumoId = r.Insumo, cantidad = r.Cantidad }) });

    /// <summary>La función de RN-156 todavía no tiene endpoint: la llamará el envío a cocina (RN-160).</summary>
    private async Task<IReadOnlyList<MovimientoInventario>> DescontarAsync(Guid localId, params ProductoVendido[] vendidos)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var usuarioId = await api.ConDbAsync(db => db.Usuarios.Select(u => u.Id).FirstAsync());
        return await scope.ServiceProvider.GetRequiredService<DescontadorDeRecetas>()
            .DescontarAsync(localId, vendidos, "Pedido de prueba", usuarioId, CancellationToken.None);
    }

    // ---------- CU-70: insumos ----------

    [Fact]
    public async Task Crear_insumo_201_con_stock_cero()
    {
        var e = await PrepararAsync();
        var resp = await e.Duenio.PostAsJsonAsync(Insumos, new { nombre = Json.Unico("Carne"), unidad = "Gramo" });

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        Assert.NotNull(resp.Headers.Location);
        var creado = await LeerAsync<InsumoDto>(resp);
        Assert.Equal((0m, 0m, 0m, false, true), (creado.Stock, creado.StockMinimo, creado.Costo, creado.BajoMinimo, creado.Activo));
    }

    [Fact]
    public async Task Insumo_invalido_400_repetido_409_e_inexistente_404()
    {
        var e = await PrepararAsync();
        var papa = await InsumoAsync(e, "Papa");

        Assert.Equal(HttpStatusCode.BadRequest, (await e.Duenio.PostAsJsonAsync(Insumos, new { nombre = "", unidad = "Gramo" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await e.Duenio.PostAsJsonAsync(Insumos, new { nombre = "Sal" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,
            (await e.Duenio.PostAsJsonAsync(Insumos, new { nombre = papa.Nombre.ToUpperInvariant(), unidad = "Gramo" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await e.Duenio.GetAsync($"{Insumos}/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Permisos_401_y_403()
    {
        var e = await PrepararAsync();
        var mesero = await PersonalAsync("Mesero", e.LocalId);

        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync(Insumos)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mesero.GetAsync(Insumos)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mesero.GetAsync("/api/inventario/movimientos")).StatusCode);
        var papa = await InsumoAsync(e, "Papa");
        Assert.Equal(HttpStatusCode.Forbidden, (await ComprarAsync(mesero, (papa.Id, 1, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ContarAsync(mesero, papa.Id, 1, 0)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mesero.PostAsJsonAsync(
            "/api/inventario/mermas", new { insumoId = papa.Id, cantidad = 1, motivo = "Se cayó" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mesero.PutAsJsonAsync($"{Insumos}/{papa.Id}/local", new { stockMinimo = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GuardarRecetaAsync(e.Encargado, Guid.NewGuid(), 1, (papa.Id, 1))).StatusCode);
        // El encargado mueve el stock de su sede, pero el catálogo y las recetas son de los dueños.
        Assert.Equal(HttpStatusCode.OK, (await e.Encargado.GetAsync(Insumos)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Encargado.PostAsJsonAsync(Insumos, new { nombre = "Sal", unidad = "Gramo" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Encargado.GetAsync($"/api/productos/{Guid.NewGuid()}/receta")).StatusCode);
    }

    [Fact]
    public async Task Guardar_con_version_vieja_409()
    {
        var e = await PrepararAsync();
        var papa = await InsumoAsync(e, "Papa");
        object Datos(string nombre) => new { nombre, unidad = "Gramo", activo = true, version = papa.Version };

        var primera = await e.Duenio.PutAsJsonAsync($"{Insumos}/{papa.Id}", Datos(Json.Unico("Papa amarilla")));
        var segunda = await e.Duenio.PutAsJsonAsync($"{Insumos}/{papa.Id}", Datos(Json.Unico("Papa blanca")));

        Assert.Equal(HttpStatusCode.OK, primera.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, segunda.StatusCode);
    }

    [Fact]
    public async Task La_unidad_no_cambia_si_ya_se_uso_422()
    {
        var e = await PrepararAsync();
        var papa = await InsumoAsync(e, "Papa");
        await LeerAsync<object>(await ComprarAsync(e.Encargado, (papa.Id, 10, 1)));

        var resp = await e.Duenio.PutAsJsonAsync($"{Insumos}/{papa.Id}",
            new { nombre = papa.Nombre, unidad = "Unidad", activo = true, version = papa.Version });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Minimo_y_costo_son_de_cada_sede()
    {
        var e = await PrepararAsync();
        var otra = await PrepararAsync();
        var papa = await InsumoAsync(e, "Papa");

        var mia = await VerRespuestaAsync(e.Encargado.PutAsJsonAsync($"{Insumos}/{papa.Id}/local", new { stockMinimo = 500, costo = 0.004 }));
        var ajena = await VerAsync(otra.Encargado, papa.Id);

        Assert.Equal((500m, 0.004m, true), (mia.StockMinimo, mia.Costo, mia.BajoMinimo));
        Assert.Equal((0m, 0m, false), (ajena.StockMinimo, ajena.Costo, ajena.BajoMinimo));
        Assert.Equal(HttpStatusCode.BadRequest,
            (await e.Encargado.PutAsJsonAsync($"{Insumos}/{papa.Id}/local", new { stockMinimo = -1 })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await e.Encargado.PutAsJsonAsync($"{Insumos}/{Guid.NewGuid()}/local", new { stockMinimo = 1 })).StatusCode);
    }

    // ---------- CU-71: stock y alerta ----------

    [Fact]
    public async Task Alerta_solo_por_debajo_del_minimo()
    {
        var e = await PrepararAsync();
        var justo = await InsumoAsync(e, "Justo");
        var falta = await InsumoAsync(e, "Falta");
        await LeerAsync<object>(await ComprarAsync(e.Encargado, (justo.Id, 100, 1), (falta.Id, 99.999m, 1)));
        foreach (var i in new[] { justo, falta })
        {
            await VerRespuestaAsync(e.Encargado.PutAsJsonAsync($"{Insumos}/{i.Id}/local", new { stockMinimo = 100 }));
        }

        var alerta = await LeerAsync<ResultadoPaginado<InsumoDto>>(await e.Encargado.GetAsync($"{Insumos}?soloBajoMinimo=true"));

        Assert.Equal([falta.Id], alerta.Items.Select(i => i.Id));
        Assert.True(alerta.Items[0].BajoMinimo);
        Assert.False((await VerAsync(e.Encargado, justo.Id)).BajoMinimo);
    }

    [Fact]
    public async Task Listar_filtra_por_texto_y_activos()
    {
        var e = await PrepararAsync();
        var limon = await InsumoAsync(e, "Limón");
        await VerRespuestaAsync(e.Duenio.PutAsJsonAsync($"{Insumos}/{limon.Id}",
            new { nombre = limon.Nombre, unidad = "Gramo", activo = false, version = limon.Version }));
        var buscar = Uri.EscapeDataString(limon.Nombre.ToUpperInvariant());

        var todos = await LeerAsync<ResultadoPaginado<InsumoDto>>(await e.Encargado.GetAsync($"{Insumos}?buscar={buscar}"));
        var activos = await LeerAsync<ResultadoPaginado<InsumoDto>>(await e.Encargado.GetAsync($"{Insumos}?buscar={buscar}&soloActivos=true"));

        Assert.Equal([limon.Id], todos.Items.Select(i => i.Id));
        Assert.Empty(activos.Items);
    }

    // ---------- CU-72: recetas ----------

    [Fact]
    public async Task Guarda_y_reemplaza_la_receta()
    {
        var e = await PrepararAsync();
        var carne = await InsumoAsync(e, "Carne");
        var cebolla = await InsumoAsync(e, "Cebolla", UnidadInsumo.Unidad);
        var papa = await InsumoAsync(e, "Papa");
        var plato = await ProductoAsync(e, (carne.Id, 200), (cebolla.Id, 0.5m));

        var antes = await LeerAsync<RecetaDto>(await e.Duenio.GetAsync($"/api/productos/{plato}/receta"));
        var despues = await LeerAsync<RecetaDto>(await GuardarRecetaAsync(e.Duenio, plato, antes.Version, (carne.Id, 180), (papa.Id, 100)));

        Assert.Equal([(carne.Id, 200m), (cebolla.Id, 0.5m)], antes.Items.Select(i => (i.InsumoId, i.Cantidad)));
        Assert.Equal([(carne.Id, 180m), (papa.Id, 100m)], despues.Items.Select(i => (i.InsumoId, i.Cantidad)));
        Assert.NotEqual(antes.Version, despues.Version); // la receta mueve la versión del producto
        Assert.Equal(HttpStatusCode.Conflict, (await GuardarRecetaAsync(e.Duenio, plato, antes.Version)).StatusCode);
        Assert.Empty((await LeerAsync<RecetaDto>(await GuardarRecetaAsync(e.Duenio, plato, despues.Version))).Items);
    }

    [Fact]
    public async Task Receta_invalida_400_404_y_422()
    {
        var e = await PrepararAsync();
        var carne = await InsumoAsync(e, "Carne");
        var inactivo = await InsumoAsync(e, "Inactivo");
        await VerRespuestaAsync(e.Duenio.PutAsJsonAsync($"{Insumos}/{inactivo.Id}",
            new { nombre = inactivo.Nombre, unidad = "Gramo", activo = false, version = inactivo.Version }));
        var plato = await ProductoAsync(e);
        var version = (await LeerAsync<RecetaDto>(await e.Duenio.GetAsync($"/api/productos/{plato}/receta"))).Version;

        Assert.Equal(HttpStatusCode.BadRequest, (await GuardarRecetaAsync(e.Duenio, plato, version, (carne.Id, 1), (carne.Id, 2))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await GuardarRecetaAsync(e.Duenio, plato, version, (carne.Id, 0))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await GuardarRecetaAsync(e.Duenio, plato, version, (carne.Id, 0.0001m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await e.Duenio.PutAsJsonAsync(
            $"/api/productos/{plato}/receta", new { version, items = new object?[] { null } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GuardarRecetaAsync(e.Duenio, plato, version, (Guid.NewGuid(), 1))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GuardarRecetaAsync(e.Duenio, Guid.NewGuid(), version, (carne.Id, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await GuardarRecetaAsync(e.Duenio, plato, version, (inactivo.Id, 1))).StatusCode);
    }

    // ---------- CU-73 a CU-75: compra, merma y conteo ----------

    [Fact]
    public async Task Compra_sube_el_stock_y_promedia_el_costo()
    {
        var e = await PrepararAsync();
        var carne = await InsumoAsync(e, "Carne");
        await LeerAsync<object>(await ComprarAsync(e.Encargado, (carne.Id, 1000, 30)));

        var movs = await LeerAsync<List<MovimientoInventarioDto>>(await ComprarAsync(e.Encargado, (carne.Id, 1000, 40)));

        var m = Assert.Single(movs);
        Assert.Equal((TipoMovimiento.Compra, 1000m, 2000m, 0.04m), (m.Tipo, m.Cantidad, m.StockResultante, m.CostoUnitario));
        var ahora = await VerAsync(e.Encargado, carne.Id);
        Assert.Equal((2000m, 0.035m), (ahora.Stock, ahora.Costo));
    }

    [Fact]
    public async Task Compra_invalida_no_guarda_ninguna_linea()
    {
        var e = await PrepararAsync();
        var carne = await InsumoAsync(e, "Carne");

        Assert.Equal(HttpStatusCode.NotFound, (await ComprarAsync(e.Encargado, (carne.Id, 1, 1), (Guid.NewGuid(), 1, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ComprarAsync(e.Encargado, (carne.Id, 1, 1), (carne.Id, 1, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ComprarAsync(e.Encargado, (carne.Id, 0, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await ComprarAsync(e.Encargado)).StatusCode);
        Assert.Equal(0m, (await VerAsync(e.Encargado, carne.Id)).Stock);
        Assert.Empty((await MovimientosAsync(e.Encargado)).Items);
    }

    [Fact]
    public async Task Merma_baja_el_stock_y_no_puede_pasarse()
    {
        var e = await PrepararAsync();
        var leche = await InsumoAsync(e, "Leche", UnidadInsumo.Mililitro);
        await LeerAsync<object>(await ComprarAsync(e.Encargado, (leche.Id, 500, 5)));
        Task<HttpResponseMessage> Mermar(decimal cantidad, string motivo) => e.Encargado.PostAsJsonAsync(
            "/api/inventario/mermas", new { insumoId = leche.Id, cantidad, motivo });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Mermar(500.001m, "Se cortó")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Mermar(1, "")).StatusCode);
        var m = Assert.Single(await LeerAsync<List<MovimientoInventarioDto>>(await Mermar(200, "Se cortó")));

        Assert.Equal((TipoMovimiento.Merma, -200m, 300m, "Se cortó"), (m.Tipo, m.Cantidad, m.StockResultante, m.Motivo));
        Assert.Equal(300m, (await VerAsync(e.Encargado, leche.Id)).Stock);
    }

    [Fact]
    public async Task Conteo_corrige_la_diferencia_y_lo_que_coincide_no_se_registra()
    {
        var e = await PrepararAsync();
        var papa = await InsumoAsync(e, "Papa");
        await LeerAsync<object>(await ComprarAsync(e.Encargado, (papa.Id, 100, 1)));

        Assert.Empty(await LeerAsync<List<MovimientoInventarioDto>>(await ContarAsync(e.Encargado, papa.Id, 100, 100)));
        var m = Assert.Single(await LeerAsync<List<MovimientoInventarioDto>>(await ContarAsync(e.Encargado, papa.Id, 92.5m, 100)));

        Assert.Equal((TipoMovimiento.Ajuste, -7.5m, 92.5m), (m.Tipo, m.Cantidad, m.StockResultante));
        Assert.Equal(92.5m, (await VerAsync(e.Encargado, papa.Id)).Stock);
    }

    [Fact]
    public async Task Stock_cambio_mientras_contaba_409()
    {
        var e = await PrepararAsync();
        var papa = await InsumoAsync(e, "Papa");
        await LeerAsync<object>(await ComprarAsync(e.Encargado, (papa.Id, 100, 1)));

        var resp = await ContarAsync(e.Encargado, papa.Id, 80, visto: 90);

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        Assert.Equal(100m, (await VerAsync(e.Encargado, papa.Id)).Stock);
    }

    // ---------- CU-76 y RN-155: movimientos ----------

    [Fact]
    public async Task Movimientos_con_usuario_motivo_y_solo_de_mi_local()
    {
        var e = await PrepararAsync();
        var otra = await PrepararAsync();
        var papa = await InsumoAsync(e, "Papa");
        await LeerAsync<object>(await ComprarAsync(e.Encargado, (papa.Id, 100, 1)));
        await LeerAsync<object>(await ContarAsync(e.Encargado, papa.Id, 95, 100));

        var todos = await MovimientosAsync(e.Encargado, $"&insumoId={papa.Id}");
        var ajustes = await MovimientosAsync(e.Encargado, "&tipo=Ajuste");

        Assert.Equal([TipoMovimiento.Ajuste, TipoMovimiento.Compra], todos.Items.Select(m => m.Tipo)); // el más reciente primero
        Assert.All(todos.Items, m => Assert.Equal("Administrador de local", m.Usuario));
        Assert.Equal("Conteo del lunes", Assert.Single(ajustes.Items).Motivo);
        Assert.Equal(todos.Items.Sum(m => m.Cantidad), (await VerAsync(e.Encargado, papa.Id)).Stock); // RN-155
        Assert.Empty((await MovimientosAsync(otra.Encargado)).Items);
        Assert.Empty((await MovimientosAsync(e.Encargado, "&hasta=2020-01-01")).Items);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await e.Encargado.GetAsync("/api/inventario/movimientos?desde=2026-02-01&hasta=2026-01-01")).StatusCode);
    }

    // ---------- RN-156 y RN-157: descontar recetas ----------

    [Fact]
    public async Task Lomo_descuenta_carne_papa_y_media_cebolla()
    {
        var e = await PrepararAsync();
        var carne = await InsumoAsync(e, "Carne");
        var papa = await InsumoAsync(e, "Papa");
        var cebolla = await InsumoAsync(e, "Cebolla", UnidadInsumo.Unidad);
        var lomo = await ProductoAsync(e, (carne.Id, 200), (papa.Id, 100), (cebolla.Id, 0.5m));
        var papas = await ProductoAsync(e, (papa.Id, 250));
        var sinReceta = await ProductoAsync(e);
        await LeerAsync<object>(await ComprarAsync(e.Encargado, (carne.Id, 1000, 30), (papa.Id, 1000, 4), (cebolla.Id, 10, 5)));

        var movs = await DescontarAsync(e.LocalId, new(lomo, 3), new(papas, 1), new(sinReceta, 5));

        Assert.Equal(400m, (await VerAsync(e.Encargado, carne.Id)).Stock);
        Assert.Equal(450m, (await VerAsync(e.Encargado, papa.Id)).Stock);   // 3×100 + 250
        Assert.Equal(8.5m, (await VerAsync(e.Encargado, cebolla.Id)).Stock);
        Assert.Equal(3, movs.Count); // la papa de los dos platos es una sola salida
        Assert.All(movs, m => Assert.Equal(TipoMovimiento.Venta, m.Tipo));
        Assert.Empty(await DescontarAsync(e.LocalId, new ProductoVendido(sinReceta, 1)));
    }

    [Fact]
    public async Task Gaseosa_descuenta_una_a_una_y_puede_quedar_en_negativo()
    {
        var e = await PrepararAsync();
        var botella = await InsumoAsync(e, "Gaseosa", UnidadInsumo.Unidad);
        var gaseosa = await ProductoAsync(e, (botella.Id, 1));
        await LeerAsync<object>(await ComprarAsync(e.Encargado, (botella.Id, 2, 4)));

        await DescontarAsync(e.LocalId, new ProductoVendido(gaseosa, 3));

        Assert.Equal(-1m, (await VerAsync(e.Encargado, botella.Id)).Stock); // RN-157: la venta no se frena
    }

    [Fact]
    public async Task Descuentos_a_la_vez_con_recetas_cruzadas_restan_todos_y_no_se_traban()
    {
        var e = await PrepararAsync();
        var carne = await InsumoAsync(e, "Carne");
        var papa = await InsumoAsync(e, "Papa");
        var uno = await ProductoAsync(e, (carne.Id, 2), (papa.Id, 1));
        var otro = await ProductoAsync(e, (papa.Id, 3), (carne.Id, 1));

        // Sin stock previo: también compiten por crear la fila de la sede.
        await Task.WhenAll(Enumerable.Range(0, 20).Select(i => DescontarAsync(e.LocalId, new ProductoVendido(i % 2 == 0 ? uno : otro, 1))));

        Assert.Equal(-30m, (await VerAsync(e.Encargado, carne.Id)).Stock); // 10×2 + 10×1
        Assert.Equal(-40m, (await VerAsync(e.Encargado, papa.Id)).Stock);  // 10×1 + 10×3
        var ultimos = (await MovimientosAsync(e.Encargado, $"&insumoId={papa.Id}")).Items;
        Assert.Equal(-40m, ultimos.Min(m => m.StockResultante));
        Assert.Equal(20, ultimos.Select(m => m.StockResultante).Distinct().Count()); // cada uno vio el stock del anterior
    }

    /// <summary>Muchos insumos pedidos en orden inverso: sin el ORDER BY del almacén, PostgreSQL corta alguna por deadlock.</summary>
    [Fact]
    public async Task Recetas_cruzadas_a_la_vez_no_se_traban()
    {
        var e = await PrepararAsync();
        var (ids, usuarioId) = await api.ConDbAsync(async db =>
        {
            var nuevos = Enumerable.Range(0, 60)
                .Select(_ => new Insumo { Nombre = Json.Unico("Cruce"), Unidad = UnidadInsumo.Gramo }).ToList();
            db.Insumos.AddRange(nuevos);
            await db.SaveChangesAsync();
            return (nuevos.Select(i => i.Id).ToArray(), await db.Usuarios.Select(u => u.Id).FirstAsync());
        });
        var alReves = ids.Reverse().ToArray();

        await Task.WhenAll(Enumerable.Range(0, 20).Select(async i =>
        {
            await using var scope = api.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IAlmacenDeExistencias>().CambiarAsync(
                e.LocalId, i % 2 == 0 ? ids : alReves,
                existencias => existencias.Values.Select(x => x.Vender(1, "Cruce", usuarioId)), CancellationToken.None);
        }));

        var stocks = await api.ConDbAsync(db => db.InsumoLocales.Where(x => x.LocalId == e.LocalId).Select(x => x.Stock).ToListAsync());
        Assert.Equal(60, stocks.Count);
        Assert.All(stocks, s => Assert.Equal(-20m, s));
    }

    [Fact]
    public async Task Dentro_de_una_transaccion_ajena_se_guarda_o_se_deshace_con_ella()
    {
        var e = await PrepararAsync();
        var botella = await InsumoAsync(e, "Gaseosa", UnidadInsumo.Unidad);
        var gaseosa = await ProductoAsync(e, (botella.Id, 1));
        var usuarioId = await api.ConDbAsync(db => db.Usuarios.Select(u => u.Id).FirstAsync());

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<RestSistem.Infrastructure.Persistence.AppDbContext>();
            await using var transaccion = await db.Database.BeginTransactionAsync();
            await scope.ServiceProvider.GetRequiredService<DescontadorDeRecetas>()
                .DescontarAsync(e.LocalId, [new ProductoVendido(gaseosa, 1)], "Pedido que falla", usuarioId, CancellationToken.None);
            await transaccion.RollbackAsync();
        }

        Assert.Equal(0m, (await VerAsync(e.Encargado, botella.Id)).Stock);
        Assert.Empty((await MovimientosAsync(e.Encargado)).Items);
    }
}
