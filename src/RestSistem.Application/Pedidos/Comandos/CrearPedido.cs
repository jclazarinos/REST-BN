using Mediator;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Application.Pedidos.Consultas;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Pedidos.Comandos;

/// <summary>CU-17: abre un pedido de salón o para llevar, con o sin platos. RN-116: el Request sigue siendo el contrato.</summary>
public sealed record CrearPedidoCommand(CrearPedidoRequest Datos) : ICommand<PedidoDto>;

/// <summary>
/// Reparto del trabajo: el handler resuelve lo que necesita la BD o la sesión (local, mesa, carta, número del día);
/// la entidad Pedido custodia su propio ciclo (salón con mesa, solo Abierto admite platos, etc.).
/// </summary>
internal sealed class CrearPedidoHandler(
    IPedidoRepositorio pedidos,
    IUnidadDeTrabajo unidad,
    ILecturaDb lectura,
    IUsuarioActual actual,
    INumeradorPedidos numerador,
    PlatosDelPedido platos,
    TimeProvider reloj) : ICommandHandler<CrearPedidoCommand, PedidoDto>
{
    public async ValueTask<PedidoDto> Handle(CrearPedidoCommand command, CancellationToken ct)
    {
        var datos = command.Datos;
        var localId = PedidoConsultas.LocalDeLaSesion(actual);
        var tipo = datos.Tipo!.Value;

        // RN-72: un delivery nace junto con su entrega (dirección, contacto): tiene su propio caso de uso.
        if (tipo == TipoPedido.Delivery)
        {
            throw new ReglaNegocioException("Los pedidos de delivery se registran con su entrega (módulo Delivery).");
        }

        if (tipo == TipoPedido.Salon)
        {
            await ValidarMesaAsync(localId, datos.MesaId, ct);
        }

        var hoy = reloj.HoyEnLima();
        var ofertas = await platos.OfertasDisponiblesAsync(localId, datos.Detalles, hoy, ct);

        // El número se pide al final, cuando todo lo validable ya se validó: así casi nunca se desperdicia uno.
        var numero = await numerador.SiguienteAsync(localId, hoy, ct);
        var pedido = Pedido.Abrir(localId, hoy, numero, tipo, datos.MesaId, actual.Id, datos.Observaciones);
        platos.Agregar(pedido, datos.Detalles, ofertas);

        pedidos.Agregar(pedido); // RN-117
        await unidad.GuardarAsync(ct); // RN-118. Si otro mesero ganó la mesa en este instante: 409 (lo traduce AppDbContext)
        return await PedidoLectura.ObtenerAsync(lectura, actual, pedido.Id, ct);
    }

    /// <summary>RN-27 (salón con mesa), RN-65 (del local y activa) y RN-64 (libre). Solo lee: ILecturaDb.</summary>
    private async Task ValidarMesaAsync(Guid localId, Guid? mesaId, CancellationToken ct)
    {
        if (mesaId is null)
        {
            throw new ReglaNegocioException("Un pedido de salón necesita una mesa.");
        }

        // RN-64: una mesa está ocupada si tiene un pedido activo (Abierto o PorCobrar), como el índice ux_pedidos_mesa_activa.
        // De cualquier local: el filtro por local ya lo aplica la mesa. EF la traduce como subconsulta (EXISTS).
        var pedidosActivos = lectura.Pedidos
            .Where(p => p.Estado == EstadoPedido.Abierto || p.Estado == EstadoPedido.PorCobrar);
        var mesa = await lectura.Mesas
            .Where(m => m.Id == mesaId && m.LocalId == localId)
            .Select(m => new
            {
                m.Numero,
                m.Activa,
                Ocupada = pedidosActivos.Any(p => p.MesaId == m.Id),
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
}
