using Mediator;

using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Inventario.Comandos;

/// <summary>CU-70: crea un insumo (sin id) o edita su ficha (con id y versión).</summary>
public sealed record CrearInsumoCommand(GuardarInsumoRequest Datos) : ICommand<InsumoDto>;

public sealed record ActualizarInsumoCommand(Guid Id, ActualizarInsumoRequest Datos) : ICommand<InsumoDto>;

internal sealed class GuardarInsumoHandler(IAppDbContext db, ILecturaDb lectura, IUsuarioActual actual)
    : ICommandHandler<CrearInsumoCommand, InsumoDto>, ICommandHandler<ActualizarInsumoCommand, InsumoDto>
{
    public async ValueTask<InsumoDto> Handle(CrearInsumoCommand command, CancellationToken ct)
    {
        var localId = actual.LocalDeLaSesion();
        var insumo = new Insumo { Nombre = "" };
        db.Insumos.Add(insumo);
        return await GuardarAsync(insumo, command.Datos, localId, ct);
    }

    public async ValueTask<InsumoDto> Handle(ActualizarInsumoCommand command, CancellationToken ct)
    {
        var localId = actual.LocalDeLaSesion();
        var leido = await db.Insumos.Where(i => i.Id == command.Id)
            .Select(i => new { Insumo = i, Version = EF.Property<uint>(i, InventarioLectura.PropiedadVersion) })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Insumo", command.Id);
        if (leido.Version != command.Datos.Version)
        {
            throw new ConflictoException(
                "Otra persona modificó este insumo después de que lo abriste. Vuelve a cargarlo e intenta de nuevo.");
        }

        // Pasar de gramos a unidades dejaría sin sentido las recetas, el stock y los movimientos ya guardados.
        if (leido.Insumo.Unidad != command.Datos.Unidad
            && (await db.RecetaItems.AnyAsync(r => r.InsumoId == command.Id, ct)
                || await db.MovimientosInventario.AnyAsync(m => m.InsumoId == command.Id, ct)))
        {
            throw new ReglaNegocioException("La unidad no se puede cambiar: el insumo ya tiene recetas o movimientos. Crea otro insumo.");
        }

        return await GuardarAsync(leido.Insumo, command.Datos, localId, ct);
    }

    private async Task<InsumoDto> GuardarAsync(Insumo insumo, GuardarInsumoRequest datos, Guid localId, CancellationToken ct)
    {
        var nombre = datos.Nombre.Trim();
        var enMinusculas = nombre.ToLower();
        if (await db.Insumos.AnyAsync(i => i.Id != insumo.Id && i.Nombre.ToLower() == enMinusculas, ct))
        {
            throw new ConflictoException($"Ya existe un insumo llamado '{nombre}'.");
        }

        insumo.Nombre = nombre;
        insumo.Unidad = datos.Unidad!.Value;
        insumo.Activo = datos.Activo;
        await db.SaveChangesAsync(ct); // RN-115
        return await InventarioLectura.InsumoAsync(lectura, insumo.Id, localId, ct);
    }
}
