using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Reportes;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// Reportes de ventas del local de la sesión (reportes.ver: Administrador de local por defecto). Solo lectura.
/// Fechas de Lima (?desde=2026-12-01&amp;hasta=2026-12-15), ambas inclusive; sin ellas, hoy. Más de 92 días o
/// desde &gt; hasta: 400. Solo cuentan los pedidos Pagado, por el día en que se abrieron.
/// </summary>
[ApiController]
[Route("api/reportes")]
[Authorize(Policy = Permisos.ReportesVer)]
[Produces("application/json")]
public sealed class ReportesController(IReporteService reportes) : ControllerBase
{
    /// <summary>CU-35: total, pedidos, ticket promedio, bruto, descuentos, cancelados y ventas por día, tipo y método de pago.</summary>
    [HttpGet("ventas")]
    [ProducesResponseType<ResumenVentasDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ResumenVentasDto> Ventas([FromQuery] RangoFechasQuery query, CancellationToken ct) =>
        await reportes.VentasAsync(query, ct);

    /// <summary>CU-50: los productos más vendidos por importe bruto (top 1–100, 20 por defecto).</summary>
    [HttpGet("productos")]
    [ProducesResponseType<IReadOnlyList<VentaProductoDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IReadOnlyList<VentaProductoDto>> Productos([FromQuery] ReporteProductosQuery query, CancellationToken ct) =>
        await reportes.ProductosAsync(query, ct);

    /// <summary>CU-51: pedidos, total y ticket promedio por mesero, de mayor a menor venta.</summary>
    [HttpGet("meseros")]
    [ProducesResponseType<IReadOnlyList<VentaMeseroDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IReadOnlyList<VentaMeseroDto>> Meseros([FromQuery] RangoFechasQuery query, CancellationToken ct) =>
        await reportes.MeserosAsync(query, ct);

    /// <summary>
    /// CU-69: por turno de caja, lo atendido (pedidos nacidos con él abierto) y lo cobrado. Los pedidos sin caja registrada
    /// van en una fila sin turno: las dos columnas suman el total de ventas.
    /// </summary>
    [HttpGet("cajas")]
    [ProducesResponseType<IReadOnlyList<VentaCajaDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IReadOnlyList<VentaCajaDto>> Cajas([FromQuery] RangoFechasQuery query, CancellationToken ct) =>
        await reportes.CajasAsync(query, ct);
}
