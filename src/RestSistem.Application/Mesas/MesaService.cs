using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Application.Mesas;

public interface IMesaService
{
    Task<IReadOnlyList<MesaDto>> ListarAsync(ListarMesasQuery query, CancellationToken ct);
    Task<MesaDto> ObtenerAsync(Guid id, CancellationToken ct);
    Task<MesaDto> CrearAsync(GuardarMesaRequest request, CancellationToken ct);
    Task<MesaDto> ActualizarAsync(Guid id, ActualizarMesaRequest request, CancellationToken ct);
}

/// <summary>
/// Mesas del local de la sesión (CU-15, CU-16). Todo se filtra por ese local (RN-23): una mesa de otra sede
/// responde 404, como si no existiera. No hay borrado: una mesa con historia se desactiva.
/// </summary>
internal sealed class MesaService(IAppDbContext db, IUsuarioActual actual, TimeProvider reloj) : IMesaService
{
    public async Task<IReadOnlyList<MesaDto>> ListarAsync(ListarMesasQuery query, CancellationToken ct)
    {
        var localId = LocalDeLaSesion();
        var mesas = db.Mesas.AsNoTracking().Where(m => m.LocalId == localId);
        if (!query.IncluirInactivas)
        {
            mesas = mesas.Where(m => m.Activa);
        }

        // Se ordena ANTES de proyectar: EF no sabe traducir una propiedad de un DTO creado con constructor.
        return await Proyectar(mesas.OrderBy(m => m.Numero)).ToListAsync(ct);
    }

    public async Task<MesaDto> ObtenerAsync(Guid id, CancellationToken ct)
    {
        var localId = LocalDeLaSesion();
        return await Proyectar(db.Mesas.AsNoTracking().Where(m => m.Id == id && m.LocalId == localId)).FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Mesa", id);
    }

    public async Task<MesaDto> CrearAsync(GuardarMesaRequest request, CancellationToken ct)
    {
        var mesa = new Mesa { LocalId = LocalDeLaSesion() };
        await AplicarAsync(mesa, request, ct);
        db.Mesas.Add(mesa);
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(mesa.Id, ct);
    }

    public async Task<MesaDto> ActualizarAsync(Guid id, ActualizarMesaRequest request, CancellationToken ct)
    {
        var localId = LocalDeLaSesion();
        var leida = await db.Mesas
            .Where(m => m.Id == id && m.LocalId == localId)
            .Select(m => new { Mesa = m, Version = EF.Property<uint>(m, PropiedadVersion) })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Mesa", id);

        // RN-150: la versión viajó hasta la pantalla y volvió. Si alguien guarda después de esta lectura, lo ataja el
        // UPDATE con "AND xmin = @leido" (también 409).
        if (leida.Version != request.Version)
        {
            throw new ConflictoException(
                "Otra persona modificó esta mesa después de que la abriste. Vuelve a cargarla e intenta de nuevo.");
        }

        var mesa = leida.Mesa;
        if (mesa.Activa && !request.Activa)
        {
            await ExigirSinUsoAsync(mesa, ct);
        }

        await AplicarAsync(mesa, request, ct);
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(mesa.Id, ct);
    }

    /// <summary>
    /// RN-138: una mesa inactiva sale del plano. Con un pedido activo se lo llevaría consigo, y una reserva vigente se
    /// quedaría sin mesa al llegar el cliente.
    /// </summary>
    private async Task ExigirSinUsoAsync(Mesa mesa, CancellationToken ct)
    {
        if (await db.Pedidos.AnyAsync(
            p => p.MesaId == mesa.Id && (p.Estado == EstadoPedido.Abierto || p.Estado == EstadoPedido.PorCobrar), ct))
        {
            throw new ReglaNegocioException($"No puedes desactivar la mesa {mesa.Numero}: tiene un pedido sin cerrar.");
        }

        var ahora = reloj.GetUtcNow().UtcDateTime;
        var reservas = await db.Reservas.CountAsync(
            r => r.MesaId == mesa.Id && r.Fin > ahora
                && (r.Estado == EstadoReserva.Pendiente || r.Estado == EstadoReserva.Confirmada), ct);
        if (reservas > 0)
        {
            throw new ReglaNegocioException(
                $"No puedes desactivar la mesa {mesa.Numero}: tiene {(reservas == 1 ? "1 reserva" : $"{reservas} reservas")} por atender. Pásalas a otra mesa o cancélalas.");
        }
    }

