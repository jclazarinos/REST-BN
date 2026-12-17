using System.Net.Http.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using RestSistem.Application.Roles;
using RestSistem.Domain.Entities;
using RestSistem.Domain.Seguridad;
using RestSistem.Infrastructure.Persistence;
using RestSistem.IntegrationTests.Infraestructura;

namespace RestSistem.IntegrationTests;

/// <summary>Comprueba en un PostgreSQL real lo que DbInicializador deja creado al arrancar.</summary>
[Collection(ApiCollection.Nombre)]
public sealed class SemillaSeguridadTests(ApiFactory api)
{
    private async Task<T> ConDbAsync<T>(Func<AppDbContext, Task<T>> consulta)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await consulta(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    [Fact]
    public async Task Tabla_permisos_es_identica_al_catalogo()
    {
        var codigos = await ConDbAsync(db => db.Permisos.Select(p => p.Codigo).ToListAsync());
        Assert.Equal(Permisos.Catalogo.Select(p => p.Codigo).Order(), codigos.Order());
    }

    [Fact]
    public async Task Crea_los_cuatro_roles_base_con_permisos()
    {
        // Solo los roles de sistema: la BD es compartida y otros tests (RolesTests, UsuariosTests) crean roles propios.
        var roles = await ConDbAsync(db => db.Roles
            .Where(r => r.EsSistema)
            .Select(r => new { r.Nombre, Permisos = r.Permisos.Count })
            .ToListAsync());

        Assert.Equal(
            ["Administrador de local", "Cajero", "Cocinero", "Mesero"],
            roles.Select(r => r.Nombre).Order());
        Assert.All(roles, r => Assert.True(r.Permisos > 0));
    }

    [Fact]
    public async Task Mesero_no_tiene_permisos_de_caja_ni_de_gestion()
    {
        var permisosMesero = await ConDbAsync(db => db.RolPermisos
            .Where(rp => rp.Rol.Nombre == "Mesero")
            .Select(rp => rp.Permiso.Codigo)
            .ToListAsync());

        Assert.Contains(Permisos.PedidosCrear, permisosMesero);
        Assert.DoesNotContain(Permisos.CajaOperar, permisosMesero);
        Assert.DoesNotContain(Permisos.ComprobantesAnular, permisosMesero);
        Assert.DoesNotContain(Permisos.UsuariosGestionar, permisosMesero);
    }

    [Fact]
    public async Task Crea_un_local_inicial()
    {
        var locales = await ConDbAsync(db => db.Locales.CountAsync());
        Assert.True(locales >= 1);
    }

    [Fact]
    public async Task Admin_inicial_es_super_admin()
    {
        var esSuperAdmin = await ConDbAsync(db => db.Usuarios
            .Where(u => u.Email == ApiFactory.AdminEmail)
            .Select(u => u.EsSuperAdmin)
            .SingleAsync());

        Assert.True(esSuperAdmin);
    }

    // ---------- RN-112: un permiso nuevo llega a los roles base que lo traen ----------
    // Un permiso "nuevo" se simula borrándolo de la tabla (cascade quita sus rol_permisos) y volviendo a correr el
    // inicializador real: es exactamente lo que pasa cuando una versión nueva trae un permiso que la BD no tenía.

    [Fact]
    public async Task Roles_base_tienen_su_codigo_estable()
    {
        var codigos = await ConDbAsync(db => db.Roles
            .Where(r => r.EsSistema)
            .ToDictionaryAsync(r => r.Nombre, r => r.Codigo));

        Assert.Equal("administrador_local", codigos["Administrador de local"]);
        Assert.Equal("mesero", codigos["Mesero"]);
        Assert.Equal("cocinero", codigos["Cocinero"]);
        Assert.Equal("cajero", codigos["Cajero"]);
        Assert.Equal(0, await ConDbAsync(db => db.Roles.CountAsync(r => !r.EsSistema && r.Codigo != null)));
    }

    [Fact]
    public async Task RolDto_muestra_el_codigo_del_rol_base()
    {
        var superAdmin = await api.CrearClienteAutenticadoAsync();

        var roles = (await superAdmin.GetFromJsonAsync<List<RolDto>>("/api/roles", Json.Opciones))!;

        Assert.Equal("cajero", roles.Single(r => r.Nombre == "Cajero").Codigo);
        Assert.All(roles.Where(r => !r.EsSistema), r => Assert.Null(r.Codigo));
    }

    [Fact]
    public async Task Permiso_nuevo_llega_a_los_roles_base_que_lo_traen_y_no_a_los_propios()
    {
        var propio = await CrearRolPropioConAsync(Permisos.ReservasGestionar);
        await BorrarPermisoAsync(Permisos.ReservasGestionar);

        await api.Services.InicializarBaseDeDatosAsync();

        Assert.Equal(["administrador_local", "cajero"], await RolesBaseConAsync(Permisos.ReservasGestionar));
        Assert.False(await TienePermisoAsync(propio, Permisos.ReservasGestionar)); // un rol propio no recibe nada solo
    }

    [Fact]
    public async Task Permiso_que_el_duenio_quito_no_vuelve()
    {
        var cajero = await RolIdAsync("cajero");
        await QuitarPermisoAsync(cajero, Permisos.ReservasGestionar);
        try
        {
            await api.Services.InicializarBaseDeDatosAsync(); // el permiso ya existía: no es nuevo

            Assert.False(await TienePermisoAsync(cajero, Permisos.ReservasGestionar));
        }
        finally
        {
            await AgregarPermisoAsync(cajero, Permisos.ReservasGestionar); // otros tests usan al Cajero
        }
    }

    [Fact]
    public async Task Rol_base_renombrado_igual_lo_recibe()
    {
        var cajero = await RolIdAsync("cajero");
        await RenombrarAsync(cajero, Json.Unico("Caja principal"));
        try
        {
            await BorrarPermisoAsync(Permisos.ReservasGestionar);

            await api.Services.InicializarBaseDeDatosAsync();

            Assert.True(await TienePermisoAsync(cajero, Permisos.ReservasGestionar));
        }
        finally
        {
            await RenombrarAsync(cajero, "Cajero"); // otros tests buscan el rol base por su nombre
        }
    }

    [Fact]
    public async Task Volver_a_arrancar_no_duplica_ni_cambia_nada()
    {
        var antes = await ConDbAsync(db => db.RolPermisos.CountAsync());

        await api.Services.InicializarBaseDeDatosAsync();
        await api.Services.InicializarBaseDeDatosAsync();

        Assert.Equal(antes, await ConDbAsync(db => db.RolPermisos.CountAsync()));
        Assert.Equal(4, await ConDbAsync(db => db.Roles.CountAsync(r => r.EsSistema)));
    }

    private Task<int> BorrarPermisoAsync(string codigo) =>
        ConDbAsync(db => db.Permisos.Where(p => p.Codigo == codigo).ExecuteDeleteAsync());

    private Task<Guid> RolIdAsync(string codigoRol) =>
        ConDbAsync(db => db.Roles.Where(r => r.Codigo == codigoRol).Select(r => r.Id).SingleAsync());

    private Task<List<string>> RolesBaseConAsync(string permiso) =>
        ConDbAsync(db => db.RolPermisos
            .Where(rp => rp.Permiso.Codigo == permiso && rp.Rol.EsSistema)
            .Select(rp => rp.Rol.Codigo!)
            .OrderBy(c => c)
            .ToListAsync());

    private Task<bool> TienePermisoAsync(Guid rolId, string permiso) =>
        ConDbAsync(db => db.RolPermisos.AnyAsync(rp => rp.RolId == rolId && rp.Permiso.Codigo == permiso));

    private Task<int> QuitarPermisoAsync(Guid rolId, string permiso) =>
        ConDbAsync(db => db.RolPermisos.Where(rp => rp.RolId == rolId && rp.Permiso.Codigo == permiso).ExecuteDeleteAsync());

    private Task<int> AgregarPermisoAsync(Guid rolId, string permiso) => ConDbAsync(async db =>
    {
        var permisoId = await db.Permisos.Where(p => p.Codigo == permiso).Select(p => p.Id).SingleAsync();
        db.RolPermisos.Add(new RolPermiso { RolId = rolId, PermisoId = permisoId });
        return await db.SaveChangesAsync();
    });

    private Task<int> RenombrarAsync(Guid rolId, string nombre) =>
        ConDbAsync(db => db.Roles.Where(r => r.Id == rolId).ExecuteUpdateAsync(s => s.SetProperty(r => r.Nombre, nombre)));

    private Task<Guid> CrearRolPropioConAsync(string permiso) => ConDbAsync(async db =>
    {
        var rol = new Rol { Nombre = Json.Unico("Propio") };
        rol.Permisos.Add(new RolPermiso { Rol = rol, Permiso = await db.Permisos.SingleAsync(p => p.Codigo == permiso) });
        db.Roles.Add(rol);
        await db.SaveChangesAsync();
        return rol.Id;
    });
}