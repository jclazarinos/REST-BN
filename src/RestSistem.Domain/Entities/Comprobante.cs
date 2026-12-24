using System.Globalization;

using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>A quién se emite.</summary>
public sealed record DatosCliente(TipoDocumentoCliente Tipo, string? NumDoc, string? Nombre, string? Direccion)
{
    public static readonly DatosCliente Varios = new(TipoDocumentoCliente.Ninguno, null, null, null);
}

/// <summary>RN-127: la empresa que emite (copiada al emitir). Null si aún no se configuró (RN-128).</summary>
public sealed record DatosEmisor(string Ruc, string RazonSocial, string? NombreComercial, string DomicilioFiscal);

/// <summary>RN-127: el local donde se emite (dirección y código de anexo SUNAT), copiado al emitir.</summary>
public sealed record DatosEstablecimiento(string Direccion, string? Codigo);

/// <summary>Una línea a copiar en el comprobante (RN-91). Total = cantidad × precio.</summary>
public sealed record LineaComprobante(string Descripcion, int Cantidad, decimal PrecioUnitario);

/// <summary>
/// La respuesta de un intento de envío a SUNAT. Estado null = sin respuesta (caída, timeout): el comprobante sigue
/// Pendiente y se reenvía (RN-90). Solicitud y respuesta son JSON para depurar (RN-50).
/// </summary>
public sealed record ResultadoEnvio(
    EstadoSunat? Estado, string? Codigo, string? Mensaje, string Solicitud, string? Respuesta, string? EnlacePdf, string? Hash)
{
    public static ResultadoEnvio SinRespuesta(string solicitud, string mensaje) => new(null, null, mensaje, solicitud, null, null, null);
}

/// <summary>
/// Un documento de venta (nota de venta, boleta o factura) de una cuenta pagada. Agregado propio e INMUTABLE (RN-48):
/// sus datos, líneas y montos no cambian; solo pasa de Emitido a Anulado y anota las respuestas de SUNAT.
/// Referencia la cuenta por id. Sus líneas y sus envíos son parte del agregado.
/// </summary>
public class Comprobante : Entidad
{
    public const int NumDocMaxLength = 15;
    public const int NombreMaxLength = 200;
    public const int DireccionMaxLength = 250;
    public const int MotivoMaxLength = 200;
    public const int EntornoMaxLength = 10;
    public const int EnlacePdfMaxLength = 500;
    public const int HashMaxLength = 100;

    /// <summary>RN-38: los precios de carta incluyen IGV 18 %.</summary>
    public const decimal TasaIgv = 0.18m;

    /// <summary>RN-88 (SUNAT): desde este total, una boleta identifica al cliente.</summary>
    public const decimal UmbralBoletaIdentificada = 700m;

    private readonly List<ComprobanteDetalle> _detalles = [];
    private readonly List<ComprobanteEnvio> _envios = [];

    /// <summary>Para EF.</summary>
    private Comprobante()
    {
    }

