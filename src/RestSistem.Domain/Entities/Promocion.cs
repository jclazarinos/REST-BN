using System.Globalization;

using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>Todo lo que se edita de una promoción, salvo sus sedes. Fechas del calendario de Lima, ambas incluidas.</summary>
public sealed record DatosPromocion(
    string Nombre,
    string? Descripcion,
    TipoDescuento TipoDescuento,
    decimal Valor,
    DateOnly VigenteDesde,
    DateOnly? VigenteHasta,
    PublicoPromocion DirigidaA,
    bool Activa);

/// <summary>
/// Promoción del catálogo GLOBAL de los dueños (CU-40), con las sedes donde aplica. Agregado propio: sus sedes solo
/// cambian a través de ella. No descuenta nada por sí sola: un pedido copia su tipo, valor y público al aplicarla
/// (RN-105), así que editarla no cambia los pedidos que ya la tienen.
/// </summary>
public class Promocion : Entidad
{
    public const int NombreMaxLength = 100;
    public const int DescripcionMaxLength = 300;

    private readonly List<PromocionLocal> _locales = [];

    /// <summary>Para EF.</summary>
    private Promocion()
    {
    }

    public static Promocion Crear(DatosPromocion datos, IReadOnlyCollection<Guid> locales)
    {
        var promocion = new Promocion();
        promocion.Actualizar(datos, locales);
        return promocion;
    }

    public string Nombre { get; private set; } = null!;

    public string? Descripcion { get; private set; }

    public TipoDescuento TipoDescuento { get; private set; }

    /// <summary>Porcentaje (0 &lt; v ≤ 100) o soles (&gt; 0), con 2 decimales como máximo.</summary>
    public decimal Valor { get; private set; }

    public DateOnly VigenteDesde { get; private set; }

    /// <summary>Incluida. Null: sin fecha de fin.</summary>
    public DateOnly? VigenteHasta { get; private set; }

    public PublicoPromocion DirigidaA { get; private set; }

    public bool Activa { get; private set; }

    public IReadOnlyCollection<PromocionLocal> Locales => _locales;

    /// <summary>RN-103. Reemplaza los datos y las sedes; todo se valida antes de asignar.</summary>
    public void Actualizar(DatosPromocion datos, IReadOnlyCollection<Guid> locales)
    {
        var nombre = datos.Nombre?.Trim();
        if (string.IsNullOrEmpty(nombre))
        {
            throw new ReglaDominioException("Indica el nombre de la promoción.");
        }

        ValidarValor(datos.TipoDescuento, datos.Valor);

        if (datos.VigenteHasta is { } hasta && hasta < datos.VigenteDesde)
        {
            throw new ReglaDominioException("La fecha de fin no puede ser anterior a la de inicio.");
        }

        var sedes = locales.Distinct().ToList();
        if (sedes.Count == 0)
        {
            throw new ReglaDominioException("Indica al menos una sede donde aplica la promoción.");
        }

        Nombre = nombre;
        Descripcion = string.IsNullOrWhiteSpace(datos.Descripcion) ? null : datos.Descripcion.Trim();
        TipoDescuento = datos.TipoDescuento;
        Valor = datos.Valor;
        VigenteDesde = datos.VigenteDesde;
        VigenteHasta = datos.VigenteHasta;
        DirigidaA = datos.DirigidaA;
        Activa = datos.Activa;

        // Las sedes que siguen no se tocan (EF no las borra y vuelve a crear).
        _locales.RemoveAll(l => !sedes.Contains(l.LocalId));
        foreach (var localId in sedes.Where(id => _locales.All(l => l.LocalId != id)))
        {
            _locales.Add(new PromocionLocal(Id, localId));
        }
    }

    /// <summary>
    /// RN-141: apagada gana a vencida, y vencida a programada. El primer y el último día cuentan (como en RN-55).
    /// Estático para que las lecturas lo usen sin cargar la entidad.
    /// </summary>
    public static SituacionPromocion Situacion(bool activa, DateOnly desde, DateOnly? hasta, DateOnly hoy)
    {
        if (!activa)
        {
            return SituacionPromocion.Inactiva;
        }

        if (hasta < hoy)
        {
            return SituacionPromocion.Vencida;
        }

        return desde > hoy ? SituacionPromocion.Programada : SituacionPromocion.Vigente;
    }

