using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Models;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Caja;

public interface ITurnoService
{
    Task<TurnoDto> AbrirAsync(AbrirTurnoRequest request, CancellationToken ct);
    Task<TurnoDto> ObtenerActualAsync(CancellationToken ct);
    Task<TurnoDto> CerrarAsync(CerrarTurnoRequest request, CancellationToken ct);
    Task<ResultadoPaginado<TurnoResumenDto>> ListarAsync(ListarTurnosQuery query, CancellationToken ct);

    Task<IReadOnlyList<CajeroDto>> CajerosAsync(CancellationToken ct);
    Task<TurnoDto> ObtenerAsync(Guid id, CancellationToken ct);
}

/// <summary>
/// Turnos de caja. Abrir, ver el propio y cerrar son del cajero sobre SU turno (caja.operar); ver los cierres del local
/// es de quien supervisa (caja.ver_cierres). Los permisos los exige el controller.
/// </summary>
internal sealed class TurnoService(IAppDbContext db, IUsuarioActual actual, TimeProvider reloj) : ITurnoService
{
    /// <summary>CU-29 y RN-42: un turno abierto por cajero, en el local de la sesión.</summary>
    public async Task<TurnoDto> AbrirAsync(AbrirTurnoRequest request, CancellationToken ct)
    {
        var localId = actual.LocalId ?? throw new AccesoDenegadoException("Elige un local para abrir caja.");

        // El caso normal da este mensaje; dos aperturas simultáneas las atrapa ux_turnos_caja_cajero_abierto (409).
        var abiertoEn = await db.TurnosCaja.AsNoTracking()
            .Where(t => t.CajeroId == actual.Id && t.CerradoEn == null)
            .Select(t => t.Local.Nombre)
            .FirstOrDefaultAsync(ct);
        if (abiertoEn is not null)
        {
            throw new ConflictoException($"Ya tienes un turno abierto en {abiertoEn}: ciérralo antes de abrir otro.");
        }

        var turno = TurnoCaja.Abrir(localId, actual.Id, request.MontoInicial!.Value);
        db.TurnosCaja.Add(turno);
        await db.SaveChangesAsync(ct);
        return await DetalleAsync(db.TurnosCaja.Where(t => t.Id == turno.Id), ct);
    }

    /// <summary>CU-46: el turno abierto del cajero, con lo cobrado y el efectivo esperado hasta ahora.</summary>
    public async Task<TurnoDto> ObtenerActualAsync(CancellationToken ct) =>
        await DetalleAsync(DelCajero(), ct);

    /// <summary>
    /// CU-30 y RN-44: esperado = inicial + efectivo del turno, sumado en la BD. Si mientras tanto se guarda un cobro en
    /// este turno, el xmin cambió y este cierre responde 409 (RN-86): nunca se cierra con un esperado que omite un pago.
    /// </summary>
    public async Task<TurnoDto> CerrarAsync(CerrarTurnoRequest request, CancellationToken ct)
    {
        var turno = await DelCajero().FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Turno de caja abierto del usuario", actual.Id);

        var efectivo = await db.Pagos
            .Where(p => p.TurnoCajaId == turno.Id && p.Metodo == MetodoPago.Efectivo && p.AnuladoEn == null) // RN-125
            .SumAsync(p => p.Monto, ct);
        turno.Cerrar(request.MontoDeclarado!.Value, turno.MontoInicial + efectivo, reloj.GetUtcNow().UtcDateTime, request.Observaciones);

        await db.SaveChangesAsync(ct);
        return await DetalleAsync(db.TurnosCaja.Where(t => t.Id == turno.Id), ct);
    }

    /// <summary>CU-31: los turnos del local, del más reciente al más antiguo. Filtra, cuenta y pagina en la BD.</summary>
    public async Task<ResultadoPaginado<TurnoResumenDto>> ListarAsync(ListarTurnosQuery query, CancellationToken ct)
    {
        var turnos = DelLocal();

        if (query.Fecha is { } fecha)
        {
            var desde = HoraLocal.InicioDelDiaUtc(fecha);
            var hasta = HoraLocal.InicioDelDiaUtc(fecha.AddDays(1));
            turnos = turnos.Where(t => t.CreadoEn >= desde && t.CreadoEn < hasta);
        }

        if (query.CajeroId is { } cajeroId)
        {
            turnos = turnos.Where(t => t.CajeroId == cajeroId);
        }

        if (query.Abiertos is { } abiertos)
        {
            turnos = abiertos ? turnos.Where(t => t.CerradoEn == null) : turnos.Where(t => t.CerradoEn != null);
        }

        return await Resumir(turnos.OrderByDescending(t => t.CreadoEn)).PaginarAsync(query, ct);
    }

