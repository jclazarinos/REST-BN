using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Caja;
using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Domain.Entities;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Application.Reservas;

public interface IReservaService
{
    Task<IReadOnlyList<ReservaDto>> ListarAsync(ListarReservasQuery query, CancellationToken ct);
    Task<ReservaDto> ObtenerAsync(Guid id, CancellationToken ct);
    Task<ReservaDto> CrearAsync(GuardarReservaRequest request, CancellationToken ct);
    Task<ReservaDto> ActualizarAsync(Guid id, ActualizarReservaRequest request, CancellationToken ct);
    Task<ReservaDto> ConfirmarAsync(Guid id, CancellationToken ct);
    Task<ReservaDto> CancelarAsync(Guid id, CancelarReservaRequest request, CancellationToken ct);
    Task<ReservaDto> MarcarNoAsistioAsync(Guid id, CancellationToken ct);
    Task<ReservaDto> RegistrarLlegadaAsync(Guid id, LlegadaReservaRequest request, CancellationToken ct);
}

/// <summary>
/// CU-41, CU-55 y CU-56: la agenda de reservas del local de la sesión (lo de otro local: 404). El ciclo y los datos
/// (RN-109, RN-110) los cuida Reserva; aquí, lo que necesita la BD: sede habilitada (RN-56), cliente, mesa, que no se
/// cruce con otra reserva (RN-108; la restricción de exclusión cubre además las carreras) y la llegada que abre el
/// pedido (RN-111).
/// </summary>
internal sealed class ReservaService(
    IAppDbContext db,
    IUsuarioActual actual,
    INumeradorPedidos numerador,
    ICandadoCaja candado,
    CajaAbierta caja,
    ConfiguracionReservas configuracion,
    TimeProvider reloj) : IReservaService
{
    public async Task<IReadOnlyList<ReservaDto>> ListarAsync(ListarReservasQuery query, CancellationToken ct)
    {
        var fecha = query.Fecha ?? reloj.HoyEnLima();
        var desde = HoraLocal.InicioDelDiaUtc(fecha);
        var hasta = HoraLocal.InicioDelDiaUtc(fecha.AddDays(1));

        var q = DelLocal().Where(r => r.Inicio >= desde && r.Inicio < hasta);
        if (query.Estado is { } estado)
        {
            q = q.Where(r => r.Estado == estado);
        }

        if (query.MesaId is { } mesaId)
        {
            q = q.Where(r => r.MesaId == mesaId);
        }

        var filas = await Proyectar(q.OrderBy(r => r.Inicio).ThenBy(r => r.Id)).ToListAsync(ct);
        return filas.Select(Dto).ToList();
    }

    public async Task<ReservaDto> ObtenerAsync(Guid id, CancellationToken ct) =>
        Dto(await Proyectar(DelLocal().Where(r => r.Id == id)).FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Reserva", id));

    public async Task<ReservaDto> CrearAsync(GuardarReservaRequest request, CancellationToken ct)
    {
        var localId = LocalDeLaSesion();

        // RN-56: como el delivery, solo se mira al registrar; apagarlo después no anula las reservas existentes.
        var habilitadas = await db.Locales.Where(l => l.Id == localId).Select(l => l.ReservasHabilitadas).FirstAsync(ct);
        if (!habilitadas)
        {
            throw new ReglaNegocioException("Esta sede no tiene reservas habilitadas.");
        }

        var datos = await DatosAsync(localId, request, excepto: null, ct);
        var reserva = Reserva.Registrar(localId, datos, Ahora());

        db.Reservas.Add(reserva);
        await db.SaveChangesAsync(ct); // si otra reserva ganó la mesa en este instante: 409 (exclusión)
        return await ObtenerAsync(reserva.Id, ct);
    }

    public async Task<ReservaDto> ActualizarAsync(Guid id, ActualizarReservaRequest request, CancellationToken ct)
    {
        var leida = await DelLocal().Where(r => r.Id == id)
            .Select(r => new { Reserva = r, Version = EF.Property<uint>(r, PropiedadVersion) })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Reserva", id);
        var reserva = leida.Reserva;

        // RN-144: la versión viajó hasta la pantalla y volvió. Si alguien guarda después de esta lectura, lo ataja el
        // UPDATE con "AND xmin = @leido" (también 409).
        if (leida.Version != request.Version)
        {
            throw new ConflictoException(
                "Otra persona modificó esta reserva después de que la abriste. Vuelve a cargarla e intenta de nuevo.");
        }

        var datos = await DatosAsync(reserva.LocalId, request, excepto: id, ct);

        reserva.Editar(datos, Ahora());
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(id, ct);
    }

    public Task<ReservaDto> ConfirmarAsync(Guid id, CancellationToken ct) => CambiarAsync(id, r => r.Confirmar(), ct);

    public Task<ReservaDto> CancelarAsync(Guid id, CancelarReservaRequest request, CancellationToken ct) =>
        CambiarAsync(id, r => r.Cancelar(request.Motivo), ct);

    public Task<ReservaDto> MarcarNoAsistioAsync(Guid id, CancellationToken ct) =>
        CambiarAsync(id, r => r.MarcarNoAsistio(Ahora()), ct);

    /// <summary>
    /// CU-56 y RN-111: la reserva pasa a Atendida y se abre el pedido de salón de la mesa con el cliente, en un solo
    /// SaveChanges. Si otro ocupó la mesa a la vez, el índice ux_pedidos_mesa_activa responde 409 y nada se guarda.
    /// Abre un pedido a nombre de quien registra la llegada: exige también pedidos.crear.
    /// </summary>
    public async Task<ReservaDto> RegistrarLlegadaAsync(Guid id, LlegadaReservaRequest request, CancellationToken ct)
    {
        if (!actual.TienePermiso(Permisos.PedidosCrear))
        {
            throw new AccesoDenegadoException("Registrar la llegada abre el pedido de la mesa: necesitas también pedidos.crear.");
        }

        var reserva = await CargarAsync(id, ct);

        // RN-145 y estado, antes de pedir un número del día: así una reserva cerrada no deja un número sin usar.
        if (!reserva.EstaActiva)
        {
            throw new ReglaNegocioException($"La reserva está {reserva.Estado}: ya no se puede registrar su llegada.");
        }

        // RN-145: abriría hoy un pedido y cerraría sin vuelta atrás una reserva futura. Llegar temprano ese día sí vale.
        var dia = HoraLocal.ALima(reserva.Inicio).Fecha;
        if (reloj.HoyEnLima() < dia)
        {
            throw new ReglaNegocioException($"La reserva es para el {dia:dd/MM/yyyy}: su llegada se registra desde ese día.");
        }

        var mesaId = request.MesaId ?? reserva.MesaId
            ?? throw new ReglaNegocioException("La reserva no tiene mesa: indica dónde se sienta el cliente.");
        await ValidarMesaLibreAsync(reserva.LocalId, mesaId, ct);

        var cliente = await db.Clientes.AsNoTracking()
            .Where(c => c.Id == reserva.ClienteId)
            .Select(c => new { c.Tipo, c.AnonimizadoEn })
            .FirstAsync(ct);

        var hoy = reloj.HoyEnLima();
        await candado.CompartidoAsync(reserva.LocalId, async () =>
        {
            var turnoId = await caja.ExigirAsync(reserva.LocalId, ct); // RN-152: sin caja, la reserva queda como estaba
            var numero = await numerador.SiguienteAsync(reserva.LocalId, hoy, ct);
            var pedido = Pedido.Abrir(reserva.LocalId, hoy, numero, TipoPedido.Salon, mesaId, actual.Id, reserva.Nota, turnoId);
            if (cliente.AnonimizadoEn is null) // si pidió suprimir sus datos después de reservar, el pedido va sin cliente
            {
                pedido.AsignarCliente(reserva.ClienteId, cliente.Tipo);
            }

            reserva.RegistrarLlegada(pedido.Id, mesaId);
            db.Pedidos.Add(pedido);
            return await db.SaveChangesAsync(ct);
        }, ct);
        return await ObtenerAsync(id, ct);
    }

    // ---------- Reglas que necesitan la BD o la sesión ----------

    private async Task<ReservaDto> CambiarAsync(Guid id, Action<Reserva> cambio, CancellationToken ct)
    {
        var reserva = await CargarAsync(id, ct);
        cambio(reserva);
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(id, ct);
    }

    /// <summary>RN-110 y RN-108 con mensajes claros. Fecha y hora llegan en hora de Lima y se guardan en UTC.</summary>
    private async Task<DatosReserva> DatosAsync(Guid localId, GuardarReservaRequest request, Guid? excepto, CancellationToken ct)
    {
        var clienteId = request.ClienteId!.Value;
        var cliente = await db.Clientes.AsNoTracking()
            .Where(c => c.Id == clienteId)
            .Select(c => new { c.AnonimizadoEn })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Cliente", clienteId);
        if (cliente.AnonimizadoEn is not null)
        {
            throw new ReglaNegocioException("El cliente fue anonimizado: no se le puede reservar.");
        }

        var inicio = HoraLocal.DesdeLima(request.Fecha!.Value, request.Hora!.Value);
        var fin = inicio.AddMinutes(request.DuracionMinutos ?? configuracion.DuracionMinutos);

        int? capacidad = null;
        if (request.MesaId is { } mesaId)
        {
            var mesa = await db.Mesas.AsNoTracking()
                .Where(m => m.Id == mesaId && m.LocalId == localId)
                .Select(m => new { m.Numero, m.Capacidad, m.Activa })
                .FirstOrDefaultAsync(ct)
                ?? throw new NoEncontradoException("Mesa", mesaId);
            if (!mesa.Activa)
            {
                throw new ReglaNegocioException($"La mesa {mesa.Numero} está desactivada.");
            }

            // RN-108: el caso normal da este mensaje; dos reservas simultáneas las ataja la restricción de exclusión.
            var cruce = await db.Reservas.AnyAsync(r => r.MesaId == mesaId && r.Id != excepto
                && (r.Estado == EstadoReserva.Pendiente || r.Estado == EstadoReserva.Confirmada)
                && r.Inicio < fin && inicio < r.Fin, ct);
            if (cruce)
            {
                throw new ConflictoException($"La mesa {mesa.Numero} ya está reservada en ese horario.");
            }

            capacidad = mesa.Capacidad;
        }

        return new DatosReserva(clienteId, inicio, fin, request.Personas!.Value, request.MesaId, capacidad, request.Nota);
    }

    /// <summary>RN-64 y RN-65 para la mesa donde se sienta: del local, activa y libre.</summary>
    private async Task ValidarMesaLibreAsync(Guid localId, Guid mesaId, CancellationToken ct)
    {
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

        if (mesa.Ocupada)
        {
            throw new ConflictoException($"La mesa {mesa.Numero} ya tiene un pedido abierto.");
        }
    }

    private async Task<Reserva> CargarAsync(Guid id, CancellationToken ct) =>
        await DelLocal().FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new NoEncontradoException("Reserva", id);

    private IQueryable<Reserva> DelLocal()
    {
        var localId = LocalDeLaSesion();
        return db.Reservas.Where(r => r.LocalId == localId);
    }

    private Guid LocalDeLaSesion() =>
        actual.LocalId ?? throw new AccesoDenegadoException("Elige un local para trabajar con sus reservas.");

    private DateTime Ahora() => reloj.GetUtcNow().UtcDateTime;

    /// <summary>La versión (xmin) es una propiedad sombra, como en Clientes. La configura ReservaConfiguration.</summary>
    private const string PropiedadVersion = "Version";

    /// <summary>Lo que se lee de la BD; la fecha y hora de Lima se calculan después, en memoria.</summary>
    private sealed record Fila(
        Guid Id, Guid ClienteId, string Cliente, string? ClienteTelefono, Guid? MesaId, int? MesaNumero, DateTime Inicio,
        DateTime Fin, int Personas, EstadoReserva Estado, string? Nota, string? MotivoCancelacion, Guid? PedidoId,
        DateTime CreadoEn, uint Version);

    private static IQueryable<Fila> Proyectar(IQueryable<Reserva> reservas) =>
        reservas.AsNoTracking().Select(r => new Fila(r.Id, r.ClienteId, r.Cliente.Nombres, r.Cliente.Telefono, r.MesaId,
            r.Mesa != null ? r.Mesa.Numero : null, r.Inicio, r.Fin, r.Personas, r.Estado, r.Nota, r.MotivoCancelacion,
            r.PedidoId, r.CreadoEn, EF.Property<uint>(r, PropiedadVersion)));

    private static ReservaDto Dto(Fila f)
    {
        var (fecha, hora) = HoraLocal.ALima(f.Inicio);
        return new ReservaDto(f.Id, f.ClienteId, f.Cliente, f.ClienteTelefono, f.MesaId, f.MesaNumero, fecha, hora,
            f.Inicio, f.Fin, f.Personas, f.Estado, f.Nota, f.MotivoCancelacion, f.PedidoId, f.CreadoEn, f.Version);
    }
}