    /// <summary>
    /// RN-91: las líneas son una copia; si suman más que el total (descuento), la diferencia es un descuento global
    /// (nunca una línea negativa). RN-38: op_gravada = total ÷ 1.18 redondeado; igv = total − op_gravada.
    /// RN-46 (factura con RUC) y RN-88 (boleta de S/ 700 o más identificada). El correlativo ya viene tomado (RN-47).
    /// RN-127: copia el emisor y el establecimiento tal como están al emitir (el comprobante es inmutable, RN-48).
    /// </summary>
    public static Comprobante Emitir(Guid localId, Guid cuentaId, TipoComprobante tipo, string serie, int correlativo,
        DatosCliente cliente, IReadOnlyList<LineaComprobante> lineas, decimal total,
        DatosEmisor? emisor = null, DatosEstablecimiento? establecimiento = null)
    {
        if (lineas.Count == 0)
        {
            throw new ReglaDominioException("Un comprobante lleva al menos una línea.");
        }

        if (total < 0)
        {
            throw new ReglaDominioException("El total no puede ser negativo.");
        }

        ValidarCliente(tipo, cliente, total);

        var comprobante = new Comprobante
        {
            LocalId = localId,
            CuentaId = cuentaId,
            Tipo = tipo,
            Serie = serie,
            Correlativo = correlativo,
            ClienteTipoDoc = cliente.Tipo,
            ClienteNumDoc = Limpio(cliente.NumDoc),
            ClienteNombre = Limpio(cliente.Nombre),
            ClienteDireccion = Limpio(cliente.Direccion),
            EmisorRuc = Limpio(emisor?.Ruc),
            EmisorRazonSocial = Limpio(emisor?.RazonSocial),
            EmisorNombreComercial = Limpio(emisor?.NombreComercial),
            EmisorDomicilioFiscal = Limpio(emisor?.DomicilioFiscal),
            EstablecimientoDireccion = Limpio(establecimiento?.Direccion),
            EstablecimientoCodigo = Limpio(establecimiento?.Codigo),
            Total = total,
            OpGravada = decimal.Round(total / (1 + TasaIgv), 2, MidpointRounding.AwayFromZero),
            EstadoSunat = tipo == TipoComprobante.NotaVenta ? null : Entities.EstadoSunat.Pendiente,
        };
        comprobante.Igv = total - comprobante.OpGravada;

        foreach (var linea in lineas)
        {
            comprobante._detalles.Add(new ComprobanteDetalle(linea.Descripcion, linea.Cantidad, linea.PrecioUnitario));
        }

        var sumaLineas = comprobante._detalles.Sum(d => d.Total);
        if (sumaLineas < total)
        {
            throw new ReglaDominioException("Las líneas suman menos que el total: el comprobante no cuadra.");
        }

        comprobante.Descuento = sumaLineas - total;
        return comprobante;
    }

    public Guid LocalId { get; private set; }

    public Guid CuentaId { get; private set; }

    public TipoComprobante Tipo { get; private set; }

    public string Serie { get; private set; } = null!;

    public int Correlativo { get; private set; }

    /// <summary>"B001-124".</summary>
    public string Numero => $"{Serie}-{Correlativo}";

    public TipoDocumentoCliente ClienteTipoDoc { get; private set; }

    public string? ClienteNumDoc { get; private set; }

    public string? ClienteNombre { get; private set; }

    public string? ClienteDireccion { get; private set; }

    /// <summary>RN-127: copia del RUC de la empresa al emitir. Null: emitido sin empresa configurada (o antes de RN-127).</summary>
    public string? EmisorRuc { get; private set; }

    public string? EmisorRazonSocial { get; private set; }

    public string? EmisorNombreComercial { get; private set; }

    public string? EmisorDomicilioFiscal { get; private set; }

    /// <summary>RN-127: copia de la dirección del local (establecimiento) al emitir.</summary>
    public string? EstablecimientoDireccion { get; private set; }

    /// <summary>RN-127: copia del código de anexo SUNAT del local al emitir.</summary>
    public string? EstablecimientoCodigo { get; private set; }

    /// <summary>RN-91: descuento global = suma de las líneas − total.</summary>
    public decimal Descuento { get; private set; }

    public decimal OpGravada { get; private set; }

    public decimal Igv { get; private set; }

    public decimal Total { get; private set; }

    public EstadoComprobante Estado { get; private set; } = EstadoComprobante.Emitido;

    public string? MotivoAnulacion { get; private set; }

    /// <summary>Null en una nota de venta (RN-49).</summary>
    public EstadoSunat? EstadoSunat { get; private set; }

    /// <summary>Beta o Produccion: con qué entorno se envió por última vez.</summary>
    public string? EntornoSunat { get; private set; }

    public string? EnlacePdf { get; private set; }

    public string? Hash { get; private set; }

    public IReadOnlyCollection<ComprobanteDetalle> Detalles => _detalles;

    public IReadOnlyCollection<ComprobanteEnvio> Envios => _envios;

    /// <summary>RN-49: la nota de venta es interna.</summary>
    public bool VaASunat => Tipo != TipoComprobante.NotaVenta;