    /// <summary>CU-31: quienes han abierto caja en el local, aunque ya no trabajen en él (sus cierres siguen ahí).</summary>
    public async Task<IReadOnlyList<CajeroDto>> CajerosAsync(CancellationToken ct)
    {
        var cajeros = DelLocal().Select(t => t.CajeroId);
        return await db.Usuarios.AsNoTracking()
            .Where(u => cajeros.Contains(u.Id))
            .OrderBy(u => u.Nombre).ThenBy(u => u.Id)
            .Select(u => new CajeroDto(u.Id, u.Nombre))
            .ToListAsync(ct);
    }

    /// <summary>CU-31: un turno del local con lo cobrado por método. Otro local: 404.</summary>
    public async Task<TurnoDto> ObtenerAsync(Guid id, CancellationToken ct) =>
        await DetalleAsync(DelLocal().Where(t => t.Id == id), ct);

    // ---------- Consultas ----------

    /// <summary>El turno abierto del usuario actual (con tracking: para cerrarlo).</summary>
    private IQueryable<TurnoCaja> DelCajero() =>
        db.TurnosCaja.Where(t => t.CajeroId == actual.Id && t.CerradoEn == null);

    /// <summary>RN-23: los cierres de otro local no existen para esta sesión.</summary>
    private IQueryable<TurnoCaja> DelLocal()
    {
        var localId = actual.LocalId ?? throw new AccesoDenegadoException("Elige un local para ver sus cierres de caja.");
        return db.TurnosCaja.Where(t => t.LocalId == localId);
    }

    private async Task<TurnoDto> DetalleAsync(IQueryable<TurnoCaja> turno, CancellationToken ct)
    {
        var resumen = await Resumir(turno).FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Turno de caja", actual.Id);

        var totales = await db.Pagos.AsNoTracking()
            .Where(p => p.TurnoCajaId == resumen.Id && p.AnuladoEn == null) // RN-125: el anulado no se cobró
            .GroupBy(p => p.Metodo)
            .OrderBy(g => g.Key)
            .Select(g => new TotalPorMetodoDto(g.Key, g.Count(), g.Sum(p => p.Monto)))
            .ToListAsync(ct);

        // CU-64 y RN-132: los ajustes NO cambian el esperado ni los totales de arriba; se informan aparte.
        var ajustes = await ProyectarAjustes(db.AjustesCaja.Where(a => a.TurnoCajaId == resumen.Id)).ToListAsync(ct);
        var posteriores = await ProyectarAjustes(
                from a in db.AjustesCaja
                join p in db.Pagos on a.PagoId equals p.Id
                where p.TurnoCajaId == resumen.Id
                select a)
            .ToListAsync(ct);

        return TurnoDto.Desde(resumen, totales, ajustes, posteriores);
    }

    private IQueryable<AjusteDto> ProyectarAjustes(IQueryable<AjusteCaja> ajustes) =>
        ajustes.AsNoTracking().OrderBy(a => a.CreadoEn).Select(a => new AjusteDto(
            a.Id, a.PagoId, a.TurnoCajaId, a.MetodoOrigen, a.MetodoDestino, a.Monto, a.Motivo, a.RegistradoPorId,
            db.Usuarios.Where(u => u.Id == a.RegistradoPorId).Select(u => u.Nombre).First(), a.CreadoEn));

    /// <summary>RN-44: abierto, el esperado se calcula ahora; cerrado, es el snapshot que se guardó al cerrar.</summary>
    private IQueryable<TurnoResumenDto> Resumir(IQueryable<TurnoCaja> turnos) =>
        turnos.AsNoTracking().Select(t => new TurnoResumenDto(
            t.Id,
            t.CajeroId,
            t.Cajero.Nombre,
            t.MontoInicial,
            t.CreadoEn,
            t.CerradoEn,
            t.CerradoEn == null,
            db.Pagos.Where(p => p.TurnoCajaId == t.Id && p.AnuladoEn == null).Sum(p => p.Monto),
            t.CerradoEn != null
                ? t.MontoEsperado ?? 0
                : t.MontoInicial + db.Pagos.Where(p => p.TurnoCajaId == t.Id && p.Metodo == MetodoPago.Efectivo && p.AnuladoEn == null).Sum(p => p.Monto),
            t.MontoDeclarado,
            t.Diferencia,
            t.Observaciones));
}