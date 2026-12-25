using System.Net;
using System.Net.Http.Json;

using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Locales;
using RestSistem.Domain.Entities;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>CU-06 Gestionar locales · RN-12 (nombre único) · RN-15 (local inactivo) · RN-16 (no se borran) ·
/// RN-136 (cuándo no se puede desactivar).</summary>
[Collection(ApiCollection.Nombre)]
public sealed class LocalesTests(ApiFactory api)
{
    private const string Ruta = "/api/locales";

    private static object Local(string nombre, bool activo = true, string? codigoSunat = "0002", uint version = 0) =>
        new { nombre, direccion = "Av. Larco 345, Miraflores", telefono = "014445555", codigoSunat, deliveryHabilitado = true, activo, version };

    [Fact]
    public async Task Crear_como_super_admin_devuelve_201_con_location()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var nombre = Json.Unico("Sede Miraflores");

        var resp = await client.PostAsJsonAsync(Ruta, Local(nombre));

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        Assert.NotNull(resp.Headers.Location);
        var creado = await resp.Content.ReadFromJsonAsync<LocalDto>(Json.Opciones);
        Assert.Equal(nombre, creado!.Nombre);
        Assert.True(creado.DeliveryHabilitado);
        Assert.True(creado.Activo);
    }

    [Fact]
    public async Task Crear_sin_token_devuelve_401()
    {
        var resp = await api.CreateClient().PostAsJsonAsync(Ruta, Local(Json.Unico("Sede")));
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Administrador_de_local_no_gestiona_locales_403()
    {
        // locales.gestionar es de los dueños: el rol base "Administrador de local" no lo tiene.
        var adminLocal = await api.CrearClientePersonalAsync("Administrador de local");

        Assert.Equal(HttpStatusCode.Forbidden, (await adminLocal.GetAsync(Ruta)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await adminLocal.PostAsJsonAsync(Ruta, Local(Json.Unico("Sede")))).StatusCode);
    }

    [Fact]
    public async Task Crear_con_codigo_sunat_invalido_devuelve_400()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var resp = await client.PostAsJsonAsync(Ruta, Local(Json.Unico("Sede"), codigoSunat: "12A"));
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Crear_nombre_duplicado_sin_importar_mayusculas_devuelve_409()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var nombre = Json.Unico("Sede Surco");
        (await client.PostAsJsonAsync(Ruta, Local(nombre))).EnsureSuccessStatusCode();

        var resp = await client.PostAsJsonAsync(Ruta, Local(nombre.ToUpperInvariant()));

        Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
    }

    [Fact]
    public async Task Obtener_y_actualizar_inexistente_devuelven_404()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var id = Guid.NewGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Ruta}/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"{Ruta}/{id}", Local(Json.Unico("Sede")))).StatusCode);
    }

    [Fact]
    public async Task Actualizar_y_filtrar_solo_activos()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var prefijo = Json.Unico("Sede Filtro");
        var crear = await client.PostAsJsonAsync(Ruta, Local($"{prefijo} A"));
        var local = await crear.Content.ReadFromJsonAsync<LocalDto>(Json.Opciones);
        (await client.PostAsJsonAsync(Ruta, Local($"{prefijo} B"))).EnsureSuccessStatusCode();

        var put = await client.PutAsJsonAsync($"{Ruta}/{local!.Id}", Local($"{prefijo} A", activo: false, version: local.Version));
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var actualizado = await put.Content.ReadFromJsonAsync<LocalDto>(Json.Opciones);
        Assert.False(actualizado!.Activo);
        Assert.NotNull(actualizado.ActualizadoEn);

        var todos = await client.GetFromJsonAsync<ResultadoPaginado<LocalDto>>($"{Ruta}?buscar={Uri.EscapeDataString(prefijo)}", Json.Opciones);
        var activos = await client.GetFromJsonAsync<ResultadoPaginado<LocalDto>>($"{Ruta}?buscar={Uri.EscapeDataString(prefijo)}&soloActivos=true", Json.Opciones);
        Assert.Equal(2, todos!.Total);
        Assert.Equal(1, activos!.Total);
    }

    [Fact]
    public async Task No_existe_DELETE_un_local_se_desactiva()
    {
        // RN-16: un local tiene historia (ventas, cierres); no hay endpoint de borrado.
        var client = await api.CrearClienteAutenticadoAsync();
        var resp = await client.DeleteAsync($"{Ruta}/{await api.CrearLocalAsync()}");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, resp.StatusCode);
    }

    [Fact]
    public async Task Local_desactivado_saca_a_su_personal_del_login()
    {
        // RN-15: quien solo trabaja en un local inactivo se queda sin locales disponibles → 403.
        var client = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync();
        var email = await api.CrearPersonalAsync("Mesero", localId);
        var local = await client.GetFromJsonAsync<LocalDto>($"{Ruta}/{localId}", Json.Opciones);

        (await client.PutAsJsonAsync($"{Ruta}/{localId}", Local(local!.Nombre, activo: false, version: local.Version))).EnsureSuccessStatusCode();
        var login = await api.CreateClient().PostAsJsonAsync("/api/auth/login", new { email, password = ApiFactory.PasswordPersonal });

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
    }

    // ---------- RN-136: cuándo no se puede desactivar ----------

    private static Task<HttpResponseMessage> GuardarAsync(HttpClient client, LocalDto local, bool activo) =>
        client.PutAsJsonAsync($"{Ruta}/{local.Id}", Local(local.Nombre, activo, version: local.Version));

    private static async Task<LocalDto> LeerAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<LocalDto>($"{Ruta}/{id}", Json.Opciones))!;

    /// <summary>422 con ese motivo, y el local sigue activo.</summary>
    private static async Task ComprobarQueNoSeDesactivaAsync(HttpClient client, Guid localId, string motivo)
    {
        var resp = await GuardarAsync(client, await LeerAsync(client, localId), activo: false);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resp.StatusCode);
        Assert.Contains(motivo, (await resp.Content.ReadFromJsonAsync<ProblemDetails>(Json.Opciones))!.Detail);
        Assert.True((await LeerAsync(client, localId)).Activo);
    }

    [Fact]
    public async Task Desactivar_el_ultimo_local_activo_devuelve_422()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync();

        // La BD se comparte: los demás locales activos se apagan solo durante este test (la colección no corre en paralelo).
        var otros = await api.ConDbAsync(db => db.Locales.Where(l => l.Activo && l.Id != localId).Select(l => l.Id).ToListAsync());
        Task<int> PonerOtrosAsync(bool activo) => api.ConDbAsync(db =>
            db.Locales.Where(l => otros.Contains(l.Id)).ExecuteUpdateAsync(s => s.SetProperty(l => l.Activo, activo)));

        await PonerOtrosAsync(false);
        try
        {
            await ComprobarQueNoSeDesactivaAsync(client, localId, "es el único local activo");
        }
        finally
        {
            await PonerOtrosAsync(true);
        }

        (await GuardarAsync(client, await LeerAsync(client, localId), activo: false)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Desactivar_con_turno_de_caja_abierto_devuelve_422_y_al_cerrarlo_se_puede()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync();
        var cajero = await api.CrearClienteAutenticadoAsync(await api.CrearPersonalAsync("Cajero", localId), ApiFactory.PasswordPersonal);
        (await cajero.PostAsJsonAsync("/api/caja/turnos", new { montoInicial = 100m })).EnsureSuccessStatusCode();

        await ComprobarQueNoSeDesactivaAsync(client, localId, "tiene 1 turno de caja abierto. Ciérralos primero.");

        // La caja abierta de un local no frena a otro.
        var otro = await LeerAsync(client, await api.CrearLocalAsync());
        (await GuardarAsync(client, otro, activo: false)).EnsureSuccessStatusCode();

        (await cajero.PostAsJsonAsync("/api/caja/turnos/actual/cerrar", new { montoDeclarado = 100m })).EnsureSuccessStatusCode();
        (await GuardarAsync(client, await LeerAsync(client, localId), activo: false)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Desactivar_con_pedidos_sin_cerrar_devuelve_422()
    {
        var client = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync();
        await api.ConDbAsync(async db =>
        {
            var meseroId = await db.Usuarios.Where(u => u.Email == ApiFactory.AdminEmail).Select(u => u.Id).SingleAsync();
            for (var numero = 1; numero <= 4; numero++)
            {
                db.Pedidos.Add(Pedido.Abrir(localId, new DateOnly(2026, 12, 24), numero, TipoPedido.ParaLlevar, null, meseroId, null, await api.CrearCajaAsync(localId, abierta: false)));
            }

            return await db.SaveChangesAsync();
        });
        Task<int> EstadoAsync(int numero, EstadoPedido estado) => api.ConDbAsync(db =>
            db.Pedidos.Where(p => p.LocalId == localId && p.Numero == numero).ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Estado, estado)
                .SetProperty(p => p.MotivoCancelacion, estado == EstadoPedido.Cancelado ? "Se fue" : null)));
        await EstadoAsync(2, EstadoPedido.PorCobrar);
        await EstadoAsync(3, EstadoPedido.Pagado);
        await EstadoAsync(4, EstadoPedido.Cancelado);

        // Cuentan el Abierto y el PorCobrar; el Pagado y el Cancelado ya terminaron.
        await ComprobarQueNoSeDesactivaAsync(client, localId, "tiene 2 pedidos sin cerrar.");

        await EstadoAsync(1, EstadoPedido.Cancelado);
        await EstadoAsync(2, EstadoPedido.Pagado);
        (await GuardarAsync(client, await LeerAsync(client, localId), activo: false)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Editar_un_local_inactivo_no_se_bloquea()
    {
        // La regla mira el paso de activo a inactivo: corregir un local ya cerrado no depende de lo que tenga pendiente.
        var client = await api.CrearClienteAutenticadoAsync();
        var localId = await api.CrearLocalAsync();
        await api.ConDbAsync(async db =>
        {
            var meseroId = await db.Usuarios.Where(u => u.Email == ApiFactory.AdminEmail).Select(u => u.Id).SingleAsync();
            await db.Locales.Where(l => l.Id == localId).ExecuteUpdateAsync(s => s.SetProperty(l => l.Activo, false));
            db.Pedidos.Add(Pedido.Abrir(localId, new DateOnly(2026, 12, 24), 1, TipoPedido.ParaLlevar, null, meseroId, null, await api.CrearCajaAsync(localId, abierta: false)));
            return await db.SaveChangesAsync();
        });

        var resp = await GuardarAsync(client, await LeerAsync(client, localId), activo: false);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }
}
