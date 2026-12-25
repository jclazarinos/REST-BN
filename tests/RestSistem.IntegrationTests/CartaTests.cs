using System.Net;
using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Carta;
using RestSistem.Application.Categorias;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Application.Productos;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// CU-14 Ver carta del local · RN-20 (sin fila no existe) · RN-62 (qué muestra) · RN-22 (inactivo) · RN-63 (agotado hoy).
/// Cada test usa un local NUEVO: la carta de una sede solo contiene lo que el test publica allí.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class CartaTests(ApiFactory api)
{
    private const string Ruta = "/api/carta";

    private static async Task<(Guid Id, string Nombre)> CrearCategoriaAsync(HttpClient admin, string prefijo, int orden)
    {
        var nombre = Json.Unico(prefijo);
        var resp = await admin.PostAsJsonAsync("/api/categorias", new { nombre, orden });
        return ((await resp.Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones))!.Id, nombre);
    }

    private static async Task<ProductoDetalleDto> CrearProductoAsync(HttpClient admin, Guid categoriaId, string prefijo, decimal precioBase = 30m)
    {
        var resp = await admin.PostAsJsonAsync("/api/productos",
            new { categoriaId, nombre = Json.Unico(prefijo), precioBase, requiereCocina = true });
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones))!;
    }

    private static async Task PublicarAsync(HttpClient admin, Guid productoId, Guid localId, decimal? precio = null, bool visible = true) =>
        (await admin.PutAsJsonAsync($"/api/productos/{productoId}/locales/{localId}", new { precio, visible, anterior = (object?)null })).EnsureSuccessStatusCode();

    /// <summary>Mesero que trabaja solo en ese local: entra directo con él como local de la sesión.</summary>
    private async Task<HttpClient> MeseroDeAsync(Guid localId) =>
        await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync("Mesero", localId), ApiFactory.PasswordPersonal);

    private static ItemCartaDto? Buscar(CartaDto carta, Guid productoId) =>
        carta.Categorias.SelectMany(c => c.Productos).SingleOrDefault(p => p.ProductoId == productoId);

    // ---------- CU-14 ----------

    [Fact]
    public async Task Mesero_ve_la_carta_de_su_local_200()
    {
        var admin = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync();
        var (categoriaId, categoria) = await CrearCategoriaAsync(admin, "Fondos", 2);
        var producto = await CrearProductoAsync(admin, categoriaId, "Lomo saltado", 38.50m);
        await PublicarAsync(admin, producto.Id, localId, precio: 45.00m);
        var mesero = await MeseroDeAsync(localId);

        var resp = await mesero.GetAsync(Ruta);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var carta = (await resp.Content.ReadFromJsonAsync<CartaDto>(Json.Opciones))!;
        Assert.Equal(localId, carta.LocalId);
        Assert.Equal(TimeProvider.System.HoyEnLima(), carta.Fecha);
        var seccion = Assert.Single(carta.Categorias);
        Assert.Equal(categoria, seccion.Nombre);
        var item = Assert.Single(seccion.Productos);
        Assert.Equal(45.00m, item.Precio); // el precio de ESA sede, no el precio base
        Assert.False(item.Agotado);
    }

    [Fact]
    public async Task Carta_sin_token_devuelve_401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync(Ruta)).StatusCode);
    }

    [Fact]
    public async Task Super_admin_sin_local_elegido_devuelve_403()
    {
        // Con un solo local activo el super admin entraría directo a él; con dos o más entra sin local.
        await api.CrearLocalAsync();
        var superAdmin = await api.CrearClienteAutenticadoAsync();

        var resp = await superAdmin.GetAsync(Ruta);

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        Assert.Contains("Elige un local", await resp.Content.ReadAsStringAsync());
    }

    // ---------- RN-20 ----------

    [Fact]
    public async Task Producto_no_publicado_en_la_sede_no_aparece()
    {
        var admin = await api.CrearClienteAutenticadoAsync();
        var miLocal = await api.CrearLocalAsync();
        var otroLocal = await api.CrearLocalAsync();
        var (categoriaId, _) = await CrearCategoriaAsync(admin, "Postres", 3);
        var aqui = await CrearProductoAsync(admin, categoriaId, "Suspiro limeño");
        var alla = await CrearProductoAsync(admin, categoriaId, "Picarones");
        await PublicarAsync(admin, aqui.Id, miLocal);
        await PublicarAsync(admin, alla.Id, otroLocal);

        var carta = (await (await MeseroDeAsync(miLocal)).GetFromJsonAsync<CartaDto>(Ruta, Json.Opciones))!;

        Assert.NotNull(Buscar(carta, aqui.Id));
        Assert.Null(Buscar(carta, alla.Id));
    }

    // ---------- RN-62 y RN-22 ----------

    [Fact]
    public async Task Carta_muestra_solo_lo_visible_y_activo_en_orden()
    {
        var admin = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync();
        // Se crean en desorden a propósito: el orden lo da categorias.orden, no la creación.
        var (fondos, nombreFondos) = await CrearCategoriaAsync(admin, "Fondos", 2);
        var (entradas, nombreEntradas) = await CrearCategoriaAsync(admin, "Entradas", 1);
        var (temporada, nombreTemporada) = await CrearCategoriaAsync(admin, "Temporada", 3);

        var ceviche = await CrearProductoAsync(admin, entradas, "Ceviche");
        var causa = await CrearProductoAsync(admin, entradas, "Causa");
        var oculto = await CrearProductoAsync(admin, entradas, "Tiradito");
        var lomo = await CrearProductoAsync(admin, fondos, "Lomo");
        var deTemporada = await CrearProductoAsync(admin, temporada, "Juane");
        var retirado = await CrearProductoAsync(admin, fondos, "Seco");
        foreach (var p in new[] { ceviche, causa, lomo, deTemporada, retirado })
        {
            await PublicarAsync(admin, p.Id, localId);
        }

        await PublicarAsync(admin, oculto.Id, localId, visible: false);
        (await admin.PutAsJsonAsync($"/api/categorias/{temporada}", new { nombre = nombreTemporada, orden = 3, activa = false })).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync($"/api/productos/{retirado.Id}",
            new { categoriaId = fondos, nombre = retirado.Nombre, precioBase = 30m, requiereCocina = true, activo = false, version = retirado.Version })).EnsureSuccessStatusCode();

        var carta = (await (await MeseroDeAsync(localId)).GetFromJsonAsync<CartaDto>(Ruta, Json.Opciones))!;

        Assert.Equal([nombreEntradas, nombreFondos], carta.Categorias.Select(c => c.Nombre));
        Assert.Equal([causa.Id, ceviche.Id], carta.Categorias[0].Productos.Select(p => p.ProductoId)); // por nombre: Causa < Ceviche
        Assert.Equal([lomo.Id], carta.Categorias[1].Productos.Select(p => p.ProductoId));
    }

    [Fact]
    public async Task Producto_desactivado_desaparece_de_la_carta()
    {
        // RN-22: activo = false es borrado lógico en TODAS las sedes.
        var admin = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync();
        var (categoriaId, _) = await CrearCategoriaAsync(admin, "Bebidas", 4);
        var producto = await CrearProductoAsync(admin, categoriaId, "Chicha morada");
        await PublicarAsync(admin, producto.Id, localId);
        var mesero = await MeseroDeAsync(localId);
        Assert.NotNull(Buscar((await mesero.GetFromJsonAsync<CartaDto>(Ruta, Json.Opciones))!, producto.Id));

        (await admin.PutAsJsonAsync($"/api/productos/{producto.Id}",
            new { categoriaId, nombre = producto.Nombre, precioBase = 30m, requiereCocina = true, activo = false, version = producto.Version })).EnsureSuccessStatusCode();

        Assert.Null(Buscar((await mesero.GetFromJsonAsync<CartaDto>(Ruta, Json.Opciones))!, producto.Id));
    }

    // ---------- CU-13: marcar agotado ----------

    private static string Disponibilidad(Guid productoId) => $"{Ruta}/{productoId}/disponibilidad";

    private async Task<HttpClient> PersonalDeAsync(string rol, Guid localId) =>
        await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync(rol, localId), ApiFactory.PasswordPersonal);

    /// <summary>Un producto publicado en un local nuevo; devuelve ambos ids.</summary>
    private async Task<(Guid ProductoId, Guid LocalId)> ProductoPublicadoAsync(HttpClient admin)
    {
        var localId = await api.CrearLocalAsync();
        var (categoriaId, _) = await CrearCategoriaAsync(admin, "Fondos", 2);
        var producto = await CrearProductoAsync(admin, categoriaId, "Tacu tacu");
        await PublicarAsync(admin, producto.Id, localId);
        return (producto.Id, localId);
    }

    [Fact]
    public async Task Cocinero_marca_agotado_y_la_carta_lo_muestra()
    {
        var admin = await api.CrearClienteAutenticadoAsync();
        var (productoId, localId) = await ProductoPublicadoAsync(admin);
        var cocinero = await PersonalDeAsync("Cocinero", localId);

        var patch = await cocinero.PatchAsJsonAsync(Disponibilidad(productoId), new { agotado = true });

        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        Assert.True((await patch.Content.ReadFromJsonAsync<ItemCartaDto>(Json.Opciones))!.Agotado);
        var carta = (await (await MeseroDeAsync(localId)).GetFromJsonAsync<CartaDto>(Ruta, Json.Opciones))!;
        Assert.True(Buscar(carta, productoId)!.Agotado); // el mesero lo ve agotado en su carta
    }

    [Fact]
    public async Task Reponer_lo_deja_disponible()
    {
        var admin = await api.CrearClienteAutenticadoAsync();
        var (productoId, localId) = await ProductoPublicadoAsync(admin);
        var cocinero = await PersonalDeAsync("Cocinero", localId);
        await cocinero.PatchAsJsonAsync(Disponibilidad(productoId), new { agotado = true });

        var patch = await cocinero.PatchAsJsonAsync(Disponibilidad(productoId), new { agotado = false });

        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        Assert.False((await patch.Content.ReadFromJsonAsync<ItemCartaDto>(Json.Opciones))!.Agotado);
    }

    [Fact]
    public async Task Agotado_sin_valor_devuelve_400()
    {
        // Con bool (no bool?) un cuerpo vacío llegaría como false y repondría el plato sin que nadie lo pida.
        var admin = await api.CrearClienteAutenticadoAsync();
        var (productoId, localId) = await ProductoPublicadoAsync(admin);
        var cocinero = await PersonalDeAsync("Cocinero", localId);

        var patch = await cocinero.PatchAsJsonAsync(Disponibilidad(productoId), new { });

        Assert.Equal(HttpStatusCode.BadRequest, patch.StatusCode);
    }

    [Fact]
    public async Task Marcar_agotado_producto_no_publicado_en_su_local_devuelve_404()
    {
        // RN-61: el producto existe, pero en OTRA sede. Para este local no existe.
        var admin = await api.CrearClienteAutenticadoAsync();
        var (productoId, _) = await ProductoPublicadoAsync(admin);
        var cocineroDeOtroLocal = await PersonalDeAsync("Cocinero", await api.CrearLocalAsync());

        var patch = await cocineroDeOtroLocal.PatchAsJsonAsync(Disponibilidad(productoId), new { agotado = true });

        Assert.Equal(HttpStatusCode.NotFound, patch.StatusCode);
    }

    [Fact]
    public async Task Agotado_en_una_sede_no_afecta_a_otra()
    {
        // RN-61: el mismo producto en dos sedes tiene "agotado" independiente.
        var admin = await api.CrearClienteAutenticadoAsync();
        var (productoId, miraflores) = await ProductoPublicadoAsync(admin);
        var surco = await api.CrearLocalAsync();
        await PublicarAsync(admin, productoId, surco);
        await (await PersonalDeAsync("Cocinero", miraflores)).PatchAsJsonAsync(Disponibilidad(productoId), new { agotado = true });

        var cartaSurco = (await (await MeseroDeAsync(surco)).GetFromJsonAsync<CartaDto>(Ruta, Json.Opciones))!;

        Assert.False(Buscar(cartaSurco, productoId)!.Agotado);
    }

    [Fact]
    public async Task Mesero_no_marca_agotado_403()
    {
        // RN-21: "agotado hoy" es de quien tiene carta.disponibilidad (Cocinero, Administrador de local); el Mesero no.
        var admin = await api.CrearClienteAutenticadoAsync();
        var (productoId, localId) = await ProductoPublicadoAsync(admin);

        var patch = await (await MeseroDeAsync(localId)).PatchAsJsonAsync(Disponibilidad(productoId), new { agotado = true });

        Assert.Equal(HttpStatusCode.Forbidden, patch.StatusCode);
    }

    // ---------- RN-63 ----------

    [Fact]
    public async Task Carta_muestra_agotado_solo_si_se_marco_hoy()
    {
        // Lo marcado ayer ya no cuenta: vuelve solo, sin que nadie lo reponga.
        var admin = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync();
        var (categoriaId, _) = await CrearCategoriaAsync(admin, "Fondos", 2);
        var agotadoHoy = await CrearProductoAsync(admin, categoriaId, "Arroz con pato");
        var agotadoAyer = await CrearProductoAsync(admin, categoriaId, "Aji de gallina");
        await PublicarAsync(admin, agotadoHoy.Id, localId);
        await PublicarAsync(admin, agotadoAyer.Id, localId);
        var hoy = TimeProvider.System.HoyEnLima();
        await api.ConDbAsync(async db =>
        {
            var ofertas = await db.ProductoLocales.Where(pl => pl.LocalId == localId).ToListAsync();
            ofertas.Single(o => o.ProductoId == agotadoHoy.Id).MarcarAgotado(hoy);
            ofertas.Single(o => o.ProductoId == agotadoAyer.Id).MarcarAgotado(hoy.AddDays(-1));
            return await db.SaveChangesAsync();
        });

        var carta = (await (await MeseroDeAsync(localId)).GetFromJsonAsync<CartaDto>(Ruta, Json.Opciones))!;

        Assert.True(Buscar(carta, agotadoHoy.Id)!.Agotado);
        Assert.False(Buscar(carta, agotadoAyer.Id)!.Agotado);
    }
}
