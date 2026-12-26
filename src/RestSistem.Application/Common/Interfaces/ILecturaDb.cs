using RestSistem.Domain.Entities;

namespace RestSistem.Application.Common.Interfaces;

/// <summary>
/// Lado de LECTURA de CQRS (RN-114): lo que usan los handlers de las queries. Cada propiedad ya viene con AsNoTracking
/// y la interfaz no tiene SaveChangesAsync, así una query no puede cambiar nada aunque quiera. Los commands escriben
/// con IAppDbContext o, si el módulo es un agregado, con su repositorio (RN-117); también pueden leer aquí lo que solo
/// necesitan para validar (p. ej. si la mesa está libre).
/// Crece con la migración: se agrega una entidad cuando el primer handler de un módulo la necesita para leer.
/// </summary>
public interface ILecturaDb
{
    IQueryable<Categoria> Categorias { get; }

    IQueryable<Empresa> Empresas { get; }

    IQueryable<Insumo> Insumos { get; }

    IQueryable<Mesa> Mesas { get; }

    IQueryable<MovimientoInventario> MovimientosInventario { get; }

    IQueryable<Pedido> Pedidos { get; }

    IQueryable<Producto> Productos { get; }

    IQueryable<RecetaItem> RecetaItems { get; }
}
