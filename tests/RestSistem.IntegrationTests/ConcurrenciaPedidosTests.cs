using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Categorias;
using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Productos;
using RestSistem.Domain.Entities;
using RestSistem.Infrastructure.Persistence;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// RN-73: dos personas editan el mismo pedido a la vez. Para que la carrera sea determinista (por HTTP dependería
/// del azar), se abren dos DbContext: el "lento" lee, el "rápido" lee y guarda, y después el lento intenta guardar
/// con su copia vieja. AppDbContext traduce el choque a ConflictoException, que el manejador global responde con 409.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class ConcurrenciaPedidosTests(ApiFactory api)
{
    private static readonly DateTime Ahora = DateTime.UtcNow;

    /// <summary>Un pedido Para llevar en un local nuevo con un plato de 35 y una gaseosa de 5 (subtotal 40).</summary>
    private async Task<(Guid PedidoId, Guid ProductoId)> PedidoDe40Async()
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();
        var categoria = (await (await superAdmin.PostAsJsonAsync("/api/categorias", new { nombre = Json.Unico("Concurrencia") }))
            .Content.ReadFromJsonAsync<CategoriaDto>(Json.Opciones))!;
        var producto = (await (await superAdmin.PostAsJsonAsync("/api/productos",
                new { categoriaId = categoria.Id, nombre = Json.Unico("Lomo"), precioBase = 35m, requiereCocina = true }))
            .Content.ReadFromJsonAsync<ProductoDetalleDto>(Json.Opciones))!;
        var localId = await api.CrearLocalAsync();

        var pedidoId = await api.ConDbAsync(async db =>
        {
            var meseroId = await db.Usuarios.Select(u => u.Id).FirstAsync();
            var pedido = Pedido.Abrir(localId, DateOnly.FromDateTime(Ahora), 1, TipoPedido.ParaLlevar, null, meseroId, null, await api.CrearCajaAsync(localId, abierta: false));
            pedido.AgregarDetalle(producto.Id, 1, 35m, null, requiereCocina: true, Ahora);
            pedido.AgregarDetalle(producto.Id, 1, 5m, null, requiereCocina: true, Ahora);
            db.Pedidos.Add(pedido);
            await db.SaveChangesAsync();
            return pedido.Id;
        });

        return (pedidoId, producto.Id);
    }

    private static Task<Pedido> CargarAsync(AppDbContext db, Guid pedidoId) =>
        db.Pedidos.Include(p => p.Detalles).SingleAsync(p => p.Id == pedidoId);

    [Fact]
    public async Task Descuento_y_quitar_plato_a_la_vez_es_conflicto()
    {
        var (pedidoId, _) = await PedidoDe40Async();

        var error = await Record.ExceptionAsync(() => api.ConDbAsync(async cajero =>
        {
            var copiaDelCajero = await CargarAsync(cajero, pedidoId); // ve subtotal 40

            // Mientras tanto, el mesero quita el plato de 35 y guarda primero.
            await api.ConDbAsync(async mesero =>
            {
                var pedido = await CargarAsync(mesero, pedidoId);
                pedido.CancelarDetalle(pedido.Detalles.Single(d => d.PrecioUnitario == 35m).Id, motivo: null);
                return await mesero.SaveChangesAsync();
            });

            copiaDelCajero.AplicarDescuento(30m); // con su copia vieja, 30 <= 40: la regla pasa
            return await cajero.SaveChangesAsync();
        }));

        Assert.IsType<ConflictoException>(error);
        var final = await api.ConDbAsync(db => CargarAsync(db, pedidoId));
        Assert.Equal(0m, final.Descuento); // no quedó un descuento de 30 sobre un subtotal de 5
        Assert.Equal(5m, final.Subtotal());
    }

    [Fact]
    public async Task Agregar_plato_y_pedir_cuenta_a_la_vez_es_conflicto()
    {
        var (pedidoId, productoId) = await PedidoDe40Async();

        var error = await Record.ExceptionAsync(() => api.ConDbAsync(async mesero =>
        {
            var copiaDelMesero = await CargarAsync(mesero, pedidoId); // lo ve Abierto

            // Mientras tanto, otra persona pide la cuenta.
            await api.ConDbAsync(async otro =>
            {
                (await CargarAsync(otro, pedidoId)).PedirCuenta();
                return await otro.SaveChangesAsync();
            });

            // Solo se inserta un plato: sin "tocar la raíz", este guardado no chocaría y el plato entraría a un pedido PorCobrar.
            copiaDelMesero.AgregarDetalle(productoId, 1, 35m, null, requiereCocina: true, Ahora);
            return await mesero.SaveChangesAsync();
        }));

        Assert.IsType<ConflictoException>(error);
        var final = await api.ConDbAsync(db => CargarAsync(db, pedidoId));
        Assert.Equal(EstadoPedido.PorCobrar, final.Estado);
        Assert.Equal(2, final.Detalles.Count);
    }

    [Fact]
    public async Task Guardados_seguidos_en_el_mismo_contexto_no_chocan()
    {
        // Tras cada guardado EF relee el xmin nuevo: el mismo contexto puede seguir editando sin falsos conflictos.
        var (pedidoId, _) = await PedidoDe40Async();

        var final = await api.ConDbAsync(async db =>
        {
            var pedido = await CargarAsync(db, pedidoId);
            pedido.AplicarDescuento(5m);
            await db.SaveChangesAsync();
            pedido.CancelarDetalle(pedido.Detalles.Single(d => d.PrecioUnitario == 5m).Id, motivo: null);
            await db.SaveChangesAsync();
            pedido.PedirCuenta();
            await db.SaveChangesAsync();
            return pedido;
        });

        Assert.Equal(EstadoPedido.PorCobrar, final.Estado);
        Assert.Equal(30m, final.Total());
    }
}