    private Guid LocalDeLaSesion() =>
        actual.LocalId ?? throw new AccesoDenegadoException("Elige un local para trabajar con sus mesas.");

    private async Task AplicarAsync(Mesa mesa, GuardarMesaRequest request, CancellationToken ct)
    {
        // RN-26: el número es único dentro del local (otro local puede repetirlo). El índice único lo garantiza;
        // esta consulta solo da un mensaje claro en el caso normal.
        if (await db.Mesas.AnyAsync(m => m.LocalId == mesa.LocalId && m.Numero == request.Numero && m.Id != mesa.Id, ct))
        {
            throw new ConflictoException($"Ya existe la mesa {request.Numero} en este local.");
        }

        mesa.Numero = request.Numero;
        mesa.Capacidad = request.Capacidad;
        mesa.Zona = string.IsNullOrWhiteSpace(request.Zona) ? null : request.Zona.Trim();
        mesa.Activa = request.Activa;
    }

    /// <summary>La versión (xmin) es una propiedad sombra: el dominio no sabe de persistencia. La configura MesaConfiguration.</summary>
    private const string PropiedadVersion = "Version";

    /// <summary>
    /// RN-25: ocupada = tiene un pedido Abierto o PorCobrar. Se calcula en la misma consulta (una subconsulta por fila
    /// que PostgreSQL resuelve con el índice parcial ux_pedidos_mesa_activa), no guardando un flag que podría desincronizarse.
    /// RN-119: el resumen de ese pedido sale en la MISMA consulta (sin N+1), pero solo si quien consulta puede verlo,
    /// con la misma regla que PedidoConsultas.Visibles (RN-32): con pedidos.ver_todos, todos; si no, solo los propios.
    /// RN-146: la próxima reserva también sale aquí, para quien sea del local, porque no lleva datos del cliente.
    /// No se usa Visibles aquí porque el salón lo ve todo el personal del local, y Visibles exige pedidos.crear.
    /// </summary>
    private IQueryable<MesaDto> Proyectar(IQueryable<Mesa> mesas)
    {
        var verTodos = actual.TienePermiso(Permisos.PedidosVerTodos);
        var yo = actual.Id;
        var ahora = reloj.GetUtcNow().UtcDateTime;
        var pronto = ahora.AddMinutes(Reserva.AvisoEnPlanoMinutos);

        return mesas.Select(m => new MesaDto(m.Id, m.Numero, m.Capacidad, m.Zona, m.Activa,
            db.Pedidos
                .Where(p => p.MesaId == m.Id && (p.Estado == EstadoPedido.Abierto || p.Estado == EstadoPedido.PorCobrar))
                .Select(p => (Guid?)p.Id)
                .FirstOrDefault(),
            db.Pedidos
                .Where(p => p.MesaId == m.Id && (p.Estado == EstadoPedido.Abierto || p.Estado == EstadoPedido.PorCobrar))
                .Where(p => verTodos || p.MeseroId == yo)
                .Select(p => new PedidoActivoMesaDto(
                    p.Id,
                    p.Numero,
                    p.Estado,
                    p.MeseroId,
                    p.Mesero.Nombre,
                    p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado).Sum(d => d.Cantidad * d.PrecioUnitario) - p.Descuento,
                    p.Detalles.Count(d => d.EstadoCocina == EstadoCocina.Listo)))
                .FirstOrDefault(),
            db.Reservas
                .Where(r => r.MesaId == m.Id && r.Inicio <= pronto && r.Fin > ahora
                    && (r.Estado == EstadoReserva.Pendiente || r.Estado == EstadoReserva.Confirmada))
                .OrderBy(r => r.Inicio)
                .Select(r => new ProximaReservaMesaDto(r.Inicio, r.Personas))
                .FirstOrDefault(),
            EF.Property<uint>(m, PropiedadVersion)));
    }
}
