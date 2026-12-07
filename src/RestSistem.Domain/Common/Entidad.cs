namespace RestSistem.Domain.Common;

/// <summary>
/// Fechas de auditoría que el DbContext llena solo. La implementan <see cref="Entidad"/>
/// y las tablas puente con clave compuesta (que no tienen Id propio).
/// </summary>
public interface IAuditable
{
    /// <summary>UTC. Se asigna automáticamente al insertar.</summary>
    DateTime CreadoEn { get; set; }

    /// <summary>UTC. Se asigna automáticamente al modificar.</summary>
    DateTime? ActualizadoEn { get; set; }
}

/// <summary>
/// Base de todas las entidades con Id propio. Id tipo Guid v7 (ordenable por tiempo,
/// buen rendimiento en índices) y fechas de auditoría que llena el DbContext.
/// </summary>
public abstract class Entidad : IAuditable
{
    public Guid Id { get; protected set; } = Guid.CreateVersion7();

    public DateTime CreadoEn { get; set; }

    public DateTime? ActualizadoEn { get; set; }
}