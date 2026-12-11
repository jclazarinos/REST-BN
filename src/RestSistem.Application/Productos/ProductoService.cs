using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Models;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Productos;

public interface IProductoService
{
    Task<ResultadoPaginado<ProductoDto>> ListarAsync(ListarProductosQuery query, CancellationToken ct);
    Task<ProductoDetalleDto> ObtenerAsync(Guid id, CancellationToken ct);
    Task<ProductoDetalleDto> CrearAsync(GuardarProductoRequest request, CancellationToken ct);
    Task<ProductoDetalleDto> ActualizarAsync(Guid id, GuardarProductoRequest request, CancellationToken ct);
}

/// <summary>
/// Catálogo maestro (global) de la carta. No hay borrado: un producto aparece en pedidos y comprobantes,
/// así que se desactiva (RN-22). Qué se ofrece en cada sede se gestiona aparte (CU-12).
/// </summary>
internal sealed class ProductoService(IAppDbContext db) : IProductoService
{
    public async Task<ResultadoPaginado<ProductoDto>> ListarAsync(ListarProductosQuery query, CancellationToken ct)
    {
        var q = db.Productos.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Buscar))
        {
            var texto = query.Buscar.Trim().ToLower();
            q = q.Where(p => p.Nombre.ToLower().Contains(texto));
        }

        if (query.CategoriaId is { } categoriaId)
        {
            q = q.Where(p => p.CategoriaId == categoriaId);
        }

        if (query.SoloActivos is true)
        {
            q = q.Where(p => p.Activo);
        }

        return await q
            .OrderBy(p => p.Nombre)
            .Select(p => new ProductoDto(p.Id, p.CategoriaId, p.Categoria.Nombre, p.Nombre, p.Descripcion, p.PrecioBase,
                p.RequiereCocina, p.Activo, p.Locales.Count, p.CreadoEn, p.ActualizadoEn))
            .PaginarAsync(query, ct);
    }

    public async Task<ProductoDetalleDto> ObtenerAsync(Guid id, CancellationToken ct) =>
        await db.Productos.AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new ProductoDetalleDto(p.Id, p.CategoriaId, p.Categoria.Nombre, p.Nombre, p.Descripcion, p.PrecioBase,
                p.RequiereCocina, p.Activo,
                p.Locales.OrderBy(pl => pl.Local.Nombre)
                    .Select(pl => new ProductoSedeDto(pl.LocalId, pl.Local.Nombre, pl.Precio, pl.Visible))
                    .ToList(),
                p.CreadoEn, p.ActualizadoEn))
            .FirstOrDefaultAsync(ct)
        ?? throw new NoEncontradoException("Producto", id);

    public async Task<ProductoDetalleDto> CrearAsync(GuardarProductoRequest request, CancellationToken ct)
    {
        var producto = new Producto { Nombre = "" };
        await AplicarAsync(producto, request, esNuevo: true, ct);
        db.Productos.Add(producto);
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(producto.Id, ct);
    }

    public async Task<ProductoDetalleDto> ActualizarAsync(Guid id, GuardarProductoRequest request, CancellationToken ct)
    {
        var producto = await db.Productos.FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new NoEncontradoException("Producto", id);
        await AplicarAsync(producto, request, esNuevo: false, ct);
        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(producto.Id, ct);
    }

    private async Task AplicarAsync(Producto producto, GuardarProductoRequest request, bool esNuevo, CancellationToken ct)
    {
        var categoriaId = request.CategoriaId!.Value; // [Required] ya garantizó que viene

        // RN-58: se exige categoría activa al crear o al MOVER el producto, no en cada edición:
        // si una categoría se desactiva, sus productos tienen que poder seguir cambiando de precio.
        if (esNuevo || categoriaId != producto.CategoriaId)
        {
            var categoria = await db.Categorias.AsNoTracking()
                .Where(c => c.Id == categoriaId)
                .Select(c => new { c.Nombre, c.Activa })
                .FirstOrDefaultAsync(ct)
                ?? throw new NoEncontradoException("Categoría", categoriaId);

            if (!categoria.Activa)
            {
                throw new ReglaNegocioException($"La categoría '{categoria.Nombre}' está inactiva: actívala o elige otra.");
            }
        }

        var nombre = request.Nombre.Trim();
        await ValidarNombreUnicoAsync(nombre, esNuevo ? null : producto.Id, ct);

        producto.CategoriaId = categoriaId;
        producto.Nombre = nombre;
        producto.Descripcion = string.IsNullOrWhiteSpace(request.Descripcion) ? null : request.Descripcion.Trim();
        producto.PrecioBase = request.PrecioBase;
        producto.RequiereCocina = request.RequiereCocina;
        producto.Activo = request.Activo;
    }

    /// <summary>RN-18: único sin distinguir mayúsculas ("Lomo saltado" = "LOMO SALTADO").</summary>
    private async Task ValidarNombreUnicoAsync(string nombre, Guid? idExcluido, CancellationToken ct)
    {
        var nombreLower = nombre.ToLower();
        if (await db.Productos.AnyAsync(p => p.Nombre.ToLower() == nombreLower && p.Id != idExcluido, ct))
        {
            throw new ConflictoException($"Ya existe un producto llamado '{nombre}'.");
        }
    }
}
