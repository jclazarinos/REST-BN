using Mediator;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Inventario.Comandos;

/// <summary>CU-72: reemplaza la receta completa. La versión es la del producto (AppDbContext la mueve al cambiar la receta).</summary>
public sealed record GuardarRecetaCommand(Guid ProductoId, GuardarRecetaRequest Datos) : ICommand<RecetaDto>;

internal sealed class GuardarRecetaHandler(IAppDbContext db, ILecturaDb lectura) : ICommandHandler<GuardarRecetaCommand, RecetaDto>
{
    public async ValueTask<RecetaDto> Handle(GuardarRecetaCommand command, CancellationToken ct)
    {
        var leido = await db.Productos.Where(p => p.Id == command.ProductoId)
            .Select(p => new { Producto = p, Version = EF.Property<uint>(p, InventarioLectura.PropiedadVersion) })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Producto", command.ProductoId);
        if (leido.Version != command.Datos.Version)
        {
            throw new ConflictoException(
                "Otra persona modificó este producto después de que lo abriste. Vuelve a cargarlo e intenta de nuevo.");
        }

        var nuevos = command.Datos.Items.ToDictionary(i => i.InsumoId!.Value, i => i.Cantidad!.Value);
        var actuales = await db.RecetaItems.Where(r => r.ProductoId == command.ProductoId).ToListAsync(ct);

        // Un insumo que se desactivó después puede seguir en la receta; lo que no se puede es agregarlo.
        await InventarioLectura.ExigirInsumosAsync(lectura, nuevos.Keys, activos: false, ct);
        await InventarioLectura.ExigirInsumosAsync(
            lectura, [.. nuevos.Keys.Except(actuales.Select(a => a.InsumoId))], activos: true, ct);

        foreach (var item in actuales)
        {
            if (nuevos.Remove(item.InsumoId, out var cantidad))
            {
                item.Cantidad = cantidad;
            }
            else
            {
                db.RecetaItems.Remove(item);
            }
        }

        db.RecetaItems.AddRange(nuevos.Select(n => new RecetaItem
        {
            ProductoId = command.ProductoId,
            InsumoId = n.Key,
            Cantidad = n.Value,
        }));
        await db.SaveChangesAsync(ct);
        return await InventarioLectura.RecetaAsync(lectura, command.ProductoId, ct);
    }
}
