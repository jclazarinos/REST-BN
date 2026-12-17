using System.ComponentModel.DataAnnotations;

using RestSistem.Domain.Entities;

namespace RestSistem.Application.Mesas;

/// <summary>
/// Una mesa del salón con su estado del momento. Ocupada se deriva (RN-25): es ocupada si tiene un pedido
/// Abierto o PorCobrar, y PedidoActivoId es ese pedido (para abrirlo directo desde el plano del salón).
/// </summary>
public sealed record MesaDto(Guid Id, int Numero, int Capacidad, string? Zona, bool Activa, Guid? PedidoActivoId)
{
    public bool Ocupada => PedidoActivoId is not null;
}

/// <summary>Sirve para crear y para actualizar. Para "retirar" una mesa se envía activa: false (no hay borrado).</summary>
public sealed record GuardarMesaRequest
{
    [Range(1, 9999)]
    public int Numero { get; init; }

    [Range(1, 50)]
    public int Capacidad { get; init; }

    [StringLength(Mesa.ZonaMaxLength)]
    public string? Zona { get; init; }

    public bool Activa { get; init; } = true;
}

public sealed record ListarMesasQuery
{
    /// <summary>Por defecto solo las activas (el plano del salón). Quien gestiona mesas pide también las inactivas.</summary>
    public bool IncluirInactivas { get; init; }
}