    /// <summary>
    /// RN-55: por qué NO se puede aplicar a un pedido de esa sede, hoy (Lima) y con ese cliente; null si se puede.
    /// tipoCliente es el del cliente asociado al pedido (null: sin cliente).
    /// </summary>
    public string? MotivoNoAplicable(Guid localId, DateOnly hoy, TipoCliente? tipoCliente)
    {
        if (!Activa)
        {
            return $"La promoción \"{Nombre}\" está desactivada.";
        }

        if (hoy < VigenteDesde)
        {
            return $"La promoción \"{Nombre}\" empieza el {Fecha(VigenteDesde)}.";
        }

        if (VigenteHasta is { } hasta && hoy > hasta)
        {
            return $"La promoción \"{Nombre}\" venció el {Fecha(hasta)}.";
        }

        if (_locales.All(l => l.LocalId != localId))
        {
            return $"La promoción \"{Nombre}\" no aplica en esta sede.";
        }

        return PublicoAdmite(DirigidaA, tipoCliente) ? null : MotivoPublico(Nombre, DirigidaA);
    }

    /// <summary>RN-55: si un pedido con ese cliente (null: sin cliente) calza con el público.</summary>
    public static bool PublicoAdmite(PublicoPromocion publico, TipoCliente? tipoCliente) => publico switch
    {
        PublicoPromocion.Todos => true,
        PublicoPromocion.Clientes => tipoCliente is not null,
        PublicoPromocion.Colaboradores => tipoCliente == TipoCliente.Colaborador,
        _ => false,
    };

    public static string MotivoPublico(string nombre, PublicoPromocion publico) => publico == PublicoPromocion.Colaboradores
        ? $"La promoción \"{nombre}\" es solo para colaboradores: asocia al pedido un cliente de tipo Colaborador."
        : $"La promoción \"{nombre}\" es para clientes registrados: asocia un cliente al pedido.";

    /// <summary>
    /// RN-105: el descuento para un subtotal. Porcentaje redondeado a 2 decimales (mitad hacia arriba); monto fijo con
    /// tope en el subtotal, para que el total nunca sea negativo.
    /// </summary>
    public static decimal Calcular(TipoDescuento tipo, decimal valor, decimal subtotal) => tipo switch
    {
        TipoDescuento.Porcentaje => decimal.Round(subtotal * valor / 100m, 2, MidpointRounding.AwayFromZero),
        _ => Math.Min(valor, subtotal),
    };

    private static void ValidarValor(TipoDescuento tipo, decimal valor)
    {
        if (valor <= 0)
        {
            throw new ReglaDominioException("El valor de la promoción debe ser mayor que 0.");
        }

        if (decimal.Round(valor, 2) != valor)
        {
            throw new ReglaDominioException("El valor de la promoción admite como máximo 2 decimales.");
        }

        if (tipo == TipoDescuento.Porcentaje && valor > 100)
        {
            throw new ReglaDominioException("Un porcentaje no puede pasar de 100.");
        }
    }

    private static string Fecha(DateOnly fecha) => fecha.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}

/// <summary>En qué sede aplica una promoción. Parte del agregado Promocion; PK compuesta (PromocionId, LocalId).</summary>
public class PromocionLocal : IAuditable
{
    /// <summary>Para EF.</summary>
    private PromocionLocal()
    {
    }

    internal PromocionLocal(Guid promocionId, Guid localId)
    {
        PromocionId = promocionId;
        LocalId = localId;
    }

    public Guid PromocionId { get; private set; }

    public Guid LocalId { get; private set; }
    public Local Local { get; private set; } = null!;

    public DateTime CreadoEn { get; set; }

    public DateTime? ActualizadoEn { get; set; }
}
