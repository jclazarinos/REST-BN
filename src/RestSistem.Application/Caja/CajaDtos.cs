using System.ComponentModel.DataAnnotations;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Common.Validacion;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Caja;

// ---------- Turnos ----------

public sealed record TotalPorMetodoDto(MetodoPago Metodo, int Pagos, decimal Total);

/// <summary>
/// Una fila de los cierres (CU-31). EfectivoEsperado: abierto, se calcula ahora (inicial + efectivo cobrado);
/// cerrado, es el snapshot del cierre (RN-44). AbiertoEn es cuándo se abrió (creado_en).
/// </summary>
public sealed record TurnoResumenDto(
    Guid Id,
    Guid CajeroId,
    string Cajero,
    decimal MontoInicial,
    DateTime AbiertoEn,
    DateTime? CerradoEn,
    bool Abierto,
    decimal TotalCobrado,
    decimal EfectivoEsperado,
    decimal? MontoDeclarado,
    decimal? Diferencia,
    string? Observaciones);

/// <summary>Un cajero con turnos en el local: las opciones del filtro de los cierres (CU-31).</summary>
public sealed record CajeroDto(Guid Id, string Nombre);

/// <summary>CU-68: solo sí o no. Lo ve cualquier sesión del local, así que no dice de quién es la caja ni cuánto tiene.</summary>
public sealed record EstadoCajaDto(bool Abierta);

/// <summary>
/// RN-153: lo que se atendió con este turno abierto, aparte de lo que cobró. Pedidos cuenta también los Cancelados, que no
/// suman en Total. Total = CobradoAqui + CobradoEnOtras + Pendiente. CobradoDeOtros es lo que este turno cobró de pedidos
/// nacidos en otra caja (o sin caja registrada): CobradoAqui + CobradoDeOtros = TotalCobrado. No cambia el cuadre (RN-44).
/// </summary>
public sealed record AtendidoDto(
    int Pedidos, int Cancelados, decimal Total, decimal CobradoAqui, decimal CobradoEnOtras, decimal Pendiente,
    decimal CobradoDeOtros);

/// <summary>El turno con lo cobrado por método (CU-46, CU-31 detalle).</summary>
public sealed record TurnoDto(
    Guid Id,
    Guid CajeroId,
    string Cajero,
    decimal MontoInicial,
    DateTime AbiertoEn,
    DateTime? CerradoEn,
    bool Abierto,
    decimal TotalCobrado,
    decimal EfectivoEsperado,
    decimal? MontoDeclarado,
    decimal? Diferencia,
    string? Observaciones,
    IReadOnlyList<TotalPorMetodoDto> TotalesPorMetodo,
    IReadOnlyList<AjusteDto> Ajustes,
    IReadOnlyList<AjusteDto> AjustesPosteriores,
    AtendidoDto Atendido)
{
    public static TurnoDto Desde(
        TurnoResumenDto t, IReadOnlyList<TotalPorMetodoDto> totales,
        IReadOnlyList<AjusteDto> ajustes, IReadOnlyList<AjusteDto> ajustesPosteriores, AtendidoDto atendido) =>
        new(t.Id, t.CajeroId, t.Cajero, t.MontoInicial, t.AbiertoEn, t.CerradoEn, t.Abierto, t.TotalCobrado,
            t.EfectivoEsperado, t.MontoDeclarado, t.Diferencia, t.Observaciones, totales, ajustes, ajustesPosteriores, atendido);
}

/// <summary>
/// CU-64: un ajuste de método. En TurnoDto.Ajustes, los anotados en ese turno (no cambian su esperado ni sus totales,
/// RN-132); en AjustesPosteriores, los que se hicieron después sobre pagos de ese turno ya cerrado (explican su diferencia).
/// </summary>
public sealed record AjusteDto(
    Guid Id, Guid PagoId, Guid TurnoCajaId, MetodoPago MetodoOrigen, MetodoPago MetodoDestino, decimal Monto,
    string Motivo, Guid RegistradoPorId, string RegistradoPor, DateTime CreadoEn);

/// <summary>CU-64: pasa un monto del pago (todo o parte) a otro método. Sin turno: el turno abierto de quien ajusta.</summary>
public sealed record AjustarPagoRequest
{
    /// <summary>Turno abierto del local donde se anota; si no se indica, el propio.</summary>
    public Guid? TurnoCajaId { get; init; }

    /// <summary>El método correcto (destino).</summary>
    [Required]
    public required MetodoPago? Metodo { get; init; }

    [Required, Monto, MaximoDecimales(2)]
    public required decimal? Monto { get; init; }

    [Required, StringLength(AjusteCaja.MotivoMaxLength)]
    public required string Motivo { get; init; }
}

/// <summary>CU-31: filtros opcionales (?fecha=2026-12-15&amp;cajeroId=…&amp;abiertos=true). La fecha es la de Lima en que se abrió.</summary>
public sealed record ListarTurnosQuery : PaginacionQuery
{
    public DateOnly? Fecha { get; init; }

    public Guid? CajeroId { get; init; }

    public bool? Abiertos { get; init; }
}

