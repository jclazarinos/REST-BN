using Microsoft.EntityFrameworkCore;

using RestSistem.Application.Common.Exceptions;
using RestSistem.Application.Common.Interfaces;
using RestSistem.Application.Common.Models;
using RestSistem.Application.Common.Tiempo;
using RestSistem.Application.Documentos;
using RestSistem.Domain.Entities;

namespace RestSistem.Application.Comprobantes;

public interface IComprobanteService
{
    Task<ComprobanteDto> EmitirAsync(Guid pedidoId, short numeroCuenta, EmitirComprobanteRequest request, CancellationToken ct);
    Task<ComprobanteDto> AnularAsync(Guid id, AnularComprobanteRequest request, CancellationToken ct);
    Task<ComprobanteDto> ReenviarAsync(Guid id, CancellationToken ct);
    Task<ComprobanteDto> ObtenerAsync(Guid id, CancellationToken ct);
    Task<ResultadoPaginado<ComprobanteResumenDto>> ListarAsync(ListarComprobantesQuery query, CancellationToken ct);
}

/// <summary>
/// Comprobantes del local de la sesión. El orden de una emisión importa (RN-47 y RN-90):
/// 1) se valida lo que necesita la BD (la cuenta, pagada); 2) se toma el correlativo y se guarda el comprobante en UNA
/// transacción (INumeradorComprobantes); 3) FUERA de esa transacción se llama a SUNAT y se guarda su respuesta.
/// Así un SUNAT lento o caído nunca deja la serie bloqueada ni pierde un número.
/// </summary>
internal sealed class ComprobanteService(
    IAppDbContext db,
    IUsuarioActual actual,
    INumeradorComprobantes numerador,
    IFacturacionElectronica sunat,
    ConsultaDocumentoService documentos,
    TimeProvider reloj) : IComprobanteService
{
    public const string PorConsumo = "Por consumo";

    /// <summary>CU-33. RN-87 (cuenta pagada) aquí; RN-38, RN-46, RN-88 y RN-91 en la entidad; RN-45 en la BD (409).</summary>
    public async Task<ComprobanteDto> EmitirAsync(Guid pedidoId, short numeroCuenta, EmitirComprobanteRequest request, CancellationToken ct)
    {
        var localId = LocalDeLaSesion();

        var pedido = await db.Pedidos.AsNoTracking()
            .Where(p => p.Id == pedidoId && p.LocalId == localId)
            .Select(p => new
            {
                p.ModoDivision,
                Cuenta = p.Cuentas.Where(c => c.Numero == numeroCuenta)
                    .Select(c => new
                    {
                        c.Id,
                        c.Estado,
                        c.Monto,
                        Items = c.Items.Select(i => new { i.Cantidad, i.PedidoDetalle.PrecioUnitario, i.PedidoDetalle.Producto.Nombre }).ToList(),
                    })
                    .FirstOrDefault(),
                Platos = p.Detalles.Where(d => d.EstadoCocina != EstadoCocina.Cancelado)
                    .OrderBy(d => d.CreadoEn).ThenBy(d => d.Id)
                    .Select(d => new { d.Cantidad, d.PrecioUnitario, d.Producto.Nombre })
                    .ToList(),
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new NoEncontradoException("Pedido", pedidoId);

        var cuenta = pedido.Cuenta ?? throw new NoEncontradoException($"Cuenta del pedido {pedidoId}", numeroCuenta);

        // RN-87: el comprobante dice que se cobró.
        if (cuenta.Estado != EstadoCuenta.Pagada)
        {
            throw new ReglaNegocioException($"La cuenta {numeroCuenta} todavía no está pagada.");
        }

        // RN-91: qué se copia según cómo se dividió.
        IReadOnlyList<LineaComprobante> lineas = pedido.ModoDivision switch
        {
            ModoDivision.Unica => pedido.Platos.Select(p => new LineaComprobante(p.Nombre, p.Cantidad, p.PrecioUnitario)).ToList(),
            ModoDivision.PorItems => cuenta.Items.Select(i => new LineaComprobante(i.Nombre, i.Cantidad, i.PrecioUnitario)).ToList(),
            _ => [new LineaComprobante(PorConsumo, 1, cuenta.Monto)],
        };

        var tipo = request.Tipo!.Value;

        // RN-93: ANTES de la transacción del correlativo (un servicio externo nunca va dentro de ella).
        var cliente = await CompletarClienteAsync(tipo, request, ct);

        // RN-127: quién emite y dónde, tal como están ahora (también antes del correlativo: la transacción solo numera).
        var emisor = await db.Empresas.AsNoTracking()
            .Select(e => new DatosEmisor(e.Ruc, e.RazonSocial, e.NombreComercial, e.DomicilioFiscal))
            .FirstOrDefaultAsync(ct);
        var establecimiento = await db.Locales.AsNoTracking().Where(l => l.Id == localId)
            .Select(l => new DatosEstablecimiento(l.Direccion, l.CodigoSunat))
            .FirstAsync(ct);

        var comprobante = await numerador.EmitirAsync(localId, tipo,
                (serie, correlativo) => Comprobante.Emitir(
                    localId, cuenta.Id, tipo, serie, correlativo, cliente, lineas, cuenta.Monto, emisor, establecimiento),
                ct)
            ?? throw new ReglaNegocioException($"El local no tiene una serie de {tipo} configurada.");

        if (comprobante.VaASunat)
        {
            await EnviarAsync(comprobante, OperacionSunat.Emision, ct);
        }

        return await ObtenerAsync(comprobante.Id, ct);
    }

    /// <summary>CU-34 y RN-48: se anula aquí; si SUNAT había aceptado una boleta o factura, se le comunica la baja.</summary>
    public async Task<ComprobanteDto> AnularAsync(Guid id, AnularComprobanteRequest request, CancellationToken ct)
    {
        var comprobante = await CargarAsync(id, ct);

        comprobante.Anular(request.Motivo);
        await db.SaveChangesAsync(ct);

        if (comprobante.BajaPendiente)
        {
            await EnviarAsync(comprobante, OperacionSunat.Baja, ct);
        }

        return await ObtenerAsync(id, ct);
    }

    /// <summary>CU-37 y CU-67: nuevo intento de la emisión que sigue Pendiente (RN-90) o de la baja pendiente (RN-140).</summary>
    public async Task<ComprobanteDto> ReenviarAsync(Guid id, CancellationToken ct)
    {
        var comprobante = await CargarAsync(id, ct);

        await EnviarAsync(comprobante, comprobante.OperacionPorReintentar(), ct);
        return await ObtenerAsync(id, ct);
    }

    public async Task<ComprobanteDto> ObtenerAsync(Guid id, CancellationToken ct) =>
        await DelLocal().AsNoTracking().Where(c => c.Id == id)
            .Select(c => new ComprobanteDto(
                c.Id,
                c.Tipo,
                c.Serie,
                c.Correlativo,
                c.Serie + "-" + c.Correlativo.ToString(),
                db.Cuentas.Where(x => x.Id == c.CuentaId).Select(x => x.PedidoId).First(),
                db.Cuentas.Where(x => x.Id == c.CuentaId).Select(x => x.Numero).First(),
                c.ClienteTipoDoc,
                c.ClienteNumDoc,
                c.ClienteNombre,
                c.ClienteDireccion,
                c.Descuento,
                c.OpGravada,
                c.Igv,
                c.Total,
                c.Estado,
                c.MotivoAnulacion,
                c.EstadoSunat,
                c.Estado == EstadoComprobante.Anulado && c.EstadoSunat == EstadoSunat.Aceptado
                    && !c.Envios.Any(e => e.Operacion == OperacionSunat.Baja && e.Resultado == EstadoSunat.Aceptado),
                c.EntornoSunat,
                c.EnlacePdf,
                c.Hash,
                c.CreadoEn,
                c.EmisorRuc == null
                    ? null
                    : new EmisorDto(c.EmisorRuc, c.EmisorRazonSocial!, c.EmisorNombreComercial, c.EmisorDomicilioFiscal!,
                        c.EstablecimientoDireccion, c.EstablecimientoCodigo),
                c.Detalles.OrderBy(d => d.CreadoEn).ThenBy(d => d.Id)
                    .Select(d => new LineaComprobanteDto(d.Descripcion, d.Cantidad, d.PrecioUnitario, d.Total)).ToList(),
                c.Envios.OrderBy(e => e.Intento)
                    .Select(e => new EnvioSunatDto(e.Intento, e.Operacion, e.Entorno, e.Resultado, e.CodigoRespuesta, e.Mensaje, e.EnviadoEn)).ToList()))
            .FirstOrDefaultAsync(ct)
        ?? throw new NoEncontradoException("Comprobante", id);

    /// <summary>CU-49: del más reciente al más antiguo. Filtra, cuenta y pagina en la BD.</summary>
    public async Task<ResultadoPaginado<ComprobanteResumenDto>> ListarAsync(ListarComprobantesQuery query, CancellationToken ct)
    {
        var comprobantes = DelLocal();

        if (query.Fecha is { } fecha)
        {
            var desde = HoraLocal.InicioDelDiaUtc(fecha);
            var hasta = HoraLocal.InicioDelDiaUtc(fecha.AddDays(1));
            comprobantes = comprobantes.Where(c => c.CreadoEn >= desde && c.CreadoEn < hasta);
        }

        if (query.Tipo is { } tipo)
        {
            comprobantes = comprobantes.Where(c => c.Tipo == tipo);
        }

        if (query.Estado is { } estado)
        {
            comprobantes = comprobantes.Where(c => c.Estado == estado);
        }

        if (query.EstadoSunat is { } estadoSunat)
        {
            comprobantes = comprobantes.Where(c => c.EstadoSunat == estadoSunat);
        }

        if (query.BajaPendiente is { } bajaPendiente)
        {
            // RN-140, la misma regla que Comprobante.BajaPendiente, traducida a SQL.
            comprobantes = comprobantes.Where(c => bajaPendiente ==
                (c.Estado == EstadoComprobante.Anulado && c.EstadoSunat == EstadoSunat.Aceptado
                    && !c.Envios.Any(e => e.Operacion == OperacionSunat.Baja && e.Resultado == EstadoSunat.Aceptado)));
        }

        if (query.Numero is { } numero)
        {
            var partes = numero.Split('-');
            var serie = partes[0].ToUpperInvariant();
            var correlativo = int.Parse(partes[1], System.Globalization.CultureInfo.InvariantCulture);
            comprobantes = comprobantes.Where(c => c.Serie == serie && c.Correlativo == correlativo);
        }

        return await comprobantes.AsNoTracking()
            .OrderByDescending(c => c.CreadoEn).ThenByDescending(c => c.Correlativo)
            .Select(c => new ComprobanteResumenDto(
                c.Id, c.Tipo, c.Serie + "-" + c.Correlativo.ToString(), c.ClienteTipoDoc, c.ClienteNumDoc, c.ClienteNombre,
                c.Total, c.Estado, c.EstadoSunat,
                c.Estado == EstadoComprobante.Anulado && c.EstadoSunat == EstadoSunat.Aceptado
                    && !c.Envios.Any(e => e.Operacion == OperacionSunat.Baja && e.Resultado == EstadoSunat.Aceptado),
                c.CreadoEn))
            .PaginarAsync(query, ct);
    }

    // ---------- Cliente (RN-93) ----------

    /// <summary>
    /// RN-93: con DNI o RUC y sin nombre (o una factura sin dirección), se completa con la consulta (caché primero, RN-51).
    /// Lo que envía el cajero manda: si ya trae el nombre (y, en factura, la dirección), no se consulta. Si el documento
    /// no existe y falta el nombre: 422. Si el proveedor no responde, se sigue sin completar y la entidad decide (una
    /// boleta pequeña puede ir sin nombre; una factura no, RN-46): un servicio externo caído no frena la venta.
    /// </summary>
    private async Task<DatosCliente> CompletarClienteAsync(TipoComprobante tipo, EmitirComprobanteRequest request, CancellationToken ct)
    {
        var cliente = new DatosCliente(request.ClienteTipoDoc, request.ClienteNumDoc?.Trim(), request.ClienteNombre, request.ClienteDireccion);
        var faltaNombre = string.IsNullOrWhiteSpace(cliente.Nombre);
        var faltaDireccion = tipo == TipoComprobante.Factura && string.IsNullOrWhiteSpace(cliente.Direccion);
        if (cliente.Tipo is not (TipoDocumentoCliente.DNI or TipoDocumentoCliente.RUC) || (!faltaNombre && !faltaDireccion))
        {
            return cliente;
        }

        var consulta = await documentos.BuscarAsync(cliente.Tipo, cliente.NumDoc!, ct);
        if (consulta.Resultado == ResultadoConsultaTipo.NoExiste && faltaNombre)
        {
            throw new ReglaNegocioException(
                $"El {cliente.Tipo} {cliente.NumDoc} no existe: revisa el número o indica el nombre del cliente.");
        }

        return consulta.Documento is { } documento
            ? cliente with
            {
                Nombre = faltaNombre ? documento.Nombre : cliente.Nombre,
                Direccion = faltaDireccion ? documento.Direccion : cliente.Direccion,
            }
            : cliente;
    }

    // ---------- SUNAT ----------

    /// <summary>
    /// RN-90 y RN-50: llama al proveedor y anota el intento. El contrato dice que no lanza por fallas de comunicación,
    /// pero un proveedor real puede hacerlo (timeout, DNS): eso se registra como "sin respuesta" y el comprobante queda
    /// Pendiente; la venta ya está guardada. La cancelación de la petición sí se respeta.
    /// </summary>
    private async Task EnviarAsync(Comprobante comprobante, OperacionSunat operacion, CancellationToken ct)
    {
        ResultadoEnvio resultado;
        try
        {
            resultado = operacion == OperacionSunat.Emision
                ? await sunat.EmitirAsync(comprobante, ct)
                : await sunat.ComunicarBajaAsync(comprobante, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            resultado = ResultadoEnvio.SinRespuesta("{}", $"Sin respuesta del proveedor: {ex.Message}");
        }

        comprobante.RegistrarEnvio(operacion, sunat.Entorno, resultado, reloj.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
    }

    // ---------- Consultas ----------

    private Guid LocalDeLaSesion() =>
        actual.LocalId ?? throw new AccesoDenegadoException("Elige un local para trabajar con sus comprobantes.");

    /// <summary>RN-23: los comprobantes de otro local no existen para esta sesión (404).</summary>
    private IQueryable<Comprobante> DelLocal()
    {
        var localId = LocalDeLaSesion();
        return db.Comprobantes.Where(c => c.LocalId == localId);
    }

    /// <summary>Con tracking y con su bitácora (el número de intento sale de ella).</summary>
    private async Task<Comprobante> CargarAsync(Guid id, CancellationToken ct) =>
        await DelLocal().Include(c => c.Envios).FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new NoEncontradoException("Comprobante", id);
}
