using System.Net;
using System.Net.Http.Json;

using RestSistem.Application.Categorias;
using RestSistem.Application.Common.Models;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// PLANTILLA de tests para módulos nuevos: cubrir camino feliz, 400 (validación),
/// 401/403 (seguridad), 404 (no existe) y 409 (conflicto).
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class CategoriasTests(ApiFactory api)
{
    private const string Ruta = "/api/categorias";

    [Fact]
    public async Task Crear_como_admin_devuelve_201_con_location()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var nombre = Json.Unico("Entradas");

        var resp = await client.PostAsJsonAsync(Ruta, new { nombre, descripcion = "Para empezar", orden = 1 });

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        Assert.NotNull(resp.Headers.Location);
        var creada = await resp.Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones);
        Assert.Equal(nombre, creada!.Nombre);
        Assert.True(creada.Activa);
    }

    [Fact]
    public async Task Crear_sin_token_devuelve_401()
    {
        var resp = await api.CreateClient().PostAsJsonAsync(Ruta, new { nombre = "X", orden = 1 });
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Crear_como_mesero_devuelve_403()
    {
        var mesero = await CrearClienteMeseroAsync();

        var resp = await mesero.PostAsJsonAsync(Ruta, new { nombre = Json.Unico("Postres"), orden = 1 });

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Mesero_puede_listar()
    {
        var mesero = await CrearClienteMeseroAsync();
        var resp = await mesero.GetAsync(Ruta);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    [Fact]
    public async Task Crear_con_nombre_vacio_devuelve_400()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var resp = await client.PostAsJsonAsync(Ruta, new { nombre = "", orden = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Crear_nombre_duplicado_sin_importar_mayusculas_devuelve_409()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var nombre = Json.Unico("Bebidas");
        await client.PostAsJsonAsync(Ruta, new { nombre, orden = 1 });

        var resp = await client.PostAsJsonAsync(Ruta, new { nombre = nombre.ToUpperInvariant(), orden = 2 });

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Obtener_inexistente_devuelve_404()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var resp = await client.GetAsync($"{Ruta}/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task Listar_filtra_por_texto_y_pagina()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var marca = Guid.NewGuid().ToString("N")[..8];
        for (var i = 0; i < 3; i++)
        {
            await client.PostAsJsonAsync(Ruta, new { nombre = $"Filtro {marca} {i}", orden = i });
        }

        var pagina = await client.GetFromJsonAsync<ResultadoPaginado<CategoriaDto>>(
            $"{Ruta}?buscar={marca}&pagina=1&tamano=2", Json.Opciones);

        Assert.Equal(3, pagina!.Total);
        Assert.Equal(2, pagina.Items.Count);
        Assert.Equal(2, pagina.TotalPaginas);
    }

    [Fact]
    public async Task Actualizar_y_eliminar_flujo_completo()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var crear = await client.PostAsJsonAsync(Ruta, new { nombre = Json.Unico("Sopas"), orden = 1 });
        var creada = await crear.Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones);

        var nuevoNombre = Json.Unico("Sopas y cremas");
        var put = await client.PutAsJsonAsync($"{Ruta}/{creada!.Id}",
            new { nombre = nuevoNombre, orden = 5, activa = false });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var actualizada = await put.Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones);
        Assert.Equal(nuevoNombre, actualizada!.Nombre);
        Assert.False(actualizada.Activa);
        Assert.NotNull(actualizada.ActualizadoEn);

        var delete = await client.DeleteAsync($"{Ruta}/{creada.Id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        var get = await client.GetAsync($"{Ruta}/{creada.Id}");
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
    }

    [Fact]
    public async Task Eliminar_con_productos_devuelve_409_y_no_la_borra()
    {
        // RN-57. Sin la verificación del servicio, la FK Restrict de productos haría fallar el DELETE con un 500.
        var client = await api.CrearClienteAutenticadoAsync();
        var crear = await client.PostAsJsonAsync(Ruta, new { nombre = Json.Unico("Postres"), orden = 1 });
        var categoria = await crear.Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones);

        // Todavía no existe POST /api/productos: el producto se crea directo en la BD.
        await api.ConDbAsync(db =>
        {
            db.Productos.Add(new Producto { CategoriaId = categoria!.Id, Nombre = Json.Unico("Suspiro limeño"), PrecioBase = 12.50m });
            return db.SaveChangesAsync();
        });

        var delete = await client.DeleteAsync($"{Ruta}/{categoria!.Id}");

        Assert.Equal(HttpStatusCode.Conflict, delete.StatusCode);
        Assert.Contains("1 producto(s)", await delete.Content.ReadAsStringAsync());
        var get = await client.GetAsync($"{Ruta}/{categoria.Id}");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
    }

    [Fact]
    public async Task Administrador_de_local_no_puede_cambiar_la_carta()
    {
        // La carta es global: solo los dueños (carta.gestionar) la cambian; el administrador de una sede, no.
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");

        var resp = await adminLocal.PostAsJsonAsync(Ruta, new { nombre = Json.Unico("Ofertas"), orden = 1 });

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    private Task<HttpClient> CrearClienteMeseroAsync() => api.CrearClientePersonalAsync("Mesero");
}