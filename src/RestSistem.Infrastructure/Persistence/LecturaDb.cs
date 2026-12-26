using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Interfaces;
using RestSistem.Domain.Entities;

namespace RestSistem.Infrastructure.Persistence;

/// <summary>
/// RN-114: el mismo AppDbContext de la petición (Scoped), visto solo para leer. No hace falta un segundo contexto ni otra
/// conexión: AsNoTracking en cada propiedad basta para que nada leído aquí termine en un SaveChanges.
/// </summary>
internal sealed class LecturaDb(AppDbContext db) : ILecturaDb
{
    public IQueryable<Categoria> Categorias => db.Categorias.AsNoTracking();

    public IQueryable<Empresa> Empresas => db.Empresas.AsNoTracking();

    public IQueryable<Insumo> Insumos => db.Insumos.AsNoTracking();

    public IQueryable<Mesa> Mesas => db.Mesas.AsNoTracking();

    public IQueryable<MovimientoInventario> MovimientosInventario => db.MovimientosInventario.AsNoTracking();

    public IQueryable<Pedido> Pedidos => db.Pedidos.AsNoTracking();

    public IQueryable<Producto> Productos => db.Productos.AsNoTracking();

    public IQueryable<RecetaItem> RecetaItems => db.RecetaItems.AsNoTracking();
}
