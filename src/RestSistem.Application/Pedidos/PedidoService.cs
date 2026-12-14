using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Models;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Domain.Entities;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Application.Pedidos;

public interface IPedidoService
{
    Task<ResultadoPaginado<PedidoResumenDto>> ListarAsync(ListarPedidosQuery query, CancellationToken ct);
    Task<PedidoDto> ObtenerAsync(Guid id, CancellationToken ct);
    Task<PedidoDto> CrearAsync(CrearPedidoRequest request, CancellationToken ct);
    Task<PedidoDto> AgregarDetallesAsync(Guid id, AgregarDetallesRequest request, CancellationToken ct);
    Task<PedidoDto> PedirCuentaAsync(Guid id, CancellationToken ct);
    Task<PedidoDto> CancelarAsync(Guid id, CancelarPedidoRequest request, CancellationToken ct);
    Task<PedidoDto> CancelarDetalleAsync(Guid id, Guid detalleId, CancelarDetalleRequest request, CancellationToken ct);
    Task<PedidoDto> AplicarDescuentoAsync(Guid id, AplicarDescuentoRequest request, CancellationToken ct);
    Task<PedidoDto> EntregarPlatoAsync(Guid id, Guid detalleId, CancellationToken ct);
}

/// <summary>
/// Pedidos del local de la sesión. Reparto del trabajo:
/// el servicio resuelve lo que necesita la BD o la sesión (local, permisos, mesa, carta, número del día);
/// la entidad Pedido custodia su propio ciclo (solo Abierto admite platos, salón con mesa, etc.).
/// </summary>
internal sealed class PedidoService(
    IAppDbContext db,
    IUsuarioActual actual,
    INumeradorPedidos numerador,
    TimeProvider reloj) : IPedidoService
{
    /// <summary>
    /// CU-19: pedidos visibles para la sesión (su local; sin ver_todos, solo los propios), del más reciente al más antiguo.
    /// Filtra, ordena, cuenta y pagina en la BD.
    /// </summary>
    public async Task<ResultadoPaginado<PedidoResumenDto>> ListarAsync(ListarPedidosQuery query, CancellationToken ct)
    {
        var pedidos = Visibles();

        if (query.Estado is { } estado)
        {
            pedidos = pedidos.Where(p => p.Estado == estado);
        }

        if (query.MesaId is { } mesaId)
        {
            pedidos = pedidos.Where(p => p.MesaId == mesaId);
        }

        if (query.Fecha is { } fecha)
        {
            pedidos = pedidos.Where(p => p.Fecha == fecha);
        }

        return await Resumir(pedidos.OrderByDescending(p => p.Fecha).ThenByDescending(p => p.Numero))
            .PaginarAsync(query, ct);
    }

    public async Task<PedidoDto> ObtenerAsync(Guid id, CancellationToken ct) =>
        await Proyectar(Visibles().Where(p => p.Id == id)).FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Pedido", id);

    /// <summary>CU-17: abre un pedido de salón o para llevar, con o sin platos.</summary>
    public async Task<PedidoDto> CrearAsync(CrearPedidoRequest request, CancellationToken ct)
    {
        var localId = LocalDeLaSesion();
        var tipo = request.Tipo!.Value;

        // RN-72: un delivery nace junto con su entrega (dirección, contacto): tiene su propio caso de uso.
        if (tipo == TipoPedido.Delivery)
        {
            throw new ReglaNegocioException("Los pedidos de delivery se registran con su entrega (módulo Delivery).");
        }

        if (tipo == TipoPedido.Salon)
        {
            await ValidarMesaAsync(localId, request.MesaId, ct);
        }

        var hoy = reloj.HoyEnLima();
        var ofertas = await OfertasDisponiblesAsync(localId, request.Detalles, hoy, ct);

        // El número se pide al final, cuando todo lo validable ya se validó: así casi nunca se desperdicia uno.
        var numero = await numerador.SiguienteAsync(localId, hoy, ct);
        var pedido = Pedido.Abrir(localId, hoy, numero, tipo, request.MesaId, actual.Id, request.Observaciones);
        AgregarLineas(pedido, request.Detalles, ofertas);

        db.Pedidos.Add(pedido);
        await db.SaveChangesAsync(ct); // si otro mesero ganó la mesa en este instante: 409 (lo traduce AppDbContext)
        return await ObtenerAsync(pedido.Id, ct);
    }

    /// <summary>CU-18: agrega platos a un pedido que sigue Abierto (RN-29, lo exige la entidad).</summary>
    public async Task<PedidoDto> AgregarDetallesAsync(Guid id, AgregarDetallesRequest request, CancellationToken ct)
    {
        var pedido = await CargarAsync(id, ct);

        var ofertas = await OfertasDisponiblesAsync(pedido.LocalId, request.Detalles, reloj.HoyEnLima(), ct);
        AgregarLineas(pedido, request.Detalles, ofertas);

        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(pedido.Id, ct);
    }

    /// <summary>CU-20: Abierto → PorCobrar. RN-68 (con platos) lo exige la entidad.</summary>
    public async Task<PedidoDto> PedirCuentaAsync(Guid id, CancellationToken ct)
    {
        var pedido = await CargarAsync(id, ct);
        pedido.PedirCuenta();

        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(pedido.Id, ct);
    }

    /// <summary>CU-21: cancela el pedido y sus platos no entregados; la mesa queda libre (RN-69, en la entidad).</summary>
    public async Task<PedidoDto> CancelarAsync(Guid id, CancelarPedidoRequest request, CancellationToken ct)
    {
        var pedido = await CargarAsync(id, ct);
        pedido.Cancelar(request.Motivo, reloj.GetUtcNow().UtcDateTime);

        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(pedido.Id, ct);
    }

    /// <summary>
    /// CU-42 y RN-71. El permiso depende del estado del plato, así que no cabe en una policy del controller:
    /// Pendiente → basta pedidos.crear (el mesero corrige su pedido); EnPreparacion o Listo → pedidos.cancelar (403).
    /// Lo demás (motivo si cocina ya empezó, entregado, ya cancelado, descuento) lo exige la entidad (422).
    /// </summary>
    public async Task<PedidoDto> CancelarDetalleAsync(Guid id, Guid detalleId, CancelarDetalleRequest request, CancellationToken ct)
    {
        var pedido = await CargarAsync(id, ct);
        var detalle = pedido.Detalles.FirstOrDefault(d => d.Id == detalleId)
            ?? throw new NoEncontradoException("Plato del pedido", detalleId);

        var permisoNecesario = detalle.EstadoCocina is EstadoCocina.EnPreparacion or EstadoCocina.Listo
            ? Permisos.PedidosCancelar
            : Permisos.PedidosCrear;

        // Quien puede cancelar platos en cocina también puede quitar uno pendiente.
        if (!actual.TienePermiso(permisoNecesario) && !actual.TienePermiso(Permisos.PedidosCancelar))
        {
            throw new AccesoDenegadoException(
                $"Para cancelar un plato {detalle.EstadoCocina} necesitas el permiso {permisoNecesario}.");
        }

        pedido.CancelarDetalle(detalleId, request.Motivo);

        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(pedido.Id, ct);
    }

    /// <summary>CU-22: monto fijo en soles. RN-67 (entre 0 y el subtotal) lo exige la entidad.</summary>
    public async Task<PedidoDto> AplicarDescuentoAsync(Guid id, AplicarDescuentoRequest request, CancellationToken ct)
    {
        var pedido = await CargarAsync(id, ct);
        pedido.AplicarDescuento(request.Monto!.Value);

        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(pedido.Id, ct);
    }

    /// <summary>CU-43 y RN-33: el mesero entrega un plato Listo de un pedido que puede ver (RN-32).</summary>
    public async Task<PedidoDto> EntregarPlatoAsync(Guid id, Guid detalleId, CancellationToken ct)
    {
        var pedido = await CargarAsync(id, ct);
        if (pedido.Detalles.All(d => d.Id != detalleId))
        {
            throw new NoEncontradoException("Plato del pedido", detalleId);
        }

        pedido.EntregarPlato(detalleId, reloj.GetUtcNow().UtcDateTime);

        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(pedido.Id, ct);
    }

    // ---------- Reglas que necesitan la BD o la sesión ----------

    /// <summary>El pedido visible para la sesión con sus platos, para modificarlo (con tracking). Ajeno o inexistente: 404.</summary>
    private async Task<Pedido> CargarAsync(Guid id, CancellationToken ct) =>
        await Visibles().Include(p => p.Detalles).FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new NoEncontradoException("Pedido", id);

    private Guid LocalDeLaSesion() =>
        actual.LocalId ?? throw new AccesoDenegadoException("Elige un local para trabajar con sus pedidos.");

    /// <summary>
    /// RN-23 (solo el local de la sesión) y RN-32 (sin pedidos.ver_todos, solo los propios). Lo ajeno responde 404:
    /// ni siquiera se confirma que exista.
    /// </summary>
    private IQueryable<Pedido> Visibles()
    {
        var localId = LocalDeLaSesion();

        // "pedidos.crear O pedidos.ver_todos": una policy exige un solo permiso, así que la O se resuelve aquí.
        var verTodos = actual.TienePermiso(Permisos.PedidosVerTodos);
        if (!verTodos && !actual.TienePermiso(Permisos.PedidosCrear))
        {
            throw new AccesoDenegadoException("Necesitas el permiso pedidos.crear o pedidos.ver_todos.");
        }

        var pedidos = db.Pedidos.Where(p => p.LocalId == localId);
        if (!verTodos)
        {
            var yo = actual.Id;
            pedidos = pedidos.Where(p => p.MeseroId == yo);
        }

        return pedidos;
    }

    /// <summary>RN-27 (salón con mesa), RN-65 (del local y activa) y RN-64 (libre).</summary>
    private async Task ValidarMesaAsync(Guid localId, Guid? mesaId, CancellationToken ct)
    {
        if (mesaId is null)
        {
            throw new ReglaNegocioException("Un pedido de salón necesita una mesa.");
        }

        var mesa = await db.Mesas.AsNoTracking()
            .Where(m => m.Id == mesaId && m.LocalId == localId)
            .Select(m => new
            {
                m.Numero,
                m.Activa,
                Ocupada = db.Pedidos.Any(p => p.MesaId == m.Id && (p.Estado == EstadoPedido.Abierto || p.Estado == EstadoPedido.PorCobrar)),
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Mesa", mesaId);

        if (!mesa.Activa)
        {
            throw new ReglaNegocioException($"La mesa {mesa.Numero} está desactivada.");
        }

        // El caso normal da este mensaje; el caso simultáneo lo atrapa el índice ux_pedidos_mesa_activa.
        if (mesa.Ocupada)
        {
            throw new ConflictoException($"La mesa {mesa.Numero} ya tiene un pedido abierto.");
        }
    }

    private sealed record Oferta(Guid ProductoId, decimal Precio, bool RequiereCocina);

    /// <summary>
    /// RN-24: cada producto pedido debe estar en la carta de HOY de esta sede: publicado y visible, producto y categoría
    /// activos, y no agotado hoy. Es la misma regla que GET /api/carta. Si alguno falla, se rechaza todo y se nombran.
    /// </summary>
    private async Task<Dictionary<Guid, Oferta>> OfertasDisponiblesAsync(
        Guid localId, IReadOnlyCollection<DetallePedidoRequest> lineas, DateOnly hoy, CancellationToken ct)
    {
        var ids = lineas.Select(l => l.ProductoId!.Value).Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var ofertas = await db.ProductoLocales.AsNoTracking()
            .Where(pl => pl.LocalId == localId && ids.Contains(pl.ProductoId)
                && pl.Visible && pl.Producto.Activo && pl.Producto.Categoria.Activa
                && pl.AgotadoEl != hoy) // EF traduce el != con nulos: "agotado_el <> hoy OR agotado_el IS NULL"
            .Select(pl => new Oferta(pl.ProductoId, pl.Precio, pl.Producto.RequiereCocina))
            .ToDictionaryAsync(o => o.ProductoId, ct);

        var faltan = ids.Where(id => !ofertas.ContainsKey(id)).ToList();
        if (faltan.Count > 0)
        {
            var nombres = await db.Productos.AsNoTracking()
                .Where(p => faltan.Contains(p.Id)).OrderBy(p => p.Nombre).Select(p => p.Nombre).ToListAsync(ct);
            var desconocidos = faltan.Count - nombres.Count;
            if (desconocidos > 0)
            {
                nombres.Add($"{desconocidos} producto(s) inexistente(s)");
            }

            throw new ReglaNegocioException($"No están disponibles hoy en este local: {string.Join(", ", nombres)}.");
        }

        return ofertas;
    }

    /// <summary>RN-28: el precio se copia de la sede en este momento; RN-66: la entidad decide si nace Listo.</summary>
    private void AgregarLineas(Pedido pedido, IEnumerable<DetallePedidoRequest> lineas, Dictionary<Guid, Oferta> ofertas)
    {
        var ahora = reloj.GetUtcNow().UtcDateTime;
        foreach (var linea in lineas)
        {
            var oferta = ofertas[linea.ProductoId!.Value];
            pedido.AgregarDetalle(oferta.ProductoId, linea.Cantidad, oferta.Precio, linea.Nota, oferta.RequiereCocina, ahora);
        }
    }

    // ---------- Lectura ----------

    /// <summary>
    /// Una consulta con los platos anidados. El subtotal se suma aquí con la misma regla que Pedido.Subtotal() (RN-31):
    /// solo platos no cancelados.
    /// </summary>
    private static IQueryable<PedidoDto> Proyectar(IQueryable<Pedido> pedidos) =>
        pedidos.AsNoTracking().Select(p => new PedidoDto(
            p.Id,
            p.Fecha,
            p.Numero,
            p.Tipo,
            p.Estado,
            p.MesaId,
            p.Mesa != null ? p.Mesa.Numero : null,
            p.MeseroId,
            p.Mesero.Nombre,
            p.Observaciones,
            p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad * d.PrecioUnitario),
            p.Descuento,
            p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad * d.PrecioUnitario) - p.Descuento,
            p.CreadoEn,
            p.Detalles
                .OrderBy(d => d.CreadoEn).ThenBy(d => d.Id)
                .Select(d => new PedidoDetalleDto(d.Id, d.ProductoId, d.Producto.Nombre, d.Cantidad, d.PrecioUnitario,
                    d.Cantidad * d.PrecioUnitario, d.Nota, d.EstadoCocina, d.MotivoCancelacion))
                .ToList()));

    /// <summary>Fila del listado: sin los platos, pero con el mismo subtotal y total que Proyectar (RN-31).</summary>
    private static IQueryable<PedidoResumenDto> Resumir(IQueryable<Pedido> pedidos) =>
        pedidos.AsNoTracking().Select(p => new PedidoResumenDto(
            p.Id,
            p.Fecha,
            p.Numero,
            p.Tipo,
            p.Estado,
            p.MesaId,
            p.Mesa != null ? p.Mesa.Numero : null,
            p.MeseroId,
            p.Mesero.Nombre,
            p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad),
            p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad * d.PrecioUnitario),
            p.Descuento,
            p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad * d.PrecioUnitario) - p.Descuento,
            p.CreadoEn));
}
