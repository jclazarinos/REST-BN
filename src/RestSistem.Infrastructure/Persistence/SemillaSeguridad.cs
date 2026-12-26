using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using RestSistem.Domain.Entities;

using P = RestSistem.Domain.Seguridad.Permisos;

namespace RestSistem.Infrastructure.Persistence;

/// <summary>
/// Datos iniciales de seguridad. Dos tipos de dato con reglas distintas:
/// - PERMISOS: los define el código → se SINCRONIZAN en cada arranque (agrega, actualiza y quita).
/// - ROLES: los editan los dueños → solo se crean si la tabla está vacía; nunca se pisan. Única excepción (RN-112):
///   un permiso que aparece por primera vez se agrega, UNA vez, a los roles base que lo traen en su definición.
/// </summary>
internal static class SemillaSeguridad
{
    /// <summary>
    /// Roles base y sus permisos iniciales. Después, los dueños pueden cambiarlos (y renombrarlos). Codigo es su identidad
    /// estable (RN-112): no cambiarlo nunca, porque la migración AgregarCodigoRolBase y las BD existentes lo usan.
    /// </summary>
    internal static readonly IReadOnlyList<(string Codigo, string Nombre, string Descripcion, string[] Permisos)> RolesBase =
    [
        ("administrador_local", "Administrador de local", "Gestiona la operación diaria de su sede",
        [
            P.UsuariosGestionar, P.CartaDisponibilidad, P.MesasGestionar,
            P.PedidosCrear, P.PedidosVerTodos, P.PedidosCancelar, P.PedidosAnularPlato, P.PedidosAplicarDescuento,
            P.CocinaVer, P.CocinaActualizar, P.DeliveryGestionar,
            P.CajaOperar, P.CajaVerCierres, P.PagosRegistrar, P.PagosAnular, P.CuentasDividir,
            P.ComprobantesEmitir, P.ComprobantesAnular, P.ReportesVer, P.ClientesGestionar,
            P.PromocionesAplicar, P.ReservasGestionar, P.InventarioOperar,
        ]),
        ("mesero", "Mesero", "Atiende mesas y toma pedidos", [P.PedidosCrear, P.CuentasDividir, P.CocinaVer]),
        ("cocinero", "Cocinero", "Prepara los platos de la cola de cocina", [P.CocinaVer, P.CocinaActualizar, P.CartaDisponibilidad]),
        ("cajero", "Cajero", "Cobra, emite comprobantes y gestiona delivery",
        [
            P.PedidosCrear, P.PedidosVerTodos, P.PedidosAnularPlato, P.DeliveryGestionar,
            P.CajaOperar, P.PagosRegistrar, P.CuentasDividir, P.ComprobantesEmitir, P.ClientesGestionar,
            P.PromocionesAplicar, P.ReservasGestionar,
        ]),
    ];

    internal static async Task SincronizarPermisosAsync(AppDbContext db, ILogger logger, CancellationToken ct)
    {
        var existentes = await db.Permisos.ToDictionaryAsync(p => p.Codigo, ct);
        var catalogo = P.Catalogo.ToDictionary(d => d.Codigo);
        var nuevos = new List<Permiso>();

        foreach (var def in P.Catalogo)
        {
            if (existentes.TryGetValue(def.Codigo, out var permiso))
            {
                permiso.Modulo = def.Modulo;          // EF solo genera UPDATE si el valor cambió
                permiso.Descripcion = def.Descripcion;
            }
            else
            {
                var nuevo = new Permiso { Codigo = def.Codigo, Modulo = def.Modulo, Descripcion = def.Descripcion };
                db.Permisos.Add(nuevo);
                nuevos.Add(nuevo);
            }
        }

        // Un permiso que ya no está en el código no protege nada: se quita (cascade borra sus rol_permisos).
        var obsoletos = existentes.Values.Where(p => !catalogo.ContainsKey(p.Codigo)).ToList();
        db.Permisos.RemoveRange(obsoletos);

        // RN-112: en el mismo SaveChanges que crea los permisos nuevos (todo o nada).
        await RepartirPermisosNuevosAsync(db, nuevos, logger, ct);

        var cambios = await db.SaveChangesAsync(ct);
        if (cambios > 0)
        {
            logger.LogInformation("Permisos sincronizados con el catálogo ({Cambios} cambios, {Obsoletos} eliminados)", cambios, obsoletos.Count);
        }
    }

