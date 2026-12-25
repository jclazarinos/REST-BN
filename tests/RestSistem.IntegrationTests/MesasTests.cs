using System.Net;
using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Clientes;
using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Application.Mesas;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// CU-15 Gestionar mesas · CU-16 Ver el salón · RN-26 (número único por local) · RN-25 (ocupada derivada) · RN-23 (por local) ·
/// RN-138 (una mesa en uso no se desactiva).
/// Cada test usa un local NUEVO: así sabe exactamente qué mesas hay en él.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class MesasTests(ApiFactory api)
{
    private const string Ruta = "/api/mesas";

    /// <summary>Personal que trabaja solo en ese local: entra directo con él como local de la sesión.</summary>
    private async Task<HttpClient> PersonalDeAsync(string rol, Guid localId) =>
        await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync(rol, localId), ApiFactory.PasswordPersonal);

    private Task<HttpClient> AdminDeAsync(Guid localId) => PersonalDeAsync("Administrador de local", localId);

    private static async Task<MesaDto> CrearMesaAsync(HttpClient cliente, int numero, int capacidad = 4, string? zona = null)
    {
        var resp = await cliente.PostAsJsonAsync(Ruta, new { numero, capacidad, zona });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        return (await resp.Content.ReadFromJsonAsync<MesaDto>(Json.Opciones))!;
    }

    private static async Task<List<MesaDto>> ListarAsync(HttpClient cliente, bool incluirInactivas = false) =>
        (await cliente.GetFromJsonAsync<List<MesaDto>>($"{Ruta}?incluirInactivas={incluirInactivas}", Json.Opciones))!;

    // ---------- CU-15: crear y editar ----------

    [Fact]
    public async Task Crear_mesa_201()
    {
        var admin = await AdminDeAsync(await api.CrearLocalAsync());

        var resp = await admin.PostAsJsonAsync(Ruta, new { numero = 7, capacidad = 6, zona = "  Terraza " });

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var mesa = (await resp.Content.ReadFromJsonAsync<MesaDto>(Json.Opciones))!;
        Assert.Equal(7, mesa.Numero);
        Assert.Equal(6, mesa.Capacidad);
        Assert.Equal("Terraza", mesa.Zona);
        Assert.True(mesa.Activa);
        Assert.False(mesa.Ocupada);
        Assert.Equal($"/api/mesas/{mesa.Id}", resp.Headers.Location?.AbsolutePath);
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(1, 0)]
    public async Task Numero_o_capacidad_cero_400(int numero, int capacidad)
    {
        var admin = await AdminDeAsync(await api.CrearLocalAsync());

        var resp = await admin.PostAsJsonAsync(Ruta, new { numero, capacidad });

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Mesero_no_gestiona_mesas_403()
    {
        var localId = await api.CrearLocalAsync();
        var mesa = await CrearMesaAsync(await AdminDeAsync(localId), 1);
        var mesero = await PersonalDeAsync("Mesero", localId);

        Assert.Equal(HttpStatusCode.Forbidden, (await mesero.PostAsJsonAsync(Ruta, new { numero = 2, capacidad = 4 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mesero.PutAsJsonAsync($"{Ruta}/{mesa.Id}", new { numero = 1, capacidad = 8 })).StatusCode);
    }

    [Fact]
    public async Task Sin_token_401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync(Ruta)).StatusCode);
    }

    [Fact]
    public async Task Actualizar_mesa_200()
    {
        var admin = await AdminDeAsync(await api.CrearLocalAsync());
        var mesa = await CrearMesaAsync(admin, 3, zona: "Salón");

        var resp = await admin.PutAsJsonAsync($"{Ruta}/{mesa.Id}", new { numero = 30, capacidad = 2, zona = (string?)null, activa = true, version = mesa.Version });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var editada = (await resp.Content.ReadFromJsonAsync<MesaDto>(Json.Opciones))!;
        Assert.Equal((30, 2, (string?)null), (editada.Numero, editada.Capacidad, editada.Zona));
    }

    [Fact]
    public async Task Actualizar_mesa_inexistente_404()
    {
        var admin = await AdminDeAsync(await api.CrearLocalAsync());

        var resp = await admin.PutAsJsonAsync($"{Ruta}/{Guid.NewGuid()}", new { numero = 1, capacidad = 4, version = 1 });

        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task Mesa_desactivada_sale_del_salon_pero_no_de_la_gestion()
    {
        var admin = await AdminDeAsync(await api.CrearLocalAsync());
        var mesa = await CrearMesaAsync(admin, 1);
        await CrearMesaAsync(admin, 2);

        (await admin.PutAsJsonAsync($"{Ruta}/{mesa.Id}", new { numero = 1, capacidad = 4, activa = false, version = mesa.Version })).EnsureSuccessStatusCode();

        Assert.Equal([2], (await ListarAsync(admin)).Select(m => m.Numero));
        Assert.Equal([1, 2], (await ListarAsync(admin, incluirInactivas: true)).Select(m => m.Numero));
    }

    // ---------- RN-26: número único por local ----------

    [Fact]
    public async Task Numero_repetido_en_el_local_409()
    {
        var admin = await AdminDeAsync(await api.CrearLocalAsync());
        await CrearMesaAsync(admin, 5);
        var otra = await CrearMesaAsync(admin, 6);

        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(Ruta, new { numero = 5, capacidad = 4 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"{Ruta}/{otra.Id}", new { numero = 5, capacidad = 4, version = otra.Version })).StatusCode);
    }

    [Fact]
    public async Task Mismo_numero_en_otro_local_201()
    {
        await CrearMesaAsync(await AdminDeAsync(await api.CrearLocalAsync()), 1);
        await CrearMesaAsync(await AdminDeAsync(await api.CrearLocalAsync()), 1); // assert de 201 dentro del helper
    }

    // ---------- CU-16 y RN-23: el salón de MI local ----------

    [Fact]
    public async Task Mesero_ve_el_salon_ordenado_por_numero()
    {
        var localId = await api.CrearLocalAsync();
        var admin = await AdminDeAsync(localId);
        await CrearMesaAsync(admin, 10);
        await CrearMesaAsync(admin, 2);
        var mesero = await PersonalDeAsync("Mesero", localId);

        Assert.Equal([2, 10], (await ListarAsync(mesero)).Select(m => m.Numero));
    }

    [Fact]
    public async Task Solo_ve_las_mesas_de_su_local()
    {
        var otroLocal = await api.CrearLocalAsync();
        var ajena = await CrearMesaAsync(await AdminDeAsync(otroLocal), 1);
        var admin = await AdminDeAsync(await api.CrearLocalAsync());
        await CrearMesaAsync(admin, 1);

        var mias = await ListarAsync(admin);

        Assert.DoesNotContain(mias, m => m.Id == ajena.Id);
        Assert.Single(mias);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Ruta}/{ajena.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.PutAsJsonAsync($"{Ruta}/{ajena.Id}", new { numero = 9, capacidad = 4, version = ajena.Version })).StatusCode);
    }

    [Fact]
    public async Task Sin_local_en_la_sesion_403()
    {
        // Con un solo local activo el super admin entraría directo a él; con dos o más entra sin local.
        await api.CrearLocalAsync();
        var superAdmin = await api.CrearClienteAutenticadoAsync();

        var resp = await superAdmin.GetAsync(Ruta);

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        Assert.Contains("Elige un local", await resp.Content.ReadAsStringAsync());
    }

    // ---------- RN-25: ocupada se deriva de los pedidos ----------

    [Fact]
    public async Task Mesa_con_pedido_abierto_figura_ocupada()
    {
        var localId = await api.CrearLocalAsync();
        var admin = await AdminDeAsync(localId);
        var libre = await CrearMesaAsync(admin, 1);
        var ocupada = await CrearMesaAsync(admin, 2);
        var cobrando = await CrearMesaAsync(admin, 3);
        var cancelada = await CrearMesaAsync(admin, 4);

        // Hasta que exista POST /api/pedidos (bloque B), los pedidos se crean directo en la BD.
        var (abiertoId, porCobrarId) = await api.ConDbAsync(async db =>
        {
            var meseroId = await db.Usuarios.Select(u => u.Id).FirstAsync();
            var hoy = TimeProvider.System.HoyEnLima();

            var abierto = Pedido.Abrir(localId, hoy, 1, TipoPedido.Salon, ocupada.Id, meseroId, null, await api.CrearCajaAsync(localId, abierta: false));
            var porCobrar = Pedido.Abrir(localId, hoy, 2, TipoPedido.Salon, cobrando.Id, meseroId, null, await api.CrearCajaAsync(localId, abierta: false));
            porCobrar.AgregarDetalle(await ProductoCualquieraAsync(db), 1, 10m, null, false, DateTime.UtcNow);
            porCobrar.PedirCuenta();
            var anulado = Pedido.Abrir(localId, hoy, 3, TipoPedido.Salon, cancelada.Id, meseroId, null, await api.CrearCajaAsync(localId, abierta: false));
            anulado.Cancelar("Prueba", DateTime.UtcNow);

            db.Pedidos.AddRange(abierto, porCobrar, anulado);
            await db.SaveChangesAsync();
            return (abierto.Id, porCobrar.Id);
        });

        var salon = (await ListarAsync(admin)).ToDictionary(m => m.Id);

        Assert.False(salon[libre.Id].Ocupada);
        Assert.True(salon[ocupada.Id].Ocupada);
        Assert.Equal(abiertoId, salon[ocupada.Id].PedidoActivoId);
        Assert.Equal(porCobrarId, salon[cobrando.Id].PedidoActivoId); // pidió la cuenta: sigue ocupada hasta que Caja cobre
        Assert.False(salon[cancelada.Id].Ocupada);                    // cancelar libera la mesa (RN-69)
    }

    [Fact]
    public async Task La_BD_rechaza_un_segundo_pedido_activo_en_la_misma_mesa()
    {
        // RN-64 a nivel de BD: el índice único parcial es lo que de verdad protege ante dos meseros simultáneos.
        // AppDbContext reconoce ese índice y lo traduce a un 409 con mensaje claro.
        var localId = await api.CrearLocalAsync();
        var mesa = await CrearMesaAsync(await AdminDeAsync(localId), 1);

        var ex = await Assert.ThrowsAsync<ConflictoException>(() => api.ConDbAsync(async db =>
        {
            var meseroId = await db.Usuarios.Select(u => u.Id).FirstAsync();
            var hoy = TimeProvider.System.HoyEnLima();
            db.Pedidos.AddRange(
                Pedido.Abrir(localId, hoy, 1, TipoPedido.Salon, mesa.Id, meseroId, null, await api.CrearCajaAsync(localId, abierta: false)),
                Pedido.Abrir(localId, hoy, 2, TipoPedido.Salon, mesa.Id, meseroId, null, await api.CrearCajaAsync(localId, abierta: false)));
            return await db.SaveChangesAsync();
        }));

        Assert.Equal("La mesa ya tiene un pedido abierto.", ex.Message);
    }

    // ---------- RN-119: resumen del pedido activo en el plano ----------

    /// <summary>Personal de ese local con su id (para ser el mesero de un pedido creado en la BD).</summary>
    private async Task<(HttpClient Cliente, Guid Id)> PersonalConIdAsync(string rol, Guid localId)
    {
        var email = await api.CrearPersonalAsync(rol, localId);
        var cliente = await api.CrearClienteAutenticadoAsync(email, ApiFactory.PasswordPersonal);
        var id = await api.ConDbAsync(db => db.Usuarios.Where(u => u.Email == email).Select(u => u.Id).SingleAsync());
        return (cliente, id);
    }

    /// <summary>Abre en la BD un pedido de salón en esa mesa, con un plato de 2 × S/ 12.50 en cocina (Pendiente).</summary>
    private Task<Guid> AbrirPedidoAsync(Guid localId, Guid mesaId, Guid meseroId, int numero, bool pedirCuenta = false) =>
        api.ConDbAsync(async db =>
        {
            var pedido = Pedido.Abrir(localId, TimeProvider.System.HoyEnLima(), numero, TipoPedido.Salon, mesaId, meseroId, null, await api.CrearCajaAsync(localId, abierta: false));
            pedido.AgregarDetalle(await ProductoCualquieraAsync(db), 2, 12.50m, null, true, DateTime.UtcNow);
            if (pedirCuenta)
            {
                pedido.PedirCuenta();
            }

            db.Pedidos.Add(pedido);
            await db.SaveChangesAsync();
            return pedido.Id;
        });

    [Fact]
    public async Task Listar_mesas_trae_el_resumen_del_pedido_propio()
    {
        var localId = await api.CrearLocalAsync();
        var libre = await CrearMesaAsync(await AdminDeAsync(localId), 1);
        var mesa = await CrearMesaAsync(await AdminDeAsync(localId), 2);
        var (mesero, meseroId) = await PersonalConIdAsync("Mesero", localId);
        var pedidoId = await AbrirPedidoAsync(localId, mesa.Id, meseroId, numero: 7);

        var salon = (await ListarAsync(mesero)).ToDictionary(m => m.Id);

        Assert.Null(salon[libre.Id].PedidoActivo);
        Assert.Equal(new PedidoActivoMesaDto(pedidoId, 7, EstadoPedido.Abierto, meseroId, "Mesero", 25.00m, 0),
            salon[mesa.Id].PedidoActivo);

        // GET /api/mesas/{id} trae el mismo resumen que el listado.
        var una = await mesero.GetFromJsonAsync<MesaDto>($"{Ruta}/{mesa.Id}", Json.Opciones);
        Assert.Equal(salon[mesa.Id].PedidoActivo, una!.PedidoActivo);
    }

    [Fact]
    public async Task Mesero_sin_ver_todos_no_ve_el_resumen_de_una_mesa_ajena()
    {
        var localId = await api.CrearLocalAsync();
        var mesa = await CrearMesaAsync(await AdminDeAsync(localId), 1);
        var (_, duenioId) = await PersonalConIdAsync("Mesero", localId);
        var (otro, _) = await PersonalConIdAsync("Mesero", localId);
        var pedidoId = await AbrirPedidoAsync(localId, mesa.Id, duenioId, numero: 1);

        var ajena = (await ListarAsync(otro)).Single(m => m.Id == mesa.Id);

        // RN-32: sabe que está ocupada (como hasta ahora), pero no ve el pedido de otro mesero.
        Assert.True(ajena.Ocupada);
        Assert.Equal(pedidoId, ajena.PedidoActivoId);
        Assert.Null(ajena.PedidoActivo);
    }

    [Fact]
    public async Task Con_ver_todos_ve_el_resumen_de_todas_las_mesas()
    {
        var localId = await api.CrearLocalAsync();
        var admin = await AdminDeAsync(localId); // Administrador de local: tiene pedidos.ver_todos
        var abierta = await CrearMesaAsync(admin, 1);
        var cobrando = await CrearMesaAsync(admin, 2);
        var (_, meseroId) = await PersonalConIdAsync("Mesero", localId);
        await AbrirPedidoAsync(localId, abierta.Id, meseroId, numero: 1);
        await AbrirPedidoAsync(localId, cobrando.Id, meseroId, numero: 2, pedirCuenta: true);

        var salon = (await ListarAsync(admin)).ToDictionary(m => m.Id);

        Assert.Equal(EstadoPedido.Abierto, salon[abierta.Id].PedidoActivo?.Estado);
        Assert.Equal(EstadoPedido.PorCobrar, salon[cobrando.Id].PedidoActivo?.Estado);
        Assert.Equal(meseroId, salon[cobrando.Id].PedidoActivo?.MeseroId);
    }

    [Fact]
    public async Task Platos_listos_cuenta_solo_los_Listo_y_el_total_excluye_cancelados()
    {
        var localId = await api.CrearLocalAsync();
        var mesa = await CrearMesaAsync(await AdminDeAsync(localId), 1);
        var (mesero, meseroId) = await PersonalConIdAsync("Mesero", localId);

        await api.ConDbAsync(async db =>
        {
            var producto = await ProductoCualquieraAsync(db);
            var ahora = DateTime.UtcNow;
            var pedido = Pedido.Abrir(localId, TimeProvider.System.HoyEnLima(), 1, TipoPedido.Salon, mesa.Id, meseroId, null, await api.CrearCajaAsync(localId, abierta: false));
            pedido.AgregarDetalle(producto, 1, 4m, null, false, ahora);                // nace Listo (RN-66)
            var enCocina = pedido.AgregarDetalle(producto, 1, 6m, null, true, ahora);  // pasa a Listo en cocina
            pedido.AgregarDetalle(producto, 2, 10m, null, true, ahora);               // sigue Pendiente
            var entregado = pedido.AgregarDetalle(producto, 1, 3m, null, false, ahora);
            var cancelado = pedido.AgregarDetalle(producto, 1, 100m, null, true, ahora);

            pedido.CambiarEstadoPlato(enCocina.Id, EstadoCocina.EnPreparacion, ahora);
            pedido.CambiarEstadoPlato(enCocina.Id, EstadoCocina.Listo, ahora);
            pedido.EntregarPlato(entregado.Id, ahora);
            pedido.CancelarDetalle(cancelado.Id, null);
            pedido.AplicarDescuento(3m);

            db.Pedidos.Add(pedido);
            return await db.SaveChangesAsync();
        });

        var resumen = (await ListarAsync(mesero)).Single(m => m.Id == mesa.Id).PedidoActivo!;

        Assert.Equal(2, resumen.PlatosListos);   // el que nació Listo y el que cocina terminó; no el entregado
        Assert.Equal(30m, resumen.Total);        // 4 + 6 + 20 + 3 (sin el cancelado de 100) − 3 de descuento (RN-31)
    }

    /// <summary>Un producto cualquiera (la FK lo exige); si la BD compartida aún no tiene ninguno, lo crea.</summary>
    private static async Task<Guid> ProductoCualquieraAsync(Infrastructure.Persistence.AppDbContext db)
    {
        var id = await db.Productos.Select(p => p.Id).FirstOrDefaultAsync();
        if (id != Guid.Empty)
        {
            return id;
        }

        var categoria = new Categoria { Nombre = Json.Unico("Cat mesas") };
        var producto = new Producto { Categoria = categoria, Nombre = Json.Unico("Prod mesas"), PrecioBase = 10m };
        db.Productos.Add(producto);
        await db.SaveChangesAsync();
        return producto.Id;
    }

    // ---------- RN-138: una mesa en uso no se desactiva ----------

    private static Task<HttpResponseMessage> GuardarAsync(HttpClient admin, MesaDto mesa, bool activa, int capacidad = 4) =>
        admin.PutAsJsonAsync($"{Ruta}/{mesa.Id}", new { numero = mesa.Numero, capacidad, activa, version = mesa.Version });

    private Task<int> AbrirPedidoAsync(Guid localId, Guid mesaId) => api.ConDbAsync(async db =>
    {
        var meseroId = await db.Usuarios.Select(u => u.Id).FirstAsync();
        db.Pedidos.Add(Pedido.Abrir(localId, TimeProvider.System.HoyEnLima(), 1, TipoPedido.Salon, mesaId, meseroId, null, await api.CrearCajaAsync(localId, abierta: false)));
        return await db.SaveChangesAsync();
    });

    [Fact]
    public async Task Desactivar_mesa_con_pedido_activo_422()
    {
        var localId = await api.CrearLocalAsync();
        var admin = await AdminDeAsync(localId);
        var mesa = await CrearMesaAsync(admin, 1);
        var libre = await CrearMesaAsync(admin, 2);
        await AbrirPedidoAsync(localId, mesa.Id);
        Task<int> EstadoAsync(EstadoPedido estado) => api.ConDbAsync(db => db.Pedidos.Where(p => p.MesaId == mesa.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Estado, estado)));

        foreach (var estado in (EstadoPedido[])[EstadoPedido.Abierto, EstadoPedido.PorCobrar])
        {
            await EstadoAsync(estado);
            var resp = await GuardarAsync(admin, mesa, activa: false);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
            Assert.Contains("tiene un pedido sin cerrar", await resp.Content.ReadAsStringAsync());
        }

        (await GuardarAsync(admin, libre, activa: false)).EnsureSuccessStatusCode(); // el pedido de una no frena a otra
        await EstadoAsync(EstadoPedido.Pagado);
        (await GuardarAsync(admin, mesa, activa: false)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Editar_una_mesa_ocupada_sin_desactivarla_200()
    {
        var localId = await api.CrearLocalAsync();
        var admin = await AdminDeAsync(localId);
        var mesa = await CrearMesaAsync(admin, 1);
        await AbrirPedidoAsync(localId, mesa.Id);

        var resp = await GuardarAsync(admin, mesa, activa: true, capacidad: 8);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(8, (await resp.Content.ReadFromJsonAsync<MesaDto>(Json.Opciones))!.Capacidad);
    }

    [Fact]
    public async Task Desactivar_mesa_con_reserva_vigente_422()
    {
        var localId = await api.CrearLocalAsync(reservasHabilitadas: true);
        var admin = await AdminDeAsync(localId);
        var mesa = await CrearMesaAsync(admin, 1);
        var cliente = await admin.PostAsJsonAsync("/api/clientes", new { nombres = Json.Unico("Reserva"), telefono = "987654321" });
        var clienteId = (await cliente.Content.ReadFromJsonAsync<ClienteDto>(Json.Opciones))!.Id;
        (await admin.PostAsJsonAsync("/api/reservas", new
        {
            clienteId,
            fecha = TimeProvider.System.HoyEnLima().AddDays(1),
            hora = "20:00",
            personas = 2,
            mesaId = mesa.Id,
        })).EnsureSuccessStatusCode();
        var reservas = (IQueryable<Reserva> r) => r.Where(x => x.MesaId == mesa.Id);

        foreach (var estado in (EstadoReserva[])[EstadoReserva.Pendiente, EstadoReserva.Confirmada])
        {
            await api.ConDbAsync(db => reservas(db.Reservas).ExecuteUpdateAsync(s => s.SetProperty(r => r.Estado, estado)));
            var resp = await GuardarAsync(admin, mesa, activa: false);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
            Assert.Contains("tiene 1 reserva por atender", await resp.Content.ReadAsStringAsync());
        }

        // Una reserva cuya hora ya pasó (nadie la cerró) no retiene la mesa para siempre.
        await api.ConDbAsync(db => reservas(db.Reservas).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.Inicio, r => r.Inicio.AddDays(-3)).SetProperty(r => r.Fin, r => r.Fin.AddDays(-3))));
        (await GuardarAsync(admin, mesa, activa: false)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Una_reserva_cancelada_no_retiene_la_mesa()
    {
        var localId = await api.CrearLocalAsync(reservasHabilitadas: true);
        var admin = await AdminDeAsync(localId);
        var mesa = await CrearMesaAsync(admin, 1);
        var cliente = await admin.PostAsJsonAsync("/api/clientes", new { nombres = Json.Unico("Reserva"), telefono = "987654321" });
        var clienteId = (await cliente.Content.ReadFromJsonAsync<ClienteDto>(Json.Opciones))!.Id;
        (await admin.PostAsJsonAsync("/api/reservas", new
        {
            clienteId,
            fecha = TimeProvider.System.HoyEnLima().AddDays(1),
            hora = "20:00",
            personas = 2,
            mesaId = mesa.Id,
        })).EnsureSuccessStatusCode();
        await api.ConDbAsync(db => db.Reservas.Where(r => r.MesaId == mesa.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Estado, EstadoReserva.Cancelada)));

        (await GuardarAsync(admin, mesa, activa: false)).EnsureSuccessStatusCode();
    }
}
