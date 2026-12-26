using System.Net;
using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Categorias;
using RestSistem.Application.Cocina;
using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Models;
using RestSistem.Application.Delivery;
using RestSistem.Application.Pedidos;
using RestSistem.Application.Productos;
using RestSistem.Domain.Entities;
using RestSistem.Infrastructure.Persistence;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// CU-25 Registrar · CU-44 Ver · CU-26 Despachar · CU-27 Confirmar o fallar · CU-45 Corregir
/// · RN-35, RN-36, RN-73 (con la entrega), RN-74 a RN-80. Cada test usa un local NUEVO con delivery habilitado.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class DeliveryTests(ApiFactory api)
{
    private const string Ruta = "/api/delivery";

    /// <summary>Un local con delivery, un plato de cocina (30) y una gaseosa sin cocina (5); su cajero, cocinero, mesero y administrador.</summary>
    private sealed record Escenario(
        Guid LocalId, HttpClient Cajero, HttpClient Cocinero, HttpClient Mesero, HttpClient Admin, Guid Plato, Guid Gaseosa);

    private async Task<HttpClient> PersonalDeAsync(string rol, Guid localId) =>
        await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync(rol, localId), ApiFactory.PasswordPersonal);

    private async Task<Escenario> PrepararAsync(bool deliveryHabilitado = true)
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync(deliveryHabilitado);
        await api.CrearCajaAsync(localId); // RN-152: sin caja abierta no se abren pedidos

        var categoria = (await (await superAdmin.PostAsJsonAsync("/api/categorias", new { nombre = Json.Unico("Delivery") }))
            .Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones))!;
        var plato = await PublicarAsync(superAdmin, categoria.Id, localId, "Ceviche", 30m, requiereCocina: true);
        var gaseosa = await PublicarAsync(superAdmin, categoria.Id, localId, "Gaseosa", 5m, requiereCocina: false);

        return new Escenario(localId, await PersonalDeAsync("Cajero", localId), await PersonalDeAsync("Cocinero", localId),
            await PersonalDeAsync("Mesero", localId), await PersonalDeAsync("Administrador de local", localId), plato, gaseosa);
    }

    private static async Task<Guid> PublicarAsync(HttpClient superAdmin, Guid categoriaId, Guid localId, string nombre, decimal precio, bool requiereCocina)
    {
        var producto = (await (await superAdmin.PostAsJsonAsync("/api/productos",
                new { categoriaId, nombre = Json.Unico(nombre), precioBase = precio, requiereCocina }))
            .Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones))!;
        (await superAdmin.PutAsJsonAsync($"/api/productos/{producto.Id}/locales/{localId}", new { anterior = (object?)null })).EnsureSuccessStatusCode();
        return producto.Id;
    }

    private static object Cuerpo(params Guid[] productos) => new
    {
        direccion = "Av. Arequipa 123",
        referencia = "Puerta verde",
        nombreContacto = "Ana Pérez",
        telefonoContacto = "987 654 321",
        detalles = productos.Select(p => new { productoId = p }).ToArray(),
    };

    private static async Task<PedidoDto> RegistrarAsync(HttpClient cliente, params Guid[] productos)
    {
        var resp = await cliente.PostAsJsonAsync(Ruta, Cuerpo(productos), Json.Opciones);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
    }

    private static async Task<PedidoDto> LeerAsync(HttpResponseMessage resp, HttpStatusCode esperado = HttpStatusCode.OK)
    {
        Assert.Equal(esperado, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<PedidoDto>(Json.Opciones))!;
    }

    private static Task<HttpResponseMessage> DespacharAsync(HttpClient cliente, Guid pedidoId, object? cuerpo = null) =>
        cuerpo is null
            ? cliente.PostAsync($"{Ruta}/{pedidoId}/despachar", null)
            : cliente.PostAsJsonAsync($"{Ruta}/{pedidoId}/despachar", cuerpo);

    private static async Task TerminarEnCocinaAsync(HttpClient cocinero, PedidoDto pedido)
    {
        foreach (var plato in pedido.Detalles.Where(d => d.EstadoCocina == EstadoCocina.Pendiente))
        {
            (await cocinero.PutAsJsonAsync($"/api/cocina/platos/{plato.Id}/estado", new { estado = "Listo" })).EnsureSuccessStatusCode();
        }
    }

    /// <summary>Un delivery con solo una gaseosa (nace Listo), ya despachado.</summary>
    private static async Task<PedidoDto> DespachadoAsync(Escenario e)
    {
        var pedido = await RegistrarAsync(e.Cajero, e.Gaseosa);
        return await LeerAsync(await DespacharAsync(e.Cajero, pedido.Id));
    }

    // ---------- CU-25: registrar · RN-35, RN-36 ----------

    [Fact]
    public async Task Registrar_delivery_201()
    {
        var e = await PrepararAsync();

        var resp = await e.Cajero.PostAsJsonAsync(Ruta, Cuerpo(e.Plato, e.Gaseosa), Json.Opciones);
        var pedido = await LeerAsync(resp, HttpStatusCode.Created);

        Assert.EndsWith($"{Ruta}/{pedido.Id}", resp.Headers.Location!.ToString());
        Assert.Equal(TipoPedido.Delivery, pedido.Tipo);
        Assert.Equal(EstadoPedido.Abierto, pedido.Estado);
        Assert.Equal(35m, pedido.Total);
        Assert.NotNull(pedido.Entrega);
        Assert.Equal(EstadoEntrega.Pendiente, pedido.Entrega.Estado);
        Assert.Equal("Av. Arequipa 123", pedido.Entrega.Direccion);
        Assert.Equal(Entrega.ProveedorPorDefecto, pedido.Entrega.Proveedor);

        // Sus platos entran a la cola de cocina como cualquier otro pedido.
        var cola = (await e.Cocinero.GetFromJsonAsync<List<PlatoCocinaDto>>("/api/cocina/platos", Json.Opciones))!;
        Assert.Equal(TipoPedido.Delivery, Assert.Single(cola).Tipo);

        // Y GET /api/pedidos/{id} también muestra la entrega.
        var desdePedidos = (await e.Cajero.GetFromJsonAsync<PedidoDto>($"/api/pedidos/{pedido.Id}", Json.Opciones))!;
        Assert.Equal(pedido.Entrega.Id, desdePedidos.Entrega!.Id);
    }

    [Fact]
    public async Task Sede_sin_delivery_422()
    {
        var e = await PrepararAsync(deliveryHabilitado: false);
        var resp = await e.Cajero.PostAsJsonAsync(Ruta, Cuerpo(e.Plato), Json.Opciones);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Desactivar_delivery_no_frena_los_en_curso()
    {
        var e = await PrepararAsync();
        var pedido = await RegistrarAsync(e.Cajero, e.Gaseosa);
        await api.ConDbAsync(async db =>
            await db.Locales.Where(l => l.Id == e.LocalId).ExecuteUpdateAsync(s => s.SetProperty(l => l.DeliveryHabilitado, false)));

        await LeerAsync(await DespacharAsync(e.Cajero, pedido.Id));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await e.Cajero.PostAsJsonAsync(Ruta, Cuerpo(e.Gaseosa), Json.Opciones)).StatusCode);
    }

    public static TheoryData<string> CuerposInvalidos => new()
    {
        """{"nombreContacto":"Ana","telefonoContacto":"987654321","detalles":[{"productoId":"PRODUCTO"}]}""",                       // sin dirección
        """{"direccion":"   ","nombreContacto":"Ana","telefonoContacto":"987654321","detalles":[{"productoId":"PRODUCTO"}]}""",    // dirección en blanco
        """{"direccion":"Av. 1","nombreContacto":"Ana","telefonoContacto":"98765abc","detalles":[{"productoId":"PRODUCTO"}]}""",    // teléfono con letras
        """{"direccion":"Av. 1","nombreContacto":"Ana","telefonoContacto":"987654321","detalles":[]}""",                             // sin platos
        """{"direccion":"Av. 1","nombreContacto":"Ana","telefonoContacto":"987654321","costoEnvio":-1,"detalles":[{"productoId":"PRODUCTO"}]}""",    // RN-79: negativo
        """{"direccion":"Av. 1","nombreContacto":"Ana","telefonoContacto":"987654321","costoEnvio":5.555,"detalles":[{"productoId":"PRODUCTO"}]}""", // RN-79: 3 decimales
    };

    [Theory]
    [MemberData(nameof(CuerposInvalidos))]
    public async Task Datos_de_entrega_invalidos_400(string cuerpo)
    {
        var e = await PrepararAsync();
        var json = new StringContent(cuerpo.Replace("PRODUCTO", e.Plato.ToString()), System.Text.Encoding.UTF8, "application/json");
        var resp = await e.Cajero.PostAsync(Ruta, json);
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Sin_token_401()
    {
        var resp = await api.CreateClient().PostAsJsonAsync(Ruta, Cuerpo(Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Mesero_no_registra_delivery_403()
    {
        var e = await PrepararAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Mesero.PostAsJsonAsync(Ruta, Cuerpo(e.Plato), Json.Opciones)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await e.Mesero.GetAsync(Ruta)).StatusCode);
    }

    [Fact]
    public async Task Producto_agotado_hoy_422()
    {
        var e = await PrepararAsync();
        (await e.Admin.PatchAsJsonAsync($"/api/carta/{e.Plato}/disponibilidad", new { agotado = true })).EnsureSuccessStatusCode();

        var resp = await e.Cajero.PostAsJsonAsync(Ruta, Cuerpo(e.Plato), Json.Opciones);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    // ---------- CU-44: ver · RN-80 ----------

    [Fact]
    public async Task Listar_filtra_por_estado_y_pagina()
    {
        var e = await PrepararAsync();
        var pendiente = await RegistrarAsync(e.Cajero, e.Plato, e.Gaseosa);
        var despachado = await DespachadoAsync(e);
        await RegistrarAsync(e.Cajero, e.Gaseosa);

        var pendientes = (await e.Cajero.GetFromJsonAsync<ResultadoPaginado<EntregaResumenDto>>($"{Ruta}?estado=Pendiente", Json.Opciones))!;
        Assert.Equal(2, pendientes.Total);
        var fila = pendientes.Items.Single(i => i.PedidoId == pendiente.Id);
        Assert.Equal(1, fila.PlatosEnCocina); // el ceviche; la gaseosa nació Listo
        Assert.Equal(35m, fila.Total);

        var enCamino = (await e.Cajero.GetFromJsonAsync<ResultadoPaginado<EntregaResumenDto>>($"{Ruta}?estado=EnCamino", Json.Opciones))!;
        Assert.Equal(despachado.Id, Assert.Single(enCamino.Items).PedidoId);

        var pagina = (await e.Cajero.GetFromJsonAsync<ResultadoPaginado<EntregaResumenDto>>($"{Ruta}?tamano=2&pagina=2", Json.Opciones))!;
        Assert.Equal(3, pagina.Total);
        Assert.Single(pagina.Items);
    }

    [Fact]
    public async Task Listar_con_estado_invalido_400()
    {
        var e = await PrepararAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await e.Cajero.GetAsync($"{Ruta}?estado=Volando")).StatusCode);
    }

    [Fact]
    public async Task Cajero_ve_delivery_registrado_por_otro()
    {
        // RN-80: el cajero de la tarde despacha lo que registró el de la mañana (sin el filtro "solo los propios").
        var e = await PrepararAsync();
        var pedido = await RegistrarAsync(e.Admin, e.Gaseosa);

        var otroCajero = e.Cajero;
        await LeerAsync(await otroCajero.GetAsync($"{Ruta}/{pedido.Id}"));
        await LeerAsync(await DespacharAsync(otroCajero, pedido.Id));
    }

    [Fact]
    public async Task Delivery_de_otro_local_404()
    {
        var e = await PrepararAsync();
        var otro = await PrepararAsync();
        var ajeno = await RegistrarAsync(otro.Cajero, otro.Gaseosa);

        Assert.Equal(HttpStatusCode.NotFound, (await e.Cajero.GetAsync($"{Ruta}/{ajeno.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await DespacharAsync(e.Cajero, ajeno.Id)).StatusCode);
    }

    [Fact]
    public async Task Pedido_que_no_es_delivery_por_aqui_404()
    {
        var e = await PrepararAsync();
        var paraLlevar = await LeerAsync(await e.Cajero.PostAsJsonAsync("/api/pedidos",
            new { tipo = "ParaLlevar", detalles = new[] { new { productoId = e.Gaseosa } } }, Json.Opciones), HttpStatusCode.Created);

        Assert.Equal(HttpStatusCode.NotFound, (await e.Cajero.GetAsync($"{Ruta}/{paraLlevar.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await DespacharAsync(e.Cajero, paraLlevar.Id)).StatusCode);
        Assert.Null(paraLlevar.Entrega);
    }

    // ---------- CU-26: despachar · RN-75, RN-76, RN-79 ----------

    [Fact]
    public async Task Despachar_con_todo_listo_200()
    {
        var e = await PrepararAsync();
        var pedido = await RegistrarAsync(e.Cajero, e.Plato, e.Gaseosa);
        await TerminarEnCocinaAsync(e.Cocinero, pedido);

        var despachado = await LeerAsync(await DespacharAsync(e.Cajero, pedido.Id, new { proveedor = "Rappi", costoEnvio = 7.5m }));

        Assert.Equal(EstadoEntrega.EnCamino, despachado.Entrega!.Estado);
        Assert.NotNull(despachado.Entrega.DespachadoEn);
        Assert.Equal("Rappi", despachado.Entrega.Proveedor);
        Assert.Equal(7.5m, despachado.Entrega.CostoEnvio);
        Assert.All(despachado.Detalles, d => Assert.Equal(EstadoCocina.Entregado, d.EstadoCocina));
    }

    [Fact]
    public async Task Costo_de_envio_no_cambia_el_total()
    {
        var e = await PrepararAsync();
        var pedido = await RegistrarAsync(e.Cajero, e.Gaseosa);
        var despachado = await LeerAsync(await DespacharAsync(e.Cajero, pedido.Id, new { costoEnvio = 10m }));
        Assert.Equal(5m, despachado.Total);
    }

    [Fact]
    public async Task Despachar_con_platos_en_cocina_422()
    {
        var e = await PrepararAsync();
        var pedido = await RegistrarAsync(e.Cajero, e.Plato, e.Gaseosa);

        var resp = await DespacharAsync(e.Cajero, pedido.Id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        var actual = (await e.Cajero.GetFromJsonAsync<PedidoDto>($"{Ruta}/{pedido.Id}", Json.Opciones))!;
        Assert.Equal(EstadoEntrega.Pendiente, actual.Entrega!.Estado);
    }

    [Fact]
    public async Task Despachar_dos_veces_422()
    {
        var e = await PrepararAsync();
        var pedido = await DespachadoAsync(e);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await DespacharAsync(e.Cajero, pedido.Id)).StatusCode);
    }

    [Fact]
    public async Task Despachar_con_costo_invalido_400()
    {
        var e = await PrepararAsync();
        var pedido = await RegistrarAsync(e.Cajero, e.Gaseosa);
        Assert.Equal(HttpStatusCode.BadRequest, (await DespacharAsync(e.Cajero, pedido.Id, new { costoEnvio = -2m })).StatusCode);
    }

    [Fact]
    public async Task Cocinero_no_despacha_403()
    {
        var e = await PrepararAsync();
        var pedido = await RegistrarAsync(e.Cajero, e.Gaseosa);
        Assert.Equal(HttpStatusCode.Forbidden, (await DespacharAsync(e.Cocinero, pedido.Id)).StatusCode);
    }

    [Fact]
    public async Task Delivery_despachado_sale_del_pase()
    {
        var e = await PrepararAsync();
        await DespachadoAsync(e);
        var pase = (await e.Mesero.GetFromJsonAsync<List<PlatoCocinaDto>>("/api/cocina/platos?estado=Listo", Json.Opciones))!;
        Assert.Empty(pase);
    }

    // ---------- CU-27: confirmar o fallar · RN-74, RN-78 ----------

    [Fact]
    public async Task Confirmar_entrega_200()
    {
        var e = await PrepararAsync();
        var pedido = await DespachadoAsync(e);

        var entregado = await LeerAsync(await e.Cajero.PostAsync($"{Ruta}/{pedido.Id}/entregado", null));

        Assert.Equal(EstadoEntrega.Entregado, entregado.Entrega!.Estado);
        Assert.NotNull(entregado.Entrega.EntregadoEn);
        Assert.Equal(EstadoPedido.Abierto, entregado.Estado); // el cobro es de Caja
    }

    [Fact]
    public async Task Confirmar_entrega_pendiente_422()
    {
        var e = await PrepararAsync();
        var pedido = await RegistrarAsync(e.Cajero, e.Gaseosa);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await e.Cajero.PostAsync($"{Ruta}/{pedido.Id}/entregado", null)).StatusCode);
    }

    [Fact]
    public async Task Registrar_fallo_200_y_luego_cancelar_el_pedido()
    {
        var e = await PrepararAsync();
        var pedido = await DespachadoAsync(e);

        var fallido = await LeerAsync(await e.Cajero.PostAsJsonAsync($"{Ruta}/{pedido.Id}/fallido", new { motivo = "Cliente no contesta" }));
        Assert.Equal(EstadoEntrega.Fallido, fallido.Entrega!.Estado);
        Assert.Equal("Cliente no contesta", fallido.Entrega.MotivoFallo);

        // RN-77: tras un fallo sí se puede cancelar (pedidos.cancelar: el administrador).
        var cancelado = await LeerAsync(await e.Admin.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/cancelar", new { motivo = "No se entregó" }));
        Assert.Equal(EstadoPedido.Cancelado, cancelado.Estado);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"motivo":"   "}""")]
    public async Task Fallo_sin_motivo_400(string cuerpo)
    {
        var e = await PrepararAsync();
        var pedido = await DespachadoAsync(e);
        var resp = await e.Cajero.PostAsync($"{Ruta}/{pedido.Id}/fallido",
            new StringContent(cuerpo, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    // ---------- CU-45: corregir datos ----------

    [Fact]
    public async Task Corregir_datos_pendiente_200()
    {
        var e = await PrepararAsync();
        var pedido = await RegistrarAsync(e.Cajero, e.Gaseosa);

        var corregido = await LeerAsync(await e.Cajero.PutAsJsonAsync($"{Ruta}/{pedido.Id}/entrega",
            new { direccion = "Jr. Lampa 456", nombreContacto = "Ana Pérez", telefonoContacto = "+51 912 345 678" }));

        Assert.Equal("Jr. Lampa 456", corregido.Entrega!.Direccion);
        Assert.Null(corregido.Entrega.Referencia); // reemplazo completo
        Assert.Equal("+51 912 345 678", corregido.Entrega.TelefonoContacto);
    }

    [Fact]
    public async Task Corregir_entrega_en_camino_422()
    {
        var e = await PrepararAsync();
        var pedido = await DespachadoAsync(e);
        var resp = await e.Cajero.PutAsJsonAsync($"{Ruta}/{pedido.Id}/entrega",
            new { direccion = "Jr. Lampa 456", nombreContacto = "Ana", telefonoContacto = "912345678" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    // ---------- Con /api/pedidos · RN-74, RN-77 ----------

    [Fact]
    public async Task Cancelar_delivery_pendiente_cancela_su_entrega()
    {
        var e = await PrepararAsync();
        var pedido = await RegistrarAsync(e.Cajero, e.Plato);

        await LeerAsync(await e.Admin.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/cancelar", new { motivo = "Canceló por teléfono" }));

        var actual = (await e.Cajero.GetFromJsonAsync<PedidoDto>($"{Ruta}/{pedido.Id}", Json.Opciones))!;
        Assert.Equal(EstadoEntrega.Cancelada, actual.Entrega!.Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await DespacharAsync(e.Cajero, pedido.Id)).StatusCode);
    }

    [Fact]
    public async Task Agregar_platos_a_delivery_despachado_422()
    {
        var e = await PrepararAsync();
        var pedido = await DespachadoAsync(e);
        var resp = await e.Cajero.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/detalles",
            new { detalles = new[] { new { productoId = e.Gaseosa } } }, Json.Opciones);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    [Fact]
    public async Task Agregar_platos_a_delivery_pendiente_200()
    {
        var e = await PrepararAsync();
        var pedido = await RegistrarAsync(e.Cajero, e.Gaseosa);
        var conMas = await LeerAsync(await e.Cajero.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/detalles",
            new { detalles = new[] { new { productoId = e.Plato } } }, Json.Opciones));
        Assert.Equal(35m, conMas.Total);
    }

    [Fact]
    public async Task Cancelar_delivery_en_camino_422()
    {
        var e = await PrepararAsync();
        var pedido = await DespachadoAsync(e);
        var resp = await e.Admin.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/cancelar", new { motivo = "Se arrepintió" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
    }

    // ---------- RN-73: la entrega también cuenta como cambio del pedido ----------

    private static Task<Pedido> CargarAsync(AppDbContext db, Guid pedidoId) =>
        db.Pedidos.Include(p => p.Detalles).Include(p => p.Entrega).SingleAsync(p => p.Id == pedidoId);

    [Fact]
    public async Task Despachar_y_corregir_a_la_vez_es_conflicto()
    {
        var e = await PrepararAsync();
        var pedido = await RegistrarAsync(e.Cajero, e.Gaseosa);

        var error = await Record.ExceptionAsync(() => api.ConDbAsync(async cajero =>
        {
            var copiaDelCajero = await CargarAsync(cajero, pedido.Id); // la ve Pendiente

            // Mientras tanto, otro cajero la despacha y guarda primero.
            await api.ConDbAsync(async otro =>
            {
                var p = await CargarAsync(otro, pedido.Id);
                p.Despachar(null, null, DateTime.UtcNow);
                return await otro.SaveChangesAsync();
            });

            // Con su copia vieja la entrega sigue Pendiente: la regla pasa, pero el pedido ya cambió.
            copiaDelCajero.CorregirEntrega(new DatosEntrega("Jr. Lampa 456", null, "Ana", "912345678"));
            return await cajero.SaveChangesAsync();
        }));

        Assert.IsType<ConflictoException>(error);
        var final = await api.ConDbAsync(db => CargarAsync(db, pedido.Id));
        Assert.Equal(EstadoEntrega.EnCamino, final.Entrega!.Estado);
        Assert.Equal("Av. Arequipa 123", final.Entrega.Direccion); // no se coló la corrección sobre una entrega en camino
    }
}
