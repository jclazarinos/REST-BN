using System.Net;
using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Application.Mesas;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>
/// CU-15 Gestionar mesas · CU-16 Ver el salón · RN-23 (número único por local) · RN-25 (ocupada derivada) · RN-32 (por local).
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

        var resp = await admin.PutAsJsonAsync($"{Ruta}/{mesa.Id}", new { numero = 30, capacidad = 2, zona = (string?)null, activa = true });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var editada = (await resp.Content.ReadFromJsonAsync<MesaDto>(Json.Opciones))!;
        Assert.Equal((30, 2, (string?)null), (editada.Numero, editada.Capacidad, editada.Zona));
    }

    [Fact]
    public async Task Actualizar_mesa_inexistente_404()
    {
        var admin = await AdminDeAsync(await api.CrearLocalAsync());

        var resp = await admin.PutAsJsonAsync($"{Ruta}/{Guid.NewGuid()}", new { numero = 1, capacidad = 4 });

        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task Mesa_desactivada_sale_del_salon_pero_no_de_la_gestion()
    {
        var admin = await AdminDeAsync(await api.CrearLocalAsync());
        var mesa = await CrearMesaAsync(admin, 1);
        await CrearMesaAsync(admin, 2);

        (await admin.PutAsJsonAsync($"{Ruta}/{mesa.Id}", new { numero = 1, capacidad = 4, activa = false })).EnsureSuccessStatusCode();

        Assert.Equal([2], (await ListarAsync(admin)).Select(m => m.Numero));
        Assert.Equal([1, 2], (await ListarAsync(admin, incluirInactivas: true)).Select(m => m.Numero));
    }

    // ---------- RN-23: número único por local ----------

    [Fact]
    public async Task Numero_repetido_en_el_local_409()
    {
        var admin = await AdminDeAsync(await api.CrearLocalAsync());
        await CrearMesaAsync(admin, 5);
        var otra = await CrearMesaAsync(admin, 6);

        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(Ruta, new { numero = 5, capacidad = 4 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"{Ruta}/{otra.Id}", new { numero = 5, capacidad = 4 })).StatusCode);
    }

    [Fact]
    public async Task Mismo_numero_en_otro_local_201()
    {
        await CrearMesaAsync(await AdminDeAsync(await api.CrearLocalAsync()), 1);
        await CrearMesaAsync(await AdminDeAsync(await api.CrearLocalAsync()), 1); // assert de 201 dentro del helper
    }

    // ---------- CU-16 y RN-32: el salón de MI local ----------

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
            (await admin.PutAsJsonAsync($"{Ruta}/{ajena.Id}", new { numero = 9, capacidad = 4 })).StatusCode);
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

            var abierto = Pedido.Abrir(localId, hoy, 1, TipoPedido.Salon, ocupada.Id, meseroId, null);
            var porCobrar = Pedido.Abrir(localId, hoy, 2, TipoPedido.Salon, cobrando.Id, meseroId, null);
            porCobrar.AgregarDetalle(await ProductoCualquieraAsync(db), 1, 10m, null, false, DateTime.UtcNow);
            porCobrar.PedirCuenta();
            var anulado = Pedido.Abrir(localId, hoy, 3, TipoPedido.Salon, cancelada.Id, meseroId, null);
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
                Pedido.Abrir(localId, hoy, 1, TipoPedido.Salon, mesa.Id, meseroId, null),
                Pedido.Abrir(localId, hoy, 2, TipoPedido.Salon, mesa.Id, meseroId, null));
            return await db.SaveChangesAsync();
        }));

        Assert.Equal("La mesa ya tiene un pedido abierto.", ex.Message);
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
}
