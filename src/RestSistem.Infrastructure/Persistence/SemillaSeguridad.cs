using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using RestSistem.Domain.Entities;

using P = RestSistem.Domain.Seguridad.Permisos;

namespace RestSistem.Infrastructure.Persistence;

/// <summary>
/// Datos iniciales de seguridad. Dos tipos de dato con reglas distintas:
/// - PERMISOS: los define el código → se SINCRONIZAN en cada arranque (agrega, actualiza y quita).
/// - ROLES: los editan los dueños → solo se crean si la tabla está vacía; nunca se pisan.
/// </summary>
internal static class SemillaSeguridad
{
    /// <summary>Roles base y sus permisos iniciales. Después, los dueños pueden cambiarlos.</summary>
    internal static readonly IReadOnlyList<(string Nombre, string Descripcion, string[] Permisos)> RolesBase =
    [
        ("Administrador de local", "Gestiona la operación diaria de su sede",
        [
            P.UsuariosGestionar, P.CartaDisponibilidad, P.MesasGestionar,
            P.PedidosCrear, P.PedidosVerTodos, P.PedidosCancelar, P.PedidosAplicarDescuento,
            P.CocinaVer, P.CocinaActualizar, P.DeliveryGestionar,
            P.CajaOperar, P.CajaVerCierres, P.PagosRegistrar, P.CuentasDividir,
            P.ComprobantesEmitir, P.ComprobantesAnular, P.ReportesVer, P.ClientesGestionar,
            P.PromocionesAplicar, P.ReservasGestionar,
        ]),
        ("Mesero", "Atiende mesas y toma pedidos", [P.PedidosCrear, P.CuentasDividir, P.CocinaVer]),
        ("Cocinero", "Prepara los platos de la cola de cocina", [P.CocinaVer, P.CocinaActualizar, P.CartaDisponibilidad]),
        ("Cajero", "Cobra, emite comprobantes y gestiona delivery",
        [
            P.PedidosCrear, P.PedidosVerTodos, P.DeliveryGestionar,
            P.CajaOperar, P.PagosRegistrar, P.CuentasDividir, P.ComprobantesEmitir, P.ClientesGestionar,
            P.PromocionesAplicar, P.ReservasGestionar,
        ]),
    ];

    internal static async Task SincronizarPermisosAsync(AppDbContext db, ILogger logger, CancellationToken ct)
    {
        var existentes = await db.Permisos.ToDictionaryAsync(p => p.Codigo, ct);
        var catalogo = P.Catalogo.ToDictionary(d => d.Codigo);

        foreach (var def in P.Catalogo)
        {
            if (existentes.TryGetValue(def.Codigo, out var permiso))
            {
                permiso.Modulo = def.Modulo;          // EF solo genera UPDATE si el valor cambió
                permiso.Descripcion = def.Descripcion;
            }
            else
            {
                db.Permisos.Add(new Permiso { Codigo = def.Codigo, Modulo = def.Modulo, Descripcion = def.Descripcion });
            }
        }

        // Un permiso que ya no está en el código no protege nada: se quita (cascade borra sus rol_permisos).
        var obsoletos = existentes.Values.Where(p => !catalogo.ContainsKey(p.Codigo)).ToList();
        db.Permisos.RemoveRange(obsoletos);

        var cambios = await db.SaveChangesAsync(ct);
        if (cambios > 0)
        {
            logger.LogInformation("Permisos sincronizados con el catálogo ({Cambios} cambios, {Obsoletos} eliminados)", cambios, obsoletos.Count);
        }
    }

    internal static async Task CrearRolesBaseAsync(AppDbContext db, ILogger logger, CancellationToken ct)
    {
        if (await db.Roles.AnyAsync(ct))
        {
            return; // los roles ya son de los dueños: no se tocan
        }

        var permisos = await db.Permisos.ToDictionaryAsync(p => p.Codigo, ct);
        foreach (var (nombre, descripcion, codigos) in RolesBase)
        {
            var rol = new Rol { Nombre = nombre, Descripcion = descripcion, EsSistema = true };
            foreach (var codigo in codigos)
            {
                rol.Permisos.Add(new RolPermiso { Rol = rol, Permiso = permisos[codigo] });
            }

            db.Roles.Add(rol);
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Roles base creados: {Roles}", string.Join(", ", RolesBase.Select(r => r.Nombre)));
    }

    internal static async Task CrearLocalInicialAsync(AppDbContext db, ILogger logger, CancellationToken ct)
    {
        if (await db.Locales.AnyAsync(ct))
        {
            return;
        }

        db.Locales.Add(new Local { Nombre = "Local principal", Direccion = "Por definir" });
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Local inicial creado: 'Local principal' (edita su nombre y dirección)");
    }
}