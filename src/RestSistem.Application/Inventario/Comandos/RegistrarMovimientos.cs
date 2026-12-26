using Mediator;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Application.Inventario.Comandos;

/// <summary>CU-73: una compra con una o varias líneas; entra completa o no entra.</summary>
public sealed record RegistrarCompraCommand(RegistrarCompraRequest Datos) : ICommand<IReadOnlyList<MovimientoInventarioDto>>;

/// <summary>CU-74.</summary>
public sealed record RegistrarMermaCommand(RegistrarMermaRequest Datos) : ICommand<IReadOnlyList<MovimientoInventarioDto>>;

/// <summary>CU-75: el stock pasa a ser lo contado. Devuelve solo los ajustes: lo que coincidía no aparece.</summary>
public sealed record RegistrarConteoCommand(RegistrarConteoRequest Datos) : ICommand<IReadOnlyList<MovimientoInventarioDto>>;

/// <summary>Los cambios manuales de stock comparten el mismo recorrido: existe el insumo, se bloquea, cambia y se registra.</summary>
internal sealed class RegistrarMovimientosHandler(IAlmacenDeExistencias almacen, ILecturaDb lectura, IUsuarioActual actual)
    : ICommandHandler<RegistrarCompraCommand, IReadOnlyList<MovimientoInventarioDto>>,
        ICommandHandler<RegistrarMermaCommand, IReadOnlyList<MovimientoInventarioDto>>,
        ICommandHandler<RegistrarConteoCommand, IReadOnlyList<MovimientoInventarioDto>>
{
    public async ValueTask<IReadOnlyList<MovimientoInventarioDto>> Handle(RegistrarCompraCommand command, CancellationToken ct)
    {
        var localId = actual.LocalDeLaSesion();
        var datos = command.Datos;
        var ids = datos.Lineas.Select(l => l.InsumoId!.Value).ToList();
        await InventarioLectura.ExigirInsumosAsync(lectura, ids, activos: true, ct);

        var movimientos = await almacen.CambiarAsync(localId, ids, existencias => datos.Lineas.Select(l =>
            existencias[l.InsumoId!.Value].Comprar(l.Cantidad!.Value, l.CostoTotal!.Value, datos.Motivo, actual.Id)), ct);
        return await InventarioLectura.MovimientosAsync(lectura, movimientos, ct);
    }

    public async ValueTask<IReadOnlyList<MovimientoInventarioDto>> Handle(RegistrarMermaCommand command, CancellationToken ct)
    {
        var localId = actual.LocalDeLaSesion();
        var datos = command.Datos;
        var id = datos.InsumoId!.Value;
        await InventarioLectura.ExigirInsumosAsync(lectura, [id], activos: false, ct);

        var movimientos = await almacen.CambiarAsync(localId, [id], existencias =>
            [existencias[id].Mermar(datos.Cantidad!.Value, datos.Motivo, actual.Id)], ct);
        return await InventarioLectura.MovimientosAsync(lectura, movimientos, ct);
    }

    public async ValueTask<IReadOnlyList<MovimientoInventarioDto>> Handle(RegistrarConteoCommand command, CancellationToken ct)
    {
        var localId = actual.LocalDeLaSesion();
        var datos = command.Datos;
        var ids = datos.Lineas.Select(l => l.InsumoId!.Value).ToList();
        await InventarioLectura.ExigirInsumosAsync(lectura, ids, activos: false, ct);

        var movimientos = await almacen.CambiarAsync(localId, ids, existencias =>
        {
            // RN-159: con la fila ya bloqueada, así nada se vende entre esta comparación y el ajuste.
            if (datos.Lineas.Any(l => existencias[l.InsumoId!.Value].Stock != l.StockVisto))
            {
                throw new ConflictoException(
                    "El stock cambió mientras contabas (una venta o una compra). Vuelve a cargar la lista y revisa lo contado.");
            }

            return datos.Lineas.Select(l => existencias[l.InsumoId!.Value].Contar(l.Contado!.Value, datos.Motivo, actual.Id));
        }, ct);
        return await InventarioLectura.MovimientosAsync(lectura, movimientos, ct);
    }
}
