using RestSistem.Domain.Entities;

namespace RestSistem.Application.Common.Interfaces;

/// <summary>
/// Lado de LECTURA de CQRS (RN-114): lo que usan los handlers de las queries. Cada propiedad ya viene con AsNoTracking
/// y la interfaz no tiene SaveChangesAsync, así una query no puede cambiar nada aunque quiera. Los commands escriben
/// con IAppDbContext.
/// Crece con la migración: se agrega una entidad cuando el primer handler de un módulo la necesita para leer.
/// </summary>
public interface ILecturaDb
{
    IQueryable<Categoria> Categorias { get; }
}
