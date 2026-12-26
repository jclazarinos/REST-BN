using Mediator;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Caja;
using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Models;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Application.Pedidos;
using RestSistem.Application.Pedidos.Eventos;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Delivery;

public interface IDeliveryService
{
    Task<ResultadoPaginado<EntregaResumenDto>> ListarAsync(ListarEntregasQuery query, CancellationToken ct);
    Task<PedidoDto> ObtenerAsync(Guid pedidoId, CancellationToken ct);
    Task<PedidoDto> CrearAsync(CrearDeliveryRequest request, CancellationToken ct);
    Task<PedidoDto> DespacharAsync(Guid pedidoId, DespacharRequest request, CancellationToken ct);
    Task<PedidoDto> ConfirmarEntregaAsync(Guid pedidoId, CancellationToken ct);
    Task<PedidoDto> RegistrarFalloAsync(Guid pedidoId, RegistrarFalloRequest request, CancellationToken ct);
    Task<PedidoDto> CorregirEntregaAsync(Guid pedidoId, CorregirEntregaRequest request, CancellationToken ct);
}

/// <summary>
/// Pedidos Delivery del local de la sesión. Mismo reparto que los commands de Pedidos (Pedidos/Comandos): el servicio resuelve lo que necesita la BD
/// o la sesión (local, delivery habilitado, carta, número del día); el agregado Pedido custodia el ciclo de la entrega
/// y las reglas entre platos y entrega (RN-74 a RN-78). El permiso (delivery.gestionar) lo exige el controller.
/// </summary>
internal sealed class DeliveryService(
    IAppDbContext db,
    IUsuarioActual actual,
    INumeradorPedidos numerador,
    ICandadoCaja candado,
    CajaAbierta caja,
    PlatosDelPedido platos,
    IPublisher eventos,
    TimeProvider reloj) : IDeliveryService
{
    /// <summary>CU-44: el panel de delivery, del más reciente al más antiguo. Filtra, cuenta y pagina en la BD.</summary>
    public async Task<ResultadoPaginado<EntregaResumenDto>> ListarAsync(ListarEntregasQuery query, CancellationToken ct)
    {
        var pedidos = DelLocal();

        if (query.Estado is { } estado)
        {
            pedidos = pedidos.Where(p => p.Entrega!.Estado == estado);
        }

        if (query.Fecha is { } fecha)
        {
            pedidos = pedidos.Where(p => p.Fecha == fecha);
        }

        return await pedidos
            .OrderByDescending(p => p.Fecha).ThenByDescending(p => p.Numero)
            .AsNoTracking()
            .Select(p => new EntregaResumenDto(
                p.Id,
                p.Fecha,
                p.Numero,
                p.Estado,
                p.Entrega!.Estado,
                p.Entrega.Direccion,
                p.Entrega.NombreContacto,
                p.Entrega.TelefonoContacto,
                p.Entrega.Proveedor,
                p.Entrega.CostoEnvio,
                p.Detalles.Count(d => d.EstadoCocina == EstadoCocina.Pendiente || d.EstadoCocina == EstadoCocina.EnPreparacion),
                p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad * d.PrecioUnitario) - p.Descuento,
                p.CreadoEn,
                p.Entrega.DespachadoEn,
                p.Entrega.EntregadoEn))
            .PaginarAsync(query, ct);
    }

    /// <summary>El pedido Delivery con sus platos y su entrega (el mismo PedidoDto que GET /api/pedidos/{id}).</summary>
    public async Task<PedidoDto> ObtenerAsync(Guid pedidoId, CancellationToken ct) =>
        await PedidoProyecciones.Proyectar(DelLocal().Where(p => p.Id == pedidoId)).FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Delivery", pedidoId);

    /// <summary>CU-25: crea el pedido Delivery y su entrega Pendiente juntos (RN-36). Sus platos entran a la cola.</summary>
    public async Task<PedidoDto> CrearAsync(CrearDeliveryRequest request, CancellationToken ct)
    {
        var localId = LocalDeLaSesion();

        // RN-35: solo al registrar. Apagarlo después no deja huérfanos los delivery que ya están en curso.
        var habilitado = await db.Locales.AsNoTracking()
            .Where(l => l.Id == localId).Select(l => l.DeliveryHabilitado).FirstOrDefaultAsync(ct);
        if (!habilitado)
        {
            throw new ReglaNegocioException("Este local no tiene el delivery habilitado.");
        }

        var hoy = reloj.HoyEnLima();
        var ofertas = await platos.OfertasDisponiblesAsync(localId, request.Detalles, hoy, ct);

        var datos = new DatosEntrega(request.Direccion, request.Referencia, request.NombreContacto, request.TelefonoContacto);

        // Igual que en Salón: primero la caja abierta (RN-152) y al final el número, con todo lo demás validado (RN-70).
        var pedidoId = await candado.CompartidoAsync(localId, async () =>
        {
            var turnoId = await caja.ExigirAsync(localId, ct);
            var numero = await numerador.SiguienteAsync(localId, hoy, ct);
            var pedido = Pedido.AbrirDelivery(localId, hoy, numero, actual.Id, request.Observaciones, datos,
                request.Proveedor, request.CostoEnvio, turnoId);
            var enviados = await platos.AgregarAsync(pedido, request.Detalles, ofertas, ct);

            db.Pedidos.Add(pedido); // la entrega se inserta con él: es parte del agregado
            await db.SaveChangesAsync(ct);
            await eventos.Publish(PlatosEnviados.De(pedido, enviados, actual.Id), ct); // RN-160: misma transacción
            return pedido.Id;
        }, ct);
        return await ObtenerAsync(pedidoId, ct);
    }

    /// <summary>CU-26: Pendiente → EnCamino. RN-75 (todo Listo) y RN-76 (platos Entregado) los aplica la entidad.</summary>
    public async Task<PedidoDto> DespacharAsync(Guid pedidoId, DespacharRequest request, CancellationToken ct)
    {
        var pedido = await CargarAsync(pedidoId, ct);
        pedido.Despachar(request.Proveedor, request.CostoEnvio, Ahora());

        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(pedidoId, ct);
    }

    /// <summary>CU-27: EnCamino → Entregado.</summary>
    public async Task<PedidoDto> ConfirmarEntregaAsync(Guid pedidoId, CancellationToken ct)
    {
        var pedido = await CargarAsync(pedidoId, ct);
        pedido.ConfirmarEntrega(Ahora());

        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(pedidoId, ct);
    }

    /// <summary>CU-27: EnCamino → Fallido, con motivo (RN-78).</summary>
    public async Task<PedidoDto> RegistrarFalloAsync(Guid pedidoId, RegistrarFalloRequest request, CancellationToken ct)
    {
        var pedido = await CargarAsync(pedidoId, ct);
        pedido.RegistrarFallo(request.Motivo);

        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(pedidoId, ct);
    }

    /// <summary>CU-45: corrige los datos de contacto mientras la entrega sigue Pendiente (RN-74).</summary>
    public async Task<PedidoDto> CorregirEntregaAsync(Guid pedidoId, CorregirEntregaRequest request, CancellationToken ct)
    {
        var pedido = await CargarAsync(pedidoId, ct);
        pedido.CorregirEntrega(new DatosEntrega(request.Direccion, request.Referencia, request.NombreContacto, request.TelefonoContacto));

        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(pedidoId, ct);
    }

    // ---------- Reglas que necesitan la BD o la sesión ----------

    /// <summary>
    /// RN-23 y RN-80: los delivery del local de la sesión, los haya registrado quien sea (sin el filtro por mesero de
    /// RN-32: el turno de la tarde despacha lo que registró el de la mañana). Otro local o un pedido que no es Delivery: 404.
    /// </summary>
    private IQueryable<Pedido> DelLocal()
    {
        var localId = LocalDeLaSesion();
        return db.Pedidos.Where(p => p.LocalId == localId && p.Tipo == TipoPedido.Delivery);
    }

    /// <summary>El agregado completo (platos y entrega) con tracking, para modificarlo. RN-73 lo protege al guardar.</summary>
    private async Task<Pedido> CargarAsync(Guid pedidoId, CancellationToken ct) =>
        await DelLocal().ConAgregado().FirstOrDefaultAsync(p => p.Id == pedidoId, ct)
            ?? throw new NoEncontradoException("Delivery", pedidoId);

    private Guid LocalDeLaSesion() =>
        actual.LocalId ?? throw new AccesoDenegadoException("Elige un local para trabajar con sus delivery.");

    private DateTime Ahora() => reloj.GetUtcNow().UtcDateTime;
}