    /// <summary>
    /// RN-112: un permiso que NO estaba en la tabla se agrega a los roles base que lo traen en RolesBase. Se reconocen por
    /// Codigo, no por el nombre (los dueños pueden renombrarlos). Una sola vez: en el arranque siguiente el permiso ya
    /// existe y no se vuelve a tocar, así que si un dueño se lo quita a un rol, queda quitado. Los roles propios nunca
    /// reciben permisos solos. En una BD nueva aún no hay roles: CrearRolesBaseAsync los creará completos.
    /// </summary>
    private static async Task RepartirPermisosNuevosAsync(AppDbContext db, List<Permiso> nuevos, ILogger logger, CancellationToken ct)
    {
        if (nuevos.Count == 0)
        {
            return;
        }

        var rolesBase = await db.Roles
            .Where(r => r.EsSistema && r.Codigo != null)
            .ToDictionaryAsync(r => r.Codigo!, ct);

        foreach (var permiso in nuevos)
        {
            var destinos = RolesBase
                .Where(rb => rb.Permisos.Contains(permiso.Codigo) && rolesBase.ContainsKey(rb.Codigo))
                .Select(rb => rolesBase[rb.Codigo])
                .ToList();

            foreach (var rol in destinos)
            {
                db.RolPermisos.Add(new RolPermiso { Rol = rol, Permiso = permiso });
            }

            if (destinos.Count > 0)
            {
                logger.LogInformation("Permiso nuevo {Permiso} agregado a los roles base: {Roles}",
                    permiso.Codigo, string.Join(", ", destinos.Select(r => r.Nombre)));
            }
        }
    }

    internal static async Task CrearRolesBaseAsync(AppDbContext db, ILogger logger, CancellationToken ct)
    {
        if (await db.Roles.AnyAsync(ct))
        {
            await AvisarRolesBaseSinCodigoAsync(db, logger, ct);
            return; // los roles ya son de los dueños: no se tocan
        }

        var permisos = await db.Permisos.ToDictionaryAsync(p => p.Codigo, ct);
        foreach (var (codigoRol, nombre, descripcion, codigosPermiso) in RolesBase)
        {
            var rol = new Rol { Codigo = codigoRol, Nombre = nombre, Descripcion = descripcion, EsSistema = true };
            foreach (var codigo in codigosPermiso)
            {
                rol.Permisos.Add(new RolPermiso { Rol = rol, Permiso = permisos[codigo] });
            }

            db.Roles.Add(rol);
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Roles base creados: {Roles}", string.Join(", ", RolesBase.Select(r => r.Nombre)));
    }

    /// <summary>
    /// RN-112: un rol base que un dueño renombró ANTES de la migración AgregarCodigoRolBase quedó sin código y no recibiría
    /// los permisos nuevos. No se adivina cuál es: se avisa en cada arranque hasta que alguien le ponga su código.
    /// </summary>
    private static async Task AvisarRolesBaseSinCodigoAsync(AppDbContext db, ILogger logger, CancellationToken ct)
    {
        var conCodigo = await db.Roles.Where(r => r.Codigo != null).Select(r => r.Codigo!).ToListAsync(ct);
        foreach (var faltante in RolesBase.Select(rb => rb.Codigo).Except(conCodigo))
        {
            logger.LogWarning(
                "Ningún rol tiene el código de rol base '{Codigo}': no recibirá permisos nuevos. Si se renombró, asígnaselo: " +
                "UPDATE roles SET codigo = '{Codigo}' WHERE id = '<id del rol>' AND es_sistema;", faltante, faltante);
        }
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