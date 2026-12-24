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
    Task<ProductoDetalleDto> PublicarAsync(Guid id, Guid localId, PublicarProductoRequest request, CancellationToken ct);
    Task RetirarAsync(Guid id, Guid localId, CancellationToken ct);
    Task<CartaCompletadaDto> CompletarCartaAsync(Guid localId, CompletarCartaRequest request, CancellationToken ct);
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

    /// <summary>CU-12: crea o reemplaza la oferta del producto en una sede.</summary>
    public async Task<ProductoDetalleDto> PublicarAsync(Guid id, Guid localId, PublicarProductoRequest request, CancellationToken ct)
    {
        var producto = await db.Productos.AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new { p.Nombre, p.PrecioBase, p.Activo })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Producto", id);
        var local = await db.Locales.AsNoTracking()
            .Where(l => l.Id == localId)
            .Select(l => new { l.Nombre, l.Activo })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Local", localId);

        // RN-60: no se ofrece algo retirado, ni en una sede cerrada.
        if (!producto.Activo)
        {
            throw new ReglaNegocioException($"El producto '{producto.Nombre}' está inactivo: actívalo antes de publicarlo.");
        }

        if (!local.Activo)
        {
            throw new ReglaNegocioException($"El local '{local.Nombre}' está inactivo.");
        }

        // RN-59: sin precio propio, la sede toma el precio base. PUT reemplaza: vale igual al crear y al actualizar.
        var precio = request.Precio ?? producto.PrecioBase;

        var oferta = await db.ProductoLocales.FirstOrDefaultAsync(pl => pl.ProductoId == id && pl.LocalId == localId, ct);
        if (oferta is null)
        {
            db.ProductoLocales.Add(new ProductoLocal { ProductoId = id, LocalId = localId, Precio = precio, Visible = request.Visible });
        }
        else
        {
            // AgotadoEl no se toca: "agotado hoy" es decisión del local (carta.disponibilidad), no de los dueños.
            oferta.Precio = precio;
            oferta.Visible = request.Visible;
        }

        await db.SaveChangesAsync(ct);
        return await ObtenerAsync(id, ct);
    }

    /// <summary>CU-12: el producto deja de existir en esa sede (RN-20). El catálogo maestro no cambia.</summary>
    public async Task RetirarAsync(Guid id, Guid localId, CancellationToken ct)
    {
        var oferta = await db.ProductoLocales.FirstOrDefaultAsync(pl => pl.ProductoId == id && pl.LocalId == localId, ct)
            ?? throw new NoEncontradoException("Producto en el local", localId);

        db.ProductoLocales.Remove(oferta);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// CU-65 y RN-137: publica en la sede, al precio base, lo activo que le falta. Solo agrega: lo ya publicado conserva su
    /// precio, su visibilidad y su agotado. Un único SaveChanges: o se publica todo o nada (si otro publica uno a la vez, 409).
    /// </summary>
    public async Task<CartaCompletadaDto> CompletarCartaAsync(Guid localId, CompletarCartaRequest request, CancellationToken ct)
    {
        var local = await db.Locales.AsNoTracking()
            .Where(l => l.Id == localId)
            .Select(l => new { l.Nombre, l.Activo })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Local", localId);
        if (!local.Activo)
        {
            throw new ReglaNegocioException($"El local '{local.Nombre}' está inactivo.");
        }

        var productos = db.Productos.AsNoTracking().Where(p => p.Activo && p.Categoria.Activa);
        if (request.CategoriaId is { } categoriaId)
        {
            await ExigirCategoriaActivaAsync(categoriaId, ct);
            productos = productos.Where(p => p.CategoriaId == categoriaId);
        }

        var faltantes = await productos
            .Where(p => !p.Locales.Any(pl => pl.LocalId == localId))
            .Select(p => new { p.Id, p.PrecioBase })
            .ToListAsync(ct);

        db.ProductoLocales.AddRange(faltantes.Select(p =>
            new ProductoLocal { ProductoId = p.Id, LocalId = localId, Precio = p.PrecioBase, Visible = true }));
        await db.SaveChangesAsync(ct);
        return new CartaCompletadaDto(faltantes.Count);
    }

    private async Task ExigirCategoriaActivaAsync(Guid categoriaId, CancellationToken ct)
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

    private async Task AplicarAsync(Producto producto, GuardarProductoRequest request, bool esNuevo, CancellationToken ct)
    {
        var categoriaId = request.CategoriaId!.Value; // [Required] ya garantizó que viene

        // RN-58: se exige categoría activa al crear o al MOVER el producto, no en cada edición:
        // si una categoría se desactiva, sus productos tienen que poder seguir cambiando de precio.
        if (esNuevo || categoriaId != producto.CategoriaId)
        {
            await ExigirCategoriaActivaAsync(categoriaId, ct);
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
