using System.ComponentModel.DataAnnotations;

using RestSistem.Application.Common.Models;
using RestSistem.Application.Common.Validacion;
using RestSistem.Application.Pedidos;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Delivery;

/// <summary>La entrega de un pedido Delivery. Va dentro de PedidoDto (null en Salón y ParaLlevar).</summary>
public sealed record EntregaDto(
    Guid Id,
    EstadoEntrega Estado,
    string Direccion,
    string? Referencia,
    string NombreContacto,
    string TelefonoContacto,
    string Proveedor,
    decimal? CostoEnvio,
    string? MotivoFallo,
    DateTime? DespachadoEn,
    DateTime? EntregadoEn);

/// <summary>
/// Una fila del panel de delivery (CU-44): el pedido sin sus platos, con su entrega y cuántos platos siguen en cocina
/// (Pendiente o EnPreparacion): cuando llega a 0, se puede despachar (RN-75). Total sigue RN-31; el costo de envío
/// NO lo incluye (RN-79).
/// </summary>
public sealed record EntregaResumenDto(
    Guid PedidoId,
    DateOnly Fecha,
    int Numero,
    EstadoPedido EstadoPedido,
    EstadoEntrega Estado,
    string Direccion,
    string NombreContacto,
    string TelefonoContacto,
    string Proveedor,
    decimal? CostoEnvio,
    int PlatosEnCocina,
    decimal Total,
    DateTime CreadoEn,
    DateTime? DespachadoEn,
    DateTime? EntregadoEn);

/// <summary>Filtros del panel (?estado=Pendiente&amp;fecha=2026-12-15). Sin fecha no se asume hoy, igual que en pedidos.</summary>
public sealed record ListarEntregasQuery : PaginacionQuery
{
    public EstadoEntrega? Estado { get; init; }

    /// <summary>Fecha de Lima en que se registró el pedido.</summary>
    public DateOnly? Fecha { get; init; }
}

/// <summary>Formatos compartidos por los requests de delivery.</summary>
internal static class FormatoDelivery
{
    /// <summary>Dígitos y espacios, con "+" opcional al inicio: "987 654 321", "+51987654321".</summary>
    internal const string Telefono = @"^\+?[0-9 ]{6,19}$";

    internal const string MensajeTelefono = "El teléfono solo admite dígitos, espacios y un + inicial (de 6 a 20 caracteres).";
}

/// <summary>
/// CU-25: el pedido Delivery y su entrega en una sola petición (RN-36). Al menos un plato: un delivery vacío no tiene
/// sentido (a diferencia de una mesa, que se abre al sentar a los clientes). Proveedor por defecto: InDrive.
/// </summary>
public sealed record CrearDeliveryRequest
{
    [Required, StringLength(Entrega.DireccionMaxLength)]
    public required string Direccion { get; init; }

    [StringLength(Entrega.ReferenciaMaxLength)]
    public string? Referencia { get; init; }

    [Required, StringLength(Entrega.NombreContactoMaxLength)]
    public required string NombreContacto { get; init; }

    [Required, StringLength(Entrega.TelefonoMaxLength)]
    [RegularExpression(FormatoDelivery.Telefono, ErrorMessage = FormatoDelivery.MensajeTelefono)]
    public required string TelefonoContacto { get; init; }

    [StringLength(Entrega.ProveedorMaxLength)]
    public string? Proveedor { get; init; }

    /// <summary>RN-79: opcional, >= 0 y con 2 decimales. Informativo: no suma al total.</summary>
    [MaximoDecimales(2)]
    [Range(typeof(decimal), "0", MontoAttribute.Maximo, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal? CostoEnvio { get; init; }

    [StringLength(Pedido.ObservacionesMaxLength)]
    public string? Observaciones { get; init; }

    [Required, MinLength(1), MaxLength(50)]
    public required List<DetallePedidoRequest> Detalles { get; init; }
}

/// <summary>CU-26: el proveedor y el costo se pueden fijar al despachar (el repartidor cotiza al llegar). El cuerpo puede ir vacío.</summary>
public sealed record DespacharRequest
{
    [StringLength(Entrega.ProveedorMaxLength)]
    public string? Proveedor { get; init; }

    [MaximoDecimales(2)]
    [Range(typeof(decimal), "0", MontoAttribute.Maximo, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal? CostoEnvio { get; init; }
}

/// <summary>CU-27 y RN-78: motivo obligatorio (400 si falta o está en blanco; la BD lo exige además con un CHECK).</summary>
public sealed record RegistrarFalloRequest
{
    [Required, StringLength(Entrega.MotivoMaxLength)]
    public required string Motivo { get; init; }
}

/// <summary>CU-45: reemplazo completo de los datos de contacto, con las mismas reglas que al registrar.</summary>
public sealed record CorregirEntregaRequest
{
    [Required, StringLength(Entrega.DireccionMaxLength)]
    public required string Direccion { get; init; }

    [StringLength(Entrega.ReferenciaMaxLength)]
    public string? Referencia { get; init; }

    [Required, StringLength(Entrega.NombreContactoMaxLength)]
    public required string NombreContacto { get; init; }

    [Required, StringLength(Entrega.TelefonoMaxLength)]
    [RegularExpression(FormatoDelivery.Telefono, ErrorMessage = FormatoDelivery.MensajeTelefono)]
    public required string TelefonoContacto { get; init; }
}
