using System.ComponentModel.DataAnnotations;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Tiempo;

namespace RestSistem.Application.Carta;

/// <summary>Un plato de la carta de una sede, con el precio de ESA sede.</summary>
public sealed record ItemCartaDto(Guid ProductoId, string Nombre, string? Descripcion, decimal Precio, bool Agotado, bool RequiereCocina);

public sealed record CategoriaCartaDto(Guid Id, string Nombre, int Orden, IReadOnlyList<ItemCartaDto> Productos);

/// <summary>Carta del local de la sesión. Fecha = el "hoy" (Lima) con el que se calculó qué está agotado.</summary>
public sealed record CartaDto(Guid LocalId, DateOnly Fecha, IReadOnlyList<CategoriaCartaDto> Categorias);

/// <summary>
/// "Agotado hoy" en la sede de la sesión (CU-13). Es bool? + [Required] a propósito: con bool, un cuerpo vacío
/// llegaría como false y repondría el plato sin que nadie lo pidiera.
/// </summary>
public sealed record CambiarDisponibilidadRequest
{
    [Required]
    public required bool? Agotado { get; init; }
}

public interface ICartaService
{
    Task<CartaDto> ObtenerAsync(CancellationToken ct);
    Task<ItemCartaDto> CambiarDisponibilidadAsync(Guid productoId, CambiarDisponibilidadRequest request, CancellationToken ct);
}

/// <summary>
/// La carta tal como la ve el personal de una sede (CU-14). La arma una sola consulta que parte de
/// producto_locales del local de la sesión: lo que no tiene fila allí no existe en esa sede (RN-20).
/// </summary>
internal sealed class CartaService(IAppDbContext db, IUsuarioActual actual, TimeProvider reloj) : ICartaService
{
    public async Task<CartaDto> ObtenerAsync(CancellationToken ct)
    {
        var localId = actual.LocalId
            ?? throw new AccesoDenegadoException("Elige un local para ver su carta.");
        var hoy = reloj.HoyEnLima();

        var filas = await db.ProductoLocales.AsNoTracking()
            // RN-62 (y RN-22): solo lo visible en la sede, de productos y categorías activos.
            .Where(pl => pl.LocalId == localId && pl.Visible && pl.Producto.Activo && pl.Producto.Categoria.Activa)
            .Select(pl => new
            {
                pl.Producto.CategoriaId,
                Categoria = pl.Producto.Categoria.Nombre,
                pl.Producto.Categoria.Orden,
                pl.ProductoId,
                pl.Producto.Nombre,
                pl.Producto.Descripcion,
                pl.Precio,
                // RN-63: misma regla que ProductoLocal.EstaAgotado(hoy), traducida a SQL para no traer la fecha y comparar en memoria.
                Agotado = pl.AgotadoEl == hoy,
                pl.Producto.RequiereCocina,
            })
            .OrderBy(f => f.Orden).ThenBy(f => f.Categoria).ThenBy(f => f.Nombre)
            .ToListAsync(ct);

        // Agrupar en memoria es barato: la lista ya viene filtrada y ordenada desde la BD. GroupBy conserva el orden.
        var categorias = filas
            .GroupBy(f => (f.CategoriaId, f.Categoria, f.Orden))
            .Select(g => new CategoriaCartaDto(g.Key.CategoriaId, g.Key.Categoria, g.Key.Orden,
                g.Select(f => new ItemCartaDto(f.ProductoId, f.Nombre, f.Descripcion, f.Precio, f.Agotado, f.RequiereCocina)).ToList()))
            .ToList();

        return new CartaDto(localId, hoy, categorias);
    }

    /// <summary>
    /// CU-13: marca o repone "agotado hoy" en la sede de la sesión. Solo toca agotado_el: precio y visibilidad
    /// son de los dueños (RN-21). El agotado vale solo hoy en Lima; mañana vuelve solo (RN-63).
    /// </summary>
    public async Task<ItemCartaDto> CambiarDisponibilidadAsync(Guid productoId, CambiarDisponibilidadRequest request, CancellationToken ct)
    {
        var localId = actual.LocalId
            ?? throw new AccesoDenegadoException("Elige un local para cambiar su carta.");

        // RN-61: solo en el local de la sesión. Si el producto no está publicado allí, para esta sede no existe.
        var oferta = await db.ProductoLocales
            .Include(pl => pl.Producto)
            .FirstOrDefaultAsync(pl => pl.ProductoId == productoId && pl.LocalId == localId, ct)
            ?? throw new NoEncontradoException("Producto en tu local", productoId);

        var hoy = reloj.HoyEnLima();
        if (request.Agotado!.Value)
        {
            oferta.MarcarAgotado(hoy);
        }
        else
        {
            oferta.Reponer();
        }

        await db.SaveChangesAsync(ct);
        var p = oferta.Producto;
        return new ItemCartaDto(p.Id, p.Nombre, p.Descripcion, oferta.Precio, oferta.EstaAgotado(hoy), p.RequiereCocina);
    }
}
