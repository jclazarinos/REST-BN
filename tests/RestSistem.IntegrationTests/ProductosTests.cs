using System.Net;
using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Categorias;
using RestSistem.Application.Common.Models;
using RestSistem.Application.Productos;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>CU-11 Gestionar productos · RN-18 (nombre único) · RN-19 (precio) · RN-58 (categoría activa).</summary>
[Collection(ApiCollection.Nombre)]
public sealed class ProductosTests(ApiFactory api)
{
    private const string Ruta = "/api/productos";

    private static object Producto(Guid categoriaId, string nombre, decimal precioBase = 38.50m, bool activo = true, uint version = 0) =>
        new { categoriaId, nombre, descripcion = "Con papas fritas y arroz", precioBase, requiereCocina = true, activo, version };

    /// <summary>RN-151: lo que la pantalla mostraba de esa sede al guardar.</summary>
    private static object Visto(decimal precio, bool visible = true) => new { precio, visible };

    private static async Task<Guid> CrearCategoriaAsync(HttpClient client, bool activa = true)
    {
        var nombre = Json.Unico("Fondos");
        var resp = await client.PostAsJsonAsync("/api/categorias", new { nombre, orden = 1 });
        var categoria = (await resp.Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones))!;
        if (!activa)
        {
            (await client.PutAsJsonAsync($"/api/categorias/{categoria.Id}", new { nombre, orden = 1, activa = false }))
                .EnsureSuccessStatusCode();
        }

