namespace RestSistem.Domain.Entities;

/// <summary>
/// Último número de pedido emitido en un local un día dado (RN-70). Clave (LocalId, Fecha).
/// No se usa como entidad normal: el número se toma con un upsert atómico en SQL
/// (INSERT … ON CONFLICT DO UPDATE … RETURNING) para que dos meseros a la vez nunca reciban el mismo.
/// </summary>
public class ContadorPedido
{
    public Guid LocalId { get; set; }

    /// <summary>Fecha de Lima, no UTC: a las 8 p. m. en Lima ya es "mañana" en UTC.</summary>
    public DateOnly Fecha { get; set; }

    public int Ultimo { get; set; }
}
