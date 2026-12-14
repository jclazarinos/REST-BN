using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// Mesa del salón de una sede. Libre u ocupada NO se guarda: se deriva de si tiene un pedido
/// Abierto o PorCobrar (RN-25). Así nunca se desincroniza con los pedidos.
/// </summary>
public class Mesa : Entidad
{
    public const int ZonaMaxLength = 50;

    public Guid LocalId { get; set; }
    public Local Local { get; set; } = null!;

    /// <summary>Único dentro del local (RN-23); otro local puede repetirlo.</summary>
    public int Numero { get; set; }

    public int Capacidad { get; set; }

    /// <summary>"Terraza", "Segundo piso"…</summary>
    public string? Zona { get; set; }

    /// <summary>No hay borrado: una mesa tiene historia (pedidos), así que se desactiva.</summary>
    public bool Activa { get; set; } = true;
}
