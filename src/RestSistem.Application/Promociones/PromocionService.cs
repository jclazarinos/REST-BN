using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Models;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Promociones;

public interface IPromocionService
{
    Task<ResultadoPaginado<PromocionDto>> ListarAsync(ListarPromocionesQuery query, CancellationToken ct);
    Task<PromocionDto> ObtenerAsync(Guid id, CancellationToken ct);
    Task<PromocionDto> CrearAsync(GuardarPromocionRequest request, CancellationToken ct);
    Task<PromocionDto> ActualizarAsync(Guid id, ActualizarPromocionRequest request, CancellationToken ct);
    Task EliminarAsync(Guid id, CancellationToken ct);
}

/// <summary>
/// CU-40: el catálogo global de promociones de los dueños. Las reglas de la promoción (RN-103) las aplica la entidad;
/// aquí, lo que necesita la BD: que las sedes existan y que una promoción usada no se borre (RN-107).
/// Editarla no cambia los pedidos que ya la tienen: guardan su copia (RN-105).
/// </summary>
internal sealed class PromocionService(IAppDbContext db, TimeProvider reloj) : IPromocionService
{
    public async Task<ResultadoPaginado<PromocionDto>> ListarAsync(ListarPromocionesQuery query, CancellationToken ct)
    {
        var q = db.Promociones.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Buscar))
        {
            var texto = query.Buscar.Trim().ToLower();
            q = q.Where(p => p.Nombre.ToLower().Contains(texto));
        }

        if (query.LocalId is { } localId)
        {
            q = q.Where(p => p.Locales.Any(l => l.LocalId == localId));
        }

        if (query.Activa is { } activa)
        {
            q = q.Where(p => p.Activa == activa);
        }

        if (query.VigentesHoy)
        {
            var hoy = reloj.HoyEnLima();
            q = q.Where(p => p.Activa && p.VigenteDesde <= hoy && (p.VigenteHasta == null || p.VigenteHasta >= hoy));
        }

        if (query.Situacion is { } situacion)
        {
            // RN-141, la misma regla que Promocion.Situacion, traducida a SQL.
            var hoy = reloj.HoyEnLima();
            q = situacion switch
            {
                SituacionPromocion.Inactiva => q.Where(p => !p.Activa),
                SituacionPromocion.Vencida => q.Where(p => p.Activa && p.VigenteHasta < hoy),
                SituacionPromocion.Programada => q.Where(p => p.Activa && p.VigenteDesde > hoy),
                _ => q.Where(p => p.Activa && p.VigenteDesde <= hoy && (p.VigenteHasta == null || p.VigenteHasta >= hoy)),
            };
        }

        return await Proyectar(q.OrderByDescending(p => p.VigenteDesde).ThenBy(p => p.Nombre).ThenBy(p => p.Id))
            .PaginarAsync(query, ct);
    }

    public async Task<PromocionDto> ObtenerAsync(Guid id, CancellationToken ct) =>
        await Proyectar(db.Promociones.Where(p => p.Id == id)).FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Promoción", id);

    public async Task<PromocionDto> CrearAsync(GuardarPromocionRequest request, CancellationToken ct)
    {
        await ValidarLocalesAsync(request.Locales!, ct);

        var promocion = Promocion.Crear(request.Datos(), request.Locales!);
        db.Promociones.Add(promocion);
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(promocion.Id, ct);
    }

    public async Task<PromocionDto> ActualizarAsync(Guid id, ActualizarPromocionRequest request, CancellationToken ct)
    {
        var leida = await db.Promociones.Include(p => p.Locales)
            .Where(p => p.Id == id)
            .Select(p => new { Promocion = p, Version = EF.Property<uint>(p, PropiedadVersion) })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Promoción", id);

        // RN-150: la versión viajó hasta la pantalla y volvió. Si alguien guarda después de esta lectura, lo ataja el
        // UPDATE con "AND xmin = @leido" (también 409).
        if (leida.Version != request.Version)
        {
            throw new ConflictoException(
                "Otra persona modificó esta promoción después de que la abriste. Vuelve a cargarla e intenta de nuevo.");
        }

        var promocion = leida.Promocion;
        await ValidarLocalesAsync(request.Locales!, ct);

        promocion.Actualizar(request.Datos(), request.Locales!);
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(promocion.Id, ct);
    }

    /// <summary>RN-107: una promoción que algún pedido usó es historia: se desactiva, no se borra.</summary>
    public async Task EliminarAsync(Guid id, CancellationToken ct)
    {
        var promocion = await CargarAsync(id, ct);
        if (await db.Pedidos.AnyAsync(p => p.PromocionId == id, ct))
        {
            throw new ConflictoException("La promoción ya se usó en pedidos: desactívala en lugar de borrarla.");
        }

        db.Promociones.Remove(promocion);
        await db.SaveChangesAsync(ct);
    }

    private async Task<Promocion> CargarAsync(Guid id, CancellationToken ct) =>
        await db.Promociones.Include(p => p.Locales).FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new NoEncontradoException("Promoción", id);

    private async Task ValidarLocalesAsync(IReadOnlyList<Guid> locales, CancellationToken ct)
    {
        var ids = locales.Distinct().ToList();
        var existentes = await db.Locales.Where(l => ids.Contains(l.Id)).Select(l => l.Id).ToListAsync(ct);
        var faltante = ids.Except(existentes).FirstOrDefault();
        if (faltante != Guid.Empty)
        {
            throw new NoEncontradoException("Local", faltante);
        }
    }

    /// <summary>La versión (xmin) es una propiedad sombra: el dominio no sabe de persistencia. La configura PromocionConfiguration.</summary>
    private const string PropiedadVersion = "Version";

    private IQueryable<PromocionDto> Proyectar(IQueryable<Promocion> promociones)
    {
        var hoy = reloj.HoyEnLima();
        return promociones.AsNoTracking().Select(p => new PromocionDto(
            p.Id,
            p.Nombre,
            p.Descripcion,
            p.TipoDescuento,
            p.Valor,
            p.VigenteDesde,
            p.VigenteHasta,
            p.DirigidaA,
            p.Activa,
            Promocion.Situacion(p.Activa, p.VigenteDesde, p.VigenteHasta, hoy),
            db.Pedidos.Any(x => x.PromocionId == p.Id),
            p.Locales.OrderBy(l => l.Local.Nombre).Select(l => new SedePromocionDto(l.LocalId, l.Local.Nombre)).ToList(),
            p.CreadoEn,
            EF.Property<uint>(p, PropiedadVersion)));
    }
}
