using System.Net;
using System.Net.Http.Json;

using RestSistem.Application.Categorias;
using RestSistem.Application.Common.Models;
using RestSistem.Application.Productos;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>CU-11 Gestionar productos · RN-18 (nombre único) · RN-19 (precio) · RN-58 (categoría activa).</summary>
[Collection(ApiCollection.Nombre)]
public sealed class ProductosTests(ApiFactory api)
{
    private const string Ruta = "/api/productos";

    private static object Producto(Guid categoriaId, string nombre, decimal precioBase = 38.50m, bool activo = true) =>
        new { categoriaId, nombre, descripcion = "Con papas fritas y arroz", precioBase, requiereCocina = true, activo };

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

        var put = await client.PutAsJsonAsync($"{Ruta}/{producto.Id}", Producto(categoriaId, producto.Nombre, 39.90m, activo: false));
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

        var mover = await client.PutAsJsonAsync($"{Ruta}/{producto.Id}", Producto(inactiva, producto.Nombre));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, mover.StatusCode);

        // Si se desactiva la categoría donde YA está, el producto debe poder seguir cambiando de precio.
        var nombreCategoria = (await client.GetFromJsonAsync<CategoriaDto>($"/api/categorias/{categoriaId}", Json.Opciones))!.Nombre;
        (await client.PutAsJsonAsync($"/api/categorias/{categoriaId}", new { nombre = nombreCategoria, orden = 1, activa = false }))
            .EnsureSuccessStatusCode();
        var editar = await client.PutAsJsonAsync($"{Ruta}/{producto.Id}", Producto(categoriaId, producto.Nombre, 41.00m));
        Assert.Equal(HttpStatusCode.OK, editar.StatusCode);
    }
}