        return categoria.Id;
    }

    private static async Task<ProductoDetalleDto> CrearProductoAsync(HttpClient client, Guid categoriaId, string? nombre = null)
    {
        var resp = await client.PostAsJsonAsync(Ruta, Producto(categoriaId, nombre ?? Json.Unico("Lomo saltado")));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones))!;
    }

    // ---------- CU-11 ----------

    [Fact]
    public async Task Crear_como_dueño_devuelve_201_con_location()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var categoriaId = await CrearCategoriaAsync(client);
        var nombre = Json.Unico("Ají de gallina");

        var resp = await client.PostAsJsonAsync(Ruta, Producto(categoriaId, nombre, 32.90m));

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        Assert.NotNull(resp.Headers.Location);
        var creado = await resp.Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones);
        Assert.Equal(nombre, creado!.Nombre);
        Assert.Equal(32.90m, creado.PrecioBase);
        Assert.Equal(categoriaId, creado.CategoriaId);
        Assert.True(creado.Activo);
        Assert.Empty(creado.Sedes); // recién creado no está en ninguna sede
    }

    [Fact]
    public async Task Crear_sin_token_devuelve_401()
    {
        var resp = await api.CreateClient().PostAsJsonAsync(Ruta, Producto(Guid.NewGuid(), Json.Unico("Lomo")));
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Administrador_de_local_no_gestiona_productos_403()
    {
        // El catálogo maestro es de los dueños: ni siquiera lo lee el admin de una sede (usa GET /api/carta).
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");

        Assert.Equal(HttpStatusCode.Forbidden, (await adminLocal.GetAsync(Ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await adminLocal.PostAsJsonAsync(Ruta, Producto(Guid.NewGuid(), Json.Unico("Lomo")))).StatusCode);
    }

    [Fact]
    public async Task Obtener_y_actualizar_inexistente_devuelven_404()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var categoriaId = await CrearCategoriaAsync(client);
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Ruta}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PutAsJsonAsync($"{Ruta}/{id}", Producto(categoriaId, Json.Unico("Lomo")))).StatusCode);
    }

    [Fact]
    public async Task Listar_filtra_por_categoria_texto_y_pagina()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var categoriaId = await CrearCategoriaAsync(client);
        var otraCategoria = await CrearCategoriaAsync(client);
        var prefijo = Json.Unico("Causa");
        await CrearProductoAsync(client, categoriaId, $"{prefijo} limeña");
        await CrearProductoAsync(client, categoriaId, $"{prefijo} de pollo");
        await CrearProductoAsync(client, categoriaId, $"{prefijo} acevichada");
        await CrearProductoAsync(client, otraCategoria, $"{prefijo} de atún");

        var pagina = await client.GetFromJsonAsync<ResultadoPaginado<ProductoDto>>(
            $"{Ruta}?buscar={Uri.EscapeDataString(prefijo.ToUpperInvariant())}&categoriaId={categoriaId}&pagina=1&tamano=2", Json.Opciones);

        Assert.Equal(3, pagina!.Total);
        Assert.Equal(2, pagina.Items.Count);
        Assert.All(pagina.Items, p => Assert.Equal(categoriaId, p.CategoriaId));
    }

    [Fact]
    public async Task Desactivar_con_PUT_activo_false()
    {
        // RN-22 (parte del catálogo): no hay DELETE, se desactiva. Que salga de la carta se prueba en el bloque 3.
        var client = await api.CrearClienteAutenticadoAsync();
        var categoriaId = await CrearCategoriaAsync(client);
        var producto = await CrearProductoAsync(client, categoriaId);

        var put = await client.PutAsJsonAsync($"{Ruta}/{producto.Id}", Producto(categoriaId, producto.Nombre, 39.90m, activo: false, producto.Version));
        var activos = await client.GetFromJsonAsync<ResultadoPaginado<ProductoDto>>(
            $"{Ruta}?buscar={Uri.EscapeDataString(producto.Nombre)}&soloActivos=true", Json.Opciones);

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var actualizado = await put.Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones);
        Assert.False(actualizado!.Activo);
        Assert.Equal(39.90m, actualizado.PrecioBase);
        Assert.NotNull(actualizado.ActualizadoEn);
        Assert.Equal(0, activos!.Total);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.DeleteAsync($"{Ruta}/{producto.Id}")).StatusCode);
    }

    // ---------- CU-12: publicar en sedes ----------

    private static string Sede(Guid productoId, Guid localId) => $"{Ruta}/{productoId}/locales/{localId}";

    [Fact]
    public async Task Publicar_y_retirar_flujo_completo()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var producto = await CrearProductoAsync(client, await CrearCategoriaAsync(client));
        var localId = await api.CrearLocalAsync();

        var put = await client.PutAsJsonAsync(Sede(producto.Id, localId), new { precio = 42.00m, visible = true, anterior = (object?)null });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var detalle = await put.Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones);
        var sede = Assert.Single(detalle!.Sedes);
        Assert.Equal(localId, sede.LocalId);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(Sede(producto.Id, localId))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(Sede(producto.Id, localId))).StatusCode);
        var sinSedes = await client.GetFromJsonAsync<ProductoDetalleDto>($"{Ruta}/{producto.Id}", Json.Opciones);
        Assert.Empty(sinSedes!.Sedes); // el catálogo maestro sigue: solo dejó de existir en esa sede
    }

    [Fact]
    public async Task Publicar_con_precio_propio_de_la_sede()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var producto = await CrearProductoAsync(client, await CrearCategoriaAsync(client)); // precio base 38.50
        var miraflores = await api.CrearLocalAsync();
        var surco = await api.CrearLocalAsync();

        await client.PutAsJsonAsync(Sede(producto.Id, miraflores), new { precio = 45.00m, visible = true, anterior = (object?)null });
        var put = await client.PutAsJsonAsync(Sede(producto.Id, surco), new { precio = 36.90m, visible = false, anterior = (object?)null });

        var sedes = (await put.Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones))!.Sedes;
        Assert.Equal(45.00m, sedes.Single(s => s.LocalId == miraflores).Precio);
        Assert.Equal(36.90m, sedes.Single(s => s.LocalId == surco).Precio);
        Assert.False(sedes.Single(s => s.LocalId == surco).Visible);
    }

    [Fact]
    public async Task Publicar_sin_precio_toma_el_precio_base()
    {
        // RN-59
        var client = await api.CrearClienteAutenticadoAsync();
        var producto = await CrearProductoAsync(client, await CrearCategoriaAsync(client));

        var put = await client.PutAsJsonAsync(Sede(producto.Id, await api.CrearLocalAsync()), new { visible = true, anterior = (object?)null });

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Equal(producto.PrecioBase, Assert.Single((await put.Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones))!.Sedes).Precio);
    }

    [Fact]
    public async Task Republicar_reemplaza_precio_y_visibilidad_y_conserva_el_agotado()
    {
        // PUT es reemplazo: no duplica la fila. "Agotado hoy" es del local y los dueños no lo pisan al cambiar el precio.
        var client = await api.CrearClienteAutenticadoAsync();
        var producto = await CrearProductoAsync(client, await CrearCategoriaAsync(client));
        var localId = await api.CrearLocalAsync();
        await client.PutAsJsonAsync(Sede(producto.Id, localId), new { precio = 40.00m, visible = true, anterior = (object?)null });
        var hoy = new DateOnly(2026, 12, 11);
        await api.ConDbAsync(async db =>
        {
            var oferta = await db.ProductoLocales.SingleAsync(pl => pl.ProductoId == producto.Id && pl.LocalId == localId);
            oferta.MarcarAgotado(hoy);
            return await db.SaveChangesAsync();
        });

        var put = await client.PutAsJsonAsync(Sede(producto.Id, localId), new { precio = 44.00m, visible = false, anterior = Visto(40.00m) });

        var sede = Assert.Single((await put.Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones))!.Sedes);
        Assert.Equal(44.00m, sede.Precio);
        Assert.False(sede.Visible);
        var agotadoEl = await api.ConDbAsync(db => db.ProductoLocales
            .Where(pl => pl.ProductoId == producto.Id && pl.LocalId == localId).Select(pl => pl.AgotadoEl).SingleAsync());
        Assert.Equal(hoy, agotadoEl);
    }

    [Fact]
    public async Task Publicar_en_local_o_producto_inexistente_devuelve_404()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var producto = await CrearProductoAsync(client, await CrearCategoriaAsync(client));
        var localId = await api.CrearLocalAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(Sede(producto.Id, Guid.NewGuid()), new { visible = true, anterior = (object?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(Sede(Guid.NewGuid(), localId), new { visible = true, anterior = (object?)null })).StatusCode);
    }

    [Fact]
    public async Task Publicar_producto_inactivo_devuelve_422()
    {
        // RN-60
        var client = await api.CrearClienteAutenticadoAsync();
        var categoriaId = await CrearCategoriaAsync(client);
        var producto = await CrearProductoAsync(client, categoriaId);
        await client.PutAsJsonAsync($"{Ruta}/{producto.Id}", Producto(categoriaId, producto.Nombre, activo: false, version: producto.Version));

        var resp = await client.PutAsJsonAsync(Sede(producto.Id, await api.CrearLocalAsync()), new { visible = true, anterior = (object?)null });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Publicar_en_local_inactivo_devuelve_422()
    {
        // RN-60
        var client = await api.CrearClienteAutenticadoAsync();
        var producto = await CrearProductoAsync(client, await CrearCategoriaAsync(client));
        var localId = await api.CrearLocalAsync();
        await api.ConDbAsync(db => db.Locales.Where(l => l.Id == localId).ExecuteUpdateAsync(s => s.SetProperty(l => l.Activo, false)));

        var resp = await client.PutAsJsonAsync(Sede(producto.Id, localId), new { visible = true, anterior = (object?)null });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Publicar_con_precio_de_sede_invalido_devuelve_400()
    {
        // RN-19 también para el precio de sede: > 0 y máximo 2 decimales.
        var client = await api.CrearClienteAutenticadoAsync();
        var producto = await CrearProductoAsync(client, await CrearCategoriaAsync(client));
        var localId = await api.CrearLocalAsync();

        var cero = await client.PutAsJsonAsync(Sede(producto.Id, localId), new { precio = 0m, visible = true, anterior = (object?)null });
        var decimales = await client.PutAsJsonAsync(Sede(producto.Id, localId), new { precio = 9.999m, visible = true, anterior = (object?)null });

        Assert.Equal(HttpStatusCode.BadRequest, cero.StatusCode);
        Assert.Contains("entre 0.01 y", await cero.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, decimales.StatusCode);
        Assert.Contains("como máximo 2 decimales", await decimales.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Cocinero_no_publica_ni_cambia_precios_403()
    {
        // RN-21: el Cocinero tiene carta.disponibilidad (marca agotado) pero NO carta.gestionar.
        var admin = await api.CrearClienteAutenticadoAsync();
        var producto = await CrearProductoAsync(admin, await CrearCategoriaAsync(admin));
        var cocinero = await api.CrearClientePersonalAsync("Cocinero");

        var resp = await cocinero.PutAsJsonAsync(Sede(producto.Id, await api.LocalPrincipalIdAsync()), new { precio = 1.00m, visible = true, anterior = (object?)null });

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    // ---------- CU-65 y RN-137: completar la carta de un local ----------

    private static Task<HttpResponseMessage> CompletarAsync(HttpClient client, Guid localId, Guid? categoriaId = null) =>
        client.PostAsJsonAsync($"{Ruta}/locales/{localId}/completar", new { categoriaId });

    private static async Task<int> PublicadosAsync(HttpResponseMessage resp)
    {
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<CartaCompletadaDto>(Json.Opciones))!.Publicados;
    }

    private static async Task<ProductoSedeDto?> OfertaAsync(HttpClient client, Guid productoId, Guid localId) =>
        (await client.GetFromJsonAsync<ProductoDetalleDto>($"{Ruta}/{productoId}", Json.Opciones))!
            .Sedes.SingleOrDefault(s => s.LocalId == localId);

    [Fact]
    public async Task Completar_publica_lo_que_falta_al_precio_base()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var lomo = await CrearProductoAsync(client, await CrearCategoriaAsync(client)); // precio base 38.50
        var causa = await CrearProductoAsync(client, await CrearCategoriaAsync(client));
        var localId = await api.CrearLocalAsync();
        var otroLocal = await api.CrearLocalAsync();

        var publicados = await PublicadosAsync(await CompletarAsync(client, localId));

        // La BD se comparte: hay más productos activos que los dos de este test.
        var esperados = await api.ConDbAsync(db => db.ProductoLocales.CountAsync(pl => pl.LocalId == localId));
        Assert.Equal(esperados, publicados);
        foreach (var producto in new[] { lomo, causa })
        {
            var oferta = await OfertaAsync(client, producto.Id, localId);
            Assert.Equal(38.50m, oferta!.Precio);
            Assert.True(oferta.Visible);
            Assert.Null(await OfertaAsync(client, producto.Id, otroLocal));
        }
    }

    [Fact]
    public async Task Completar_solo_una_categoria()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var fondos = await CrearCategoriaAsync(client);
        var lomo = await CrearProductoAsync(client, fondos);
        var deOtra = await CrearProductoAsync(client, await CrearCategoriaAsync(client));
        var localId = await api.CrearLocalAsync();

        // Estar en otro local no cuenta: a este le sigue faltando.
        (await client.PutAsJsonAsync(Sede(lomo.Id, await api.CrearLocalAsync()), new { visible = true, anterior = (object?)null })).EnsureSuccessStatusCode();

        Assert.Equal(1, await PublicadosAsync(await CompletarAsync(client, localId, fondos)));

        Assert.NotNull(await OfertaAsync(client, lomo.Id, localId));
        Assert.Null(await OfertaAsync(client, deOtra.Id, localId));
    }

    [Fact]
    public async Task Completar_conserva_precio_visibilidad_y_agotado_de_lo_publicado()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var categoriaId = await CrearCategoriaAsync(client);
        var publicado = await CrearProductoAsync(client, categoriaId);
        await CrearProductoAsync(client, categoriaId);
        var localId = await api.CrearLocalAsync();
        await client.PutAsJsonAsync(Sede(publicado.Id, localId), new { precio = 45.00m, visible = false, anterior = (object?)null });
        var hoy = new DateOnly(2026, 12, 24);
        await api.ConDbAsync(async db =>
        {
            (await db.ProductoLocales.SingleAsync(pl => pl.ProductoId == publicado.Id && pl.LocalId == localId)).MarcarAgotado(hoy);
            return await db.SaveChangesAsync();
        });

        Assert.Equal(1, await PublicadosAsync(await CompletarAsync(client, localId, categoriaId)));

        var oferta = await api.ConDbAsync(db =>
            db.ProductoLocales.AsNoTracking().SingleAsync(pl => pl.ProductoId == publicado.Id && pl.LocalId == localId));
        Assert.Equal(45.00m, oferta.Precio);
        Assert.False(oferta.Visible);
        Assert.Equal(hoy, oferta.AgotadoEl);
    }

    [Fact]
    public async Task Completar_omite_productos_y_categorias_inactivos()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var categoriaId = await CrearCategoriaAsync(client);
        var retirado = await CrearProductoAsync(client, categoriaId);
        await client.PutAsJsonAsync($"{Ruta}/{retirado.Id}", Producto(categoriaId, retirado.Nombre, activo: false, version: retirado.Version));
        var apagada = await CrearCategoriaAsync(client);
        var deApagada = await CrearProductoAsync(client, apagada);
        await api.ConDbAsync(db => db.Categorias.Where(c => c.Id == apagada).ExecuteUpdateAsync(s => s.SetProperty(c => c.Activa, false)));
        var localId = await api.CrearLocalAsync();

        await PublicadosAsync(await CompletarAsync(client, localId));

        Assert.Null(await OfertaAsync(client, retirado.Id, localId));
        Assert.Null(await OfertaAsync(client, deApagada.Id, localId));
    }

    [Fact]
    public async Task Completar_dos_veces_no_publica_nada_nuevo()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var categoriaId = await CrearCategoriaAsync(client);
        await CrearProductoAsync(client, categoriaId);
        var localId = await api.CrearLocalAsync();

        Assert.Equal(1, await PublicadosAsync(await CompletarAsync(client, localId, categoriaId)));
        Assert.Equal(0, await PublicadosAsync(await CompletarAsync(client, localId, categoriaId)));
    }

    [Fact]
    public async Task Completar_mientras_otro_publica_es_conflicto_y_no_guarda_nada()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var categoriaId = await CrearCategoriaAsync(client);
        var chocado = await CrearProductoAsync(client, categoriaId);
        var otro = await CrearProductoAsync(client, categoriaId);
        var localId = await api.CrearLocalAsync();

        // Otro dueño publicó uno pero su transacción aún no termina: completar no lo ve y su INSERT queda esperando.
        var resp = await api.ConDbAsync(async db =>
        {
            await using var transaccion = await db.Database.BeginTransactionAsync();
            db.ProductoLocales.Add(new ProductoLocal { ProductoId = chocado.Id, LocalId = localId, Precio = 50m });
            await db.SaveChangesAsync();

            var completar = CompletarAsync(client, localId, categoriaId);
            var limite = DateTime.UtcNow.AddSeconds(20);
            while (!completar.IsCompleted && await db.Database
                       .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_locks WHERE NOT granted").SingleAsync() == 0)
            {
                Assert.True(DateTime.UtcNow < limite, "Completar nunca llegó a esperar a la otra transacción.");
                await Task.Delay(50);
            }

            await transaccion.CommitAsync();
            return await completar;
        });

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
        Assert.Contains("al mismo tiempo", await resp.Content.ReadAsStringAsync());
        Assert.Null(await OfertaAsync(client, otro.Id, localId));
    }

    [Fact]
    public async Task Completar_en_local_o_categoria_inexistente_404()
    {
        var client = await api.CrearClienteAutenticadoAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await CompletarAsync(client, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await CompletarAsync(client, await api.CrearLocalAsync(), Guid.NewGuid())).StatusCode);
    }

    [Fact]
    public async Task Completar_en_local_o_categoria_inactivos_422()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var cerrado = await api.CrearLocalAsync();
        await api.ConDbAsync(db => db.Locales.Where(l => l.Id == cerrado).ExecuteUpdateAsync(s => s.SetProperty(l => l.Activo, false)));
        var apagada = await CrearCategoriaAsync(client, activa: false);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await CompletarAsync(client, cerrado)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await CompletarAsync(client, await api.CrearLocalAsync(), apagada)).StatusCode);
    }

    [Fact]
    public async Task Administrador_de_local_no_completa_la_carta_403()
    {
        // RN-21: la carta la deciden los dueños (carta.gestionar).
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");

        Assert.Equal(HttpStatusCode.Forbidden, (await CompletarAsync(adminLocal, await api.LocalPrincipalIdAsync())).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CompletarAsync(api.CreateClient(), await api.LocalPrincipalIdAsync())).StatusCode);
    }

    // ---------- RN-18: nombre único ----------

    [Fact]
    public async Task Crear_nombre_duplicado_sin_importar_mayusculas_devuelve_409()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var categoriaId = await CrearCategoriaAsync(client);
        var producto = await CrearProductoAsync(client, categoriaId);

        var resp = await client.PostAsJsonAsync(Ruta, Producto(categoriaId, producto.Nombre.ToUpperInvariant()));

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    // ---------- RN-19: precio ----------

    [Fact]
    public async Task Crear_con_precio_cero_devuelve_400()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var resp = await client.PostAsJsonAsync(Ruta, Producto(await CrearCategoriaAsync(client), Json.Unico("Lomo"), 0m));
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Contains("entre 0.01 y", await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Crear_con_mas_de_dos_decimales_devuelve_400()
    {
        // Sin esta validación, numeric(10,2) redondearía 12.555 a 12.56 en silencio.
        var client = await api.CrearClienteAutenticadoAsync();
        var resp = await client.PostAsJsonAsync(Ruta, Producto(await CrearCategoriaAsync(client), Json.Unico("Lomo"), 12.555m));
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Contains("como máximo 2 decimales", await resp.Content.ReadAsStringAsync());
    }

    // ---------- RN-58: categoría activa ----------

    [Fact]
    public async Task Crear_en_categoria_inactiva_devuelve_422()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var resp = await client.PostAsJsonAsync(Ruta, Producto(await CrearCategoriaAsync(client, activa: false), Json.Unico("Lomo")));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Crear_en_categoria_inexistente_devuelve_404()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var resp = await client.PostAsJsonAsync(Ruta, Producto(Guid.NewGuid(), Json.Unico("Lomo")));
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task Mover_a_categoria_inactiva_devuelve_422_pero_editar_sin_moverlo_funciona()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var categoriaId = await CrearCategoriaAsync(client);
        var inactiva = await CrearCategoriaAsync(client, activa: false);
        var producto = await CrearProductoAsync(client, categoriaId);

        var mover = await client.PutAsJsonAsync($"{Ruta}/{producto.Id}", Producto(inactiva, producto.Nombre, version: producto.Version));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mover.StatusCode);

        // Si se desactiva la categoría donde YA está, el producto debe poder seguir cambiando de precio.
        var nombreCategoria = (await client.GetFromJsonAsync<CategoriaDto>($"/api/categorias/{categoriaId}", Json.Opciones))!.Nombre;
        (await client.PutAsJsonAsync($"/api/categorias/{categoriaId}", new { nombre = nombreCategoria, orden = 1, activa = false }))
            .EnsureSuccessStatusCode();
        var editar = await client.PutAsJsonAsync($"{Ruta}/{producto.Id}", Producto(categoriaId, producto.Nombre, 41.00m, version: producto.Version));
        Assert.Equal(HttpStatusCode.OK, editar.StatusCode);
    }
}
