using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Comprobantes;

public interface ISerieService
{
    Task<IReadOnlyList<SerieDto>> ListarAsync(Guid localId, CancellationToken ct);
    Task<SerieDto> CrearAsync(Guid localId, CrearSerieRequest request, CancellationToken ct);
}

/// <summary>
/// CU-48: las series de un local las configuran los dueños (locales.gestionar), porque se registran ante SUNAT por
/// establecimiento. Sin edición ni borrado: una serie con comprobantes es historia fiscal.
/// </summary>
internal sealed class SerieService(IAppDbContext db) : ISerieService
{
    public async Task<IReadOnlyList<SerieDto>> ListarAsync(Guid localId, CancellationToken ct)
    {
        await ExigirLocalAsync(localId, ct);
        return await db.SeriesComprobante.AsNoTracking()
            .Where(s => s.LocalId == localId)
            .OrderBy(s => s.Tipo).ThenBy(s => s.Serie)
            .Select(s => new SerieDto(s.Id, s.Tipo, s.Serie, s.UltimoCorrelativo))
            .ToListAsync(ct);
    }

    /// <summary>RN-89: una serie por local y tipo; la serie no se repite en la empresa (409, también si chocan dos a la vez).</summary>
    public async Task<SerieDto> CrearAsync(Guid localId, CrearSerieRequest request, CancellationToken ct)
    {
        await ExigirLocalAsync(localId, ct);
        var serie = SerieComprobante.Crear(localId, request.Tipo!.Value, request.Serie, request.UltimoCorrelativo);

        if (await db.SeriesComprobante.AnyAsync(s => s.Serie == serie.Serie, ct))
        {
            throw new ConflictoException($"La serie {serie.Serie} ya está registrada.");
        }

        if (await db.SeriesComprobante.AnyAsync(s => s.LocalId == localId && s.Tipo == serie.Tipo, ct))
        {
            throw new ConflictoException($"El local ya tiene una serie de {serie.Tipo}.");
        }

        db.SeriesComprobante.Add(serie);
        await db.SaveChangesAsync(ct);
        return SerieDto.Desde(serie);
    }

    private async Task ExigirLocalAsync(Guid localId, CancellationToken ct)
    {
        if (!await db.Locales.AnyAsync(l => l.Id == localId, ct))
        {
            throw new NoEncontradoException("Local", localId);
        }
    }
}
