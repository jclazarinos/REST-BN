using Mediator;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Pedidos.Comandos;
using RestSistem.Application.Pedidos.Consultas;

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
/// TEMPORAL (migración a CQRS, bloques 2 y 3): ya no tiene lógica. Cada método envía su query o su command por el mediator
/// (Pedidos/Consultas y Pedidos/Comandos), así los tests de integración recorren los handlers nuevos sin cambiar el
/// controller. En el bloque 4 el controller usa IMediator y este servicio se borra.
/// </summary>
internal sealed class PedidoService(ISender mediator) : IPedidoService
{
    public async Task<ResultadoPaginado<PedidoResumenDto>> ListarAsync(ListarPedidosQuery query, CancellationToken ct) =>
        await mediator.Send(query, ct);

    public async Task<PedidoDto> ObtenerAsync(Guid id, CancellationToken ct) =>
        await mediator.Send(new ObtenerPedidoQuery(id), ct);

    public async Task<PedidoDto> CrearAsync(CrearPedidoRequest request, CancellationToken ct) =>
        await mediator.Send(new CrearPedidoCommand(request), ct);

    public async Task<PedidoDto> AgregarDetallesAsync(Guid id, AgregarDetallesRequest request, CancellationToken ct) =>
        await mediator.Send(new AgregarDetallesCommand(id, request), ct);

    public async Task<PedidoDto> PedirCuentaAsync(Guid id, CancellationToken ct) =>
        await mediator.Send(new PedirCuentaCommand(id), ct);

    public async Task<PedidoDto> CancelarAsync(Guid id, CancelarPedidoRequest request, CancellationToken ct) =>
        await mediator.Send(new CancelarPedidoCommand(id, request), ct);

    public async Task<PedidoDto> CancelarDetalleAsync(Guid id, Guid detalleId, CancelarDetalleRequest request, CancellationToken ct) =>
        await mediator.Send(new CancelarDetalleCommand(id, detalleId, request), ct);

    public async Task<PedidoDto> AplicarDescuentoAsync(Guid id, AplicarDescuentoRequest request, CancellationToken ct) =>
        await mediator.Send(new AplicarDescuentoCommand(id, request), ct);

    public async Task<PedidoDto> EntregarPlatoAsync(Guid id, Guid detalleId, CancellationToken ct) =>
        await mediator.Send(new EntregarPlatoCommand(id, detalleId), ct);
}