/// <summary>CU-29. decimal? + [Required]: sin el "?", un cuerpo vacío abriría el turno con 0 sin que nadie lo decida.</summary>
public sealed record AbrirTurnoRequest
{
    [Required, MaximoDecimales(2)]
    [Range(typeof(decimal), "0", MontoAttribute.Maximo, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public required decimal? MontoInicial { get; init; }
}

/// <summary>CU-30: lo que el cajero contó en la caja.</summary>
public sealed record CerrarTurnoRequest
{
    [Required, MaximoDecimales(2)]
    [Range(typeof(decimal), "0", MontoAttribute.Maximo, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public required decimal? MontoDeclarado { get; init; }

    [StringLength(TurnoCaja.ObservacionesMaxLength)]
    public string? Observaciones { get; init; }
}

// ---------- Cuentas y pagos ----------

public sealed record CuentaItemDto(Guid DetalleId, string Producto, int Cantidad);

/// <summary>
/// Un pago de la cuenta. Anulado (CU-62): sigue en la lista con cuándo y por qué, pero no suma (RN-125).
/// Ajustado (CU-64): lleva su ajuste de método; lo cobrado no cambia (RN-131).
/// TurnoAbierto (RN-133): el turno donde se registró sigue abierto. Le dice al cliente si ofrecer anular (RN-124) o
/// ajustar (RN-129) sin pedir caja.ver_cierres; es informativo: quien decide sigue siendo el backend (422).
/// </summary>
public sealed record PagoDto(
    Guid Id, MetodoPago Metodo, decimal Monto, string? Referencia, Guid TurnoCajaId, bool TurnoAbierto, DateTime CreadoEn,
    DateTime? AnuladoEn, string? MotivoAnulacion, AjusteDto? Ajuste);

/// <summary>CU-62: el motivo es obligatorio (RN-125: queda en el rastro del pago).</summary>
public sealed record AnularPagoRequest
{
    [Required, StringLength(Pago.MotivoAnulacionMaxLength)]
    public required string Motivo { get; init; }
}

/// <summary>CU-47: un comprobante VIGENTE (Emitido) de la cuenta, para reimprimirlo y no emitir otro igual (RN-45).</summary>
public sealed record ComprobanteDeCuentaDto(Guid Id, TipoComprobante Tipo, string Numero, EstadoSunat? EstadoSunat);

/// <summary>
/// Comprobantes: los vigentes de la cuenta (un anulado no aparece), del primero al último. Con una boleta o factura entre
/// ellos ya no se emite otra (RN-45: 409); una nota de venta no lo impide.
/// </summary>
public sealed record CuentaDto(
    short Numero,
    string? Etiqueta,
    decimal Monto,
    decimal Pagado,
    decimal Saldo,
    EstadoCuenta Estado,
    IReadOnlyList<CuentaItemDto> Items,
    IReadOnlyList<PagoDto> Pagos,
    IReadOnlyList<ComprobanteDeCuentaDto> Comprobantes);

/// <summary>
/// CU-47: cómo va el cobro de un pedido. Sin dividir no hay cuentas y Saldo = Total. Total sigue RN-31;
/// con cuentas, sus montos suman exactamente el total (RN-40).
/// </summary>
public sealed record CuentasDelPedidoDto(
    Guid PedidoId,
    EstadoPedido Estado,
    ModoDivision Modo,
    decimal Total,
    decimal Pagado,
    decimal Saldo,
    IReadOnlyList<CuentaDto> Cuentas);

public sealed record ItemCuentaRequest
{
    [Required]
    public required Guid? DetalleId { get; init; }

    [Range(1, 99)]
    public int Cantidad { get; init; } = 1;
}

public sealed record CuentaRequest
{
    [StringLength(Cuenta.EtiquetaMaxLength)]
    public string? Etiqueta { get; init; }

    /// <summary>Solo en el modo Montos.</summary>
    [MaximoDecimales(2)]
    [Range(typeof(decimal), "0", MontoAttribute.Maximo, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal? Monto { get; init; }

    /// <summary>Solo en el modo PorItems.</summary>
    [MaxLength(50)]
    public List<ItemCuentaRequest>? Items { get; init; }
}

/// <summary>
/// CU-28. La forma depende del modo (400 si no encaja): PartesIguales lleva "partes"; Montos, cuentas con monto;
/// PorItems, cuentas con ítems; Unica, nada más. Que los montos sumen el total o que los platos se repartan completos
/// son reglas de negocio (RN-40, RN-41: 422).
/// </summary>
public sealed record DividirCuentaRequest : IValidatableObject
{
    [Required]
    public required ModoDivision? Modo { get; init; }

    [Range(2, Pedido.MaximoCuentas)]
    public int? Partes { get; init; }

    [MaxLength(Pedido.MaximoCuentas)]
    public List<CuentaRequest>? Cuentas { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        switch (Modo)
        {
            case ModoDivision.PartesIguales when Partes is null:
                yield return new ValidationResult("Indica en cuántas partes se divide.", [nameof(Partes)]);
                break;
            case ModoDivision.Montos when Cuentas is not { Count: > 0 } || Cuentas.Any(c => c.Monto is null):
                yield return new ValidationResult("En el modo Montos, cada cuenta lleva su monto.", [nameof(Cuentas)]);
                break;
            case ModoDivision.PorItems when Cuentas is not { Count: > 0 } || Cuentas.Any(c => c.Items is not { Count: > 0 }):
                yield return new ValidationResult("En el modo PorItems, cada cuenta lleva al menos un plato.", [nameof(Cuentas)]);
                break;
        }
    }
}

/// <summary>
/// CU-32. Cuenta: su número; se puede omitir si el pedido tiene una sola o aún no está dividido (RN-39).
/// El vuelto del efectivo no viaja ni se guarda: lo calcula el frontend (RN-82).
/// </summary>
public sealed record RegistrarPagoRequest
{
    [Range(1, Pedido.MaximoCuentas)]
    public short? Cuenta { get; init; }

    [Required]
    public required MetodoPago? Metodo { get; init; }

    [Required, Monto, MaximoDecimales(2)]
    public required decimal? Monto { get; init; }

    [StringLength(Pago.ReferenciaMaxLength)]
    public string? Referencia { get; init; }
}