    /// <summary>
    /// RN-140: SUNAT lo aceptó, aquí se anuló y SUNAT todavía no aceptó la baja (sin respuesta, rechazada o nunca
    /// enviada). Sale de la bitácora: los envíos tienen que estar cargados.
    /// </summary>
    public bool BajaPendiente =>
        Estado == EstadoComprobante.Anulado
        && EstadoSunat == Entities.EstadoSunat.Aceptado
        && !_envios.Any(e => e.Operacion == OperacionSunat.Baja && e.Resultado == Entities.EstadoSunat.Aceptado);

    /// <summary>RN-48: Emitido → Anulado, con motivo. Para corregir, se anula y se emite otro.</summary>
    public void Anular(string motivo)
    {
        if (Estado == EstadoComprobante.Anulado)
        {
            throw new ReglaDominioException($"El comprobante {Numero} ya está anulado.");
        }

        if (string.IsNullOrWhiteSpace(motivo))
        {
            throw new ReglaDominioException("Indica el motivo de la anulación.");
        }

        Estado = EstadoComprobante.Anulado;
        MotivoAnulacion = motivo.Trim();
    }

    /// <summary>
    /// CU-37 y RN-90: solo se (re)envía la emisión de una boleta o factura Emitida que sigue Pendiente. Un Rechazado no
    /// se arregla reenviándolo: se anula y se emite otro.
    /// </summary>
    public void ExigirEnvioPendiente()
    {
        if (!VaASunat)
        {
            throw new ReglaDominioException("Una nota de venta no se envía a SUNAT.");
        }

        if (Estado == EstadoComprobante.Anulado)
        {
            throw new ReglaDominioException($"El comprobante {Numero} está anulado.");
        }

        if (EstadoSunat != Entities.EstadoSunat.Pendiente)
        {
            throw new ReglaDominioException(EstadoSunat == Entities.EstadoSunat.Rechazado
                ? $"SUNAT rechazó {Numero}: anúlalo y emite otro."
                : $"SUNAT ya aceptó {Numero}.");
        }
    }

    /// <summary>CU-37 y CU-67: qué se le vuelve a enviar a SUNAT, la emisión Pendiente o la baja pendiente. Nada: 422.</summary>
    public OperacionSunat OperacionPorReintentar()
    {
        if (BajaPendiente)
        {
            return OperacionSunat.Baja;
        }

        if (Estado == EstadoComprobante.Anulado && EstadoSunat == Entities.EstadoSunat.Aceptado)
        {
            throw new ReglaDominioException($"SUNAT ya aceptó la baja de {Numero}.");
        }

        ExigirEnvioPendiente();
        return OperacionSunat.Emision;
    }

    /// <summary>
    /// RN-50: cada intento queda en la bitácora (intento 1, 2, 3…). Una emisión con respuesta fija el estado SUNAT;
    /// sin respuesta, sigue Pendiente (RN-90). Una baja (tras anular) solo queda registrada.
    /// </summary>
    public ComprobanteEnvio RegistrarEnvio(OperacionSunat operacion, string entorno, ResultadoEnvio resultado, DateTime ahora)
    {
        if (operacion == OperacionSunat.Emision)
        {
            ExigirEnvioPendiente();
        }
        else if (!BajaPendiente)
        {
            throw new ReglaDominioException("Solo se comunica la baja de una boleta o factura anulada que SUNAT había aceptado.");
        }

        var envio = new ComprobanteEnvio((short)(_envios.Count + 1), operacion, entorno, resultado, ahora);
        _envios.Add(envio);
        EntornoSunat = entorno;

        if (operacion == OperacionSunat.Emision && resultado.Estado is { } estado)
        {
            EstadoSunat = estado;
            if (estado == Entities.EstadoSunat.Aceptado)
            {
                EnlacePdf = Recortar(resultado.EnlacePdf, EnlacePdfMaxLength);
                Hash = Recortar(resultado.Hash, HashMaxLength);
            }
        }

        return envio;
    }

    /// <summary>RN-46 y RN-88. El formato de cada documento (8 o 11 dígitos) lo valida el request (400).</summary>
    private static void ValidarCliente(TipoComprobante tipo, DatosCliente cliente, decimal total)
    {
        var identificado = cliente.Tipo != TipoDocumentoCliente.Ninguno;
        if (identificado && string.IsNullOrWhiteSpace(cliente.NumDoc))
        {
            throw new ReglaDominioException($"Indica el número de {cliente.Tipo} del cliente.");
        }

        if (tipo == TipoComprobante.Factura
            && (cliente.Tipo != TipoDocumentoCliente.RUC || string.IsNullOrWhiteSpace(cliente.Nombre)))
        {
            throw new ReglaDominioException("Una factura se emite a un RUC, con su razón social.");
        }

        if (tipo == TipoComprobante.Boleta && total >= UmbralBoletaIdentificada
            && (!identificado || string.IsNullOrWhiteSpace(cliente.Nombre)))
        {
            throw new ReglaDominioException(
                $"Una boleta de S/ {UmbralBoletaIdentificada.ToString("0", CultureInfo.InvariantCulture)} o más identifica al cliente (documento y nombre).");
        }
    }

    private static string? Limpio(string? texto) => string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();

    internal static string? Recortar(string? texto, int maximo) =>
        texto is null ? null : texto.Length <= maximo ? texto : texto[..maximo];
}

/// <summary>Copia de una línea (RN-91): no cambia aunque cambie la carta.</summary>
public class ComprobanteDetalle : Entidad
{
    public const int DescripcionMaxLength = 200;

    /// <summary>Para EF.</summary>
    private ComprobanteDetalle()
    {
    }

    internal ComprobanteDetalle(string descripcion, int cantidad, decimal precioUnitario)
    {
        if (cantidad <= 0)
        {
            throw new ReglaDominioException("La cantidad de una línea debe ser mayor que cero.");
        }

        Descripcion = Comprobante.Recortar(descripcion.Trim(), DescripcionMaxLength)!;
        Cantidad = cantidad;
        PrecioUnitario = precioUnitario;
        Total = cantidad * precioUnitario;
    }

    public Guid ComprobanteId { get; private set; }

    public string Descripcion { get; private set; } = null!;

    public int Cantidad { get; private set; }

    public decimal PrecioUnitario { get; private set; }

    public decimal Total { get; private set; }
}

/// <summary>Un intento de envío a SUNAT (RN-50). Parte del agregado Comprobante.</summary>
public class ComprobanteEnvio : Entidad
{
    public const int CodigoMaxLength = 10;
    public const int MensajeMaxLength = 500;

    /// <summary>Para EF.</summary>
    private ComprobanteEnvio()
    {
    }

    internal ComprobanteEnvio(short intento, OperacionSunat operacion, string entorno, ResultadoEnvio resultado, DateTime ahora)
    {
        Intento = intento;
        Operacion = operacion;
        Entorno = Comprobante.Recortar(entorno, Comprobante.EntornoMaxLength)!;
        CodigoRespuesta = Comprobante.Recortar(resultado.Codigo, CodigoMaxLength);
        Mensaje = Comprobante.Recortar(resultado.Mensaje, MensajeMaxLength);
        Solicitud = resultado.Solicitud;
        Respuesta = resultado.Respuesta;
        Resultado = resultado.Estado;
        EnviadoEn = ahora;
    }

    public Guid ComprobanteId { get; private set; }

    public short Intento { get; private set; }

    public OperacionSunat Operacion { get; private set; }

    public string Entorno { get; private set; } = null!;

    /// <summary>Aceptado, Rechazado o null (sin respuesta).</summary>
    public EstadoSunat? Resultado { get; private set; }

    public string? CodigoRespuesta { get; private set; }

    public string? Mensaje { get; private set; }

    /// <summary>JSON (jsonb).</summary>
    public string Solicitud { get; private set; } = null!;

    /// <summary>JSON (jsonb); null si no hubo respuesta.</summary>
    public string? Respuesta { get; private set; }

    public DateTime EnviadoEn { get; private set; }
}
