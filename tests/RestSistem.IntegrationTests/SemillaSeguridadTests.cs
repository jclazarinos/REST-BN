using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
}