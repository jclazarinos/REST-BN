using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using RestSistem.Application.Caja;
using RestSistem.Domain.Seguridad;

namespace RestSistem.Api.Controllers;

/// <summary>
/// El cobro de un pedido: ver sus cuentas, dividirlo y registrar pagos. Ver y dividir siguen la visibilidad del pedido
/// (sin pedidos.ver_todos, solo los propios); cobrar es de toda la caja del local. Lo ajeno o de otro local: 404.
/// </summary>
[ApiController]
[Route("api/pedidos/{pedidoId:guid}")]
[Authorize]
[Produces("application/json")]
public sealed class CobrosController(ICobroService cobros) : ControllerBase
{
    /// <summary>CU-47: modo, total, pagado y saldo; cada cuenta con sus ítems y pagos. Sin dividir: ninguna cuenta.</summary>
    [HttpGet("cuentas")]
    [ProducesResponseType<CuentasDelPedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<CuentasDelPedidoDto> Cuentas(Guid pedidoId, CancellationToken ct) =>
        await cobros.ObtenerCuentasAsync(pedidoId, ct);

    /// <summary>
    /// CU-28: divide (o vuelve a dividir) un pedido PorCobrar sin pagos: Unica, PartesIguales (partes), Montos
    /// (cuentas con monto) o PorItems (cuentas con platos). Forma inválida: 400. Montos que no suman o platos mal
    /// repartidos, pedido no PorCobrar o con pagos: 422.
    /// </summary>
    [HttpPut("division")]
    [Authorize(Policy = Permisos.CuentasDividir)]
    [ProducesResponseType<CuentasDelPedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)] // RN-73: otro lo modificó a la vez
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<CuentasDelPedidoDto> Dividir(Guid pedidoId, DividirCuentaRequest request, CancellationToken ct) =>
        await cobros.DividirAsync(pedidoId, request, ct);

    /// <summary>CU-28: deshace la división (para cambiar el total: descuento, quitar platos). Con pagos: 422.</summary>
    [HttpDelete("division")]
    [Authorize(Policy = Permisos.CuentasDividir)]
    [ProducesResponseType<CuentasDelPedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<CuentasDelPedidoDto> DeshacerDivision(Guid pedidoId, CancellationToken ct) =>
        await cobros.DeshacerDivisionAsync(pedidoId, ct);

    /// <summary>
    /// CU-32: registra un pago en mi turno abierto. Sin dividir se cobra la cuenta Unica; dividido, se indica la cuenta.
    /// Al saldar todas, el pedido pasa a Pagado. Sin turno, pedido no PorCobrar, monto mayor que el saldo o cuenta sin
    /// indicar: 422. Cuenta inexistente: 404. Otro cobro o un cierre a la vez: 409.
    /// </summary>
    [HttpPost("pagos")]
    [Authorize(Policy = Permisos.PagosRegistrar)]
    [ProducesResponseType<CuentasDelPedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<CuentasDelPedidoDto> RegistrarPago(Guid pedidoId, RegistrarPagoRequest request, CancellationToken ct) =>
        await cobros.RegistrarPagoAsync(pedidoId, request, ct);

    /// <summary>
    /// CU-62: anula un pago mal registrado (no se borra: queda con quién, cuándo y por qué, y deja de contar). Solo con el
    /// turno del pago abierto, sin comprobante vigente en su cuenta y si no se anuló antes: si no, 422. Si el pedido estaba
    /// Pagado vuelve a PorCobrar; si su mesa ya tiene otro pedido activo: 409. Sin motivo: 400. Pedido o pago ajeno: 404.
    /// </summary>
    [HttpPost("pagos/{pagoId:guid}/anular")]
    [Authorize(Policy = Permisos.PagosAnular)]
    [ProducesResponseType<CuentasDelPedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)] // RN-64 mesa ocupada; RN-73/RN-86 a la vez
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<CuentasDelPedidoDto> AnularPago(Guid pedidoId, Guid pagoId, AnularPagoRequest request, CancellationToken ct) =>
        await cobros.AnularPagoAsync(pedidoId, pagoId, request, ct);

    /// <summary>
    /// CU-64: corrige el método de un pago de un turno YA CERRADO (ese cierre no se toca). Se anota en un turno abierto
    /// del local (el propio si no se indica turnoCajaId) y mueve el monto (todo o parte) a otro método en los reportes;
    /// lo cobrado y el esperado del turno abierto no cambian. Turno del pago abierto (usa anular), pago anulado, mismo
    /// método, monto fuera de rango o sin turno donde anotarlo: 422. Ya ajustado: 409. Sin motivo: 400. Ajeno: 404.
    /// </summary>
    [HttpPost("pagos/{pagoId:guid}/ajuste")]
    [Authorize(Policy = Permisos.PagosAnular)]
    [ProducesResponseType<CuentasDelPedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)] // RN-130 ya ajustado; RN-86 cierre a la vez
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<CuentasDelPedidoDto> AjustarPago(Guid pedidoId, Guid pagoId, AjustarPagoRequest request, CancellationToken ct) =>
        await cobros.AjustarPagoAsync(pedidoId, pagoId, request, ct);
}