using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// Categoría del menú (Entradas, Platos de fondo, Bebidas...).
/// MÓDULO DE REFERENCIA: es el patrón a copiar para nuevos módulos.
/// </summary>
public class Categoria : Entidad
{
    public const int NombreMaxLength = 80;
    public const int DescripcionMaxLength = 300;

    public required string Nombre { get; set; }

    public string? Descripcion { get; set; }

    /// <summary>Posición en la carta (menor = primero).</summary>
    public int Orden { get; set; }

    public bool Activa { get; set; } = true;
}
