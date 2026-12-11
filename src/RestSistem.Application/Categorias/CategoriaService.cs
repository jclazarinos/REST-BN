using Microsoft.EntityFrameworkCore;
using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Models;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Categorias;

public interface ICategoriaService
{
    Task<ResultadoPaginado<CategoriaDto>> ListarAsync(ListarCategoriasQuery query, CancellationToken ct);
    Task<CategoriaDto> ObtenerAsync(Guid id, CancellationToken ct);
    Task<CategoriaDto> CrearAsync(CrearCategoriaRequest request, CancellationToken ct);
    Task<CategoriaDto> ActualizarAsync(Guid id, ActualizarCategoriaRequest request, CancellationToken ct);
    Task EliminarAsync(Guid id, CancellationToken ct);
}

internal sealed class CategoriaService(IAppDbContext db) : ICategoriaService
{
    public async Task<ResultadoPaginado<CategoriaDto>> ListarAsync(ListarCategoriasQuery query, CancellationToken ct)
    {
        // Solo lectura: AsNoTracking. Filtrar y proyectar en BD, no en memoria.
        var q = db.Categorias.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Buscar))
        {
            var texto = query.Buscar.Trim().ToLower();
            q = q.Where(c => c.Nombre.ToLower().Contains(texto));
        }

        if (query.SoloActivas is true)
        {
            q = q.Where(c => c.Activa);
        }

        return await q
            .OrderBy(c => c.Orden).ThenBy(c => c.Nombre)
            .Select(c => new CategoriaDto(c.Id, c.Nombre, c.Descripcion, c.Orden, c.Activa, c.CreadoEn, c.ActualizadoEn))
            .PaginarAsync(query, ct);
    }

    public async Task<CategoriaDto> ObtenerAsync(Guid id, CancellationToken ct)
    {
        var categoria = await db.Categorias.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new NoEncontradoException("Categoría", id);
        return CategoriaDto.Desde(categoria);
    }

    public async Task<CategoriaDto> CrearAsync(CrearCategoriaRequest request, CancellationToken ct)
    {
        var nombre = request.Nombre.Trim();
        await ValidarNombreUnicoAsync(nombre, idExcluido: null, ct);

        var categoria = new Categoria
        {
            Nombre = nombre,
            Descripcion = request.Descripcion?.Trim(),
            Orden = request.Orden,
        };

        db.Categorias.Add(categoria);
        await db.SaveChangesAsync(ct);
        return CategoriaDto.Desde(categoria);
    }

    public async Task<CategoriaDto> ActualizarAsync(Guid id, ActualizarCategoriaRequest request, CancellationToken ct)
    {
        var categoria = await db.Categorias.FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new NoEncontradoException("Categoría", id);

        var nombre = request.Nombre.Trim();
        await ValidarNombreUnicoAsync(nombre, idExcluido: id, ct);

        categoria.Nombre = nombre;
        categoria.Descripcion = request.Descripcion?.Trim();
        categoria.Orden = request.Orden;
        categoria.Activa = request.Activa;

        await db.SaveChangesAsync(ct);
        return CategoriaDto.Desde(categoria);
    }

    public async Task EliminarAsync(Guid id, CancellationToken ct)
    {
        var categoria = await db.Categorias.FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new NoEncontradoException("Categoría", id);

        // RN-57: la FK productos.categoria_id es Restrict. Sin esta verificación, PostgreSQL rechazaría
        // el DELETE y el cliente recibiría un 500 en lugar de un mensaje útil.
        var productos = await db.Productos.CountAsync(p => p.CategoriaId == id, ct);
        if (productos > 0)
        {
            throw new ConflictoException(
                $"La categoría '{categoria.Nombre}' tiene {productos} producto(s). Muévelos a otra categoría o desactívala.");
        }

        db.Categorias.Remove(categoria);
        await db.SaveChangesAsync(ct);
    }

    private async Task ValidarNombreUnicoAsync(string nombre, Guid? idExcluido, CancellationToken ct)
    {
        var nombreLower = nombre.ToLower();
        var existe = await db.Categorias.AnyAsync(
            c => c.Nombre.ToLower() == nombreLower && c.Id != idExcluido, ct);

        if (existe)
        {
            throw new ConflictoException($"Ya existe una categoría llamada '{nombre}'.");
        }
    }
}
