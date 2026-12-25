using Mediator;

using RestSistem.Application.Common.Interfaces;

namespace RestSistem.Application.Inventario.Comandos;

/// <summary>CU-70: el mínimo y el costo del insumo en la sede de la sesión. No toca el stock (RN-155).</summary>
public sealed record ConfigurarInsumoCommand(Guid Id, ConfigurarInsumoRequest Datos) : ICommand<InsumoDto>;

internal sealed class ConfigurarInsumoHandler(IAlmacenDeExistencias almacen, ILecturaDb lectura, IUsuarioActual actual)
    : ICommandHandler<ConfigurarInsumoCommand, InsumoDto>
{
    public async ValueTask<InsumoDto> Handle(ConfigurarInsumoCommand command, CancellationToken ct)
    {
        var localId = actual.LocalDeLaSesion();
        await InventarioLectura.ExigirInsumosAsync(lectura, [command.Id], activos: false, ct);

        await almacen.CambiarAsync(localId, [command.Id], existencias =>
        {
            existencias[command.Id].Configurar(command.Datos.StockMinimo!.Value, command.Datos.Costo);
            return [];
        }, ct);

        return await InventarioLectura.InsumoAsync(lectura, command.Id, localId, ct);
    }
}
