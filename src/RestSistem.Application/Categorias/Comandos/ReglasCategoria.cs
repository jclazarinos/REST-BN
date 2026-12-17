using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Application.Categorias.Comandos;

/// <summary>Reglas de categoría que necesitan la BD y que comparten varios commands.</summary>
internal static class ReglasCategoria
{
    /// <summary>RN-17: nombre único sin importar mayúsculas (409). Al actualizar, la propia categoría no cuenta.</summary>
    internal static async Task ExigirNombreUnicoAsync(IAppDbContext db, string nombre, Guid? idExcluido, CancellationToken ct)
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
