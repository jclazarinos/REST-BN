using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>Datos de contacto de una entrega: los que se piden al registrar el delivery y se pueden corregir mientras está Pendiente.</summary>
public sealed record DatosEntrega(string Direccion, string? Referencia, string NombreContacto, string TelefonoContacto);

/// <summary>
/// El despacho de un pedido Delivery con un repartidor externo (InDrive). Es parte del agregado <see cref="Pedido"/>
/// (1:1): nace con <see cref="Pedido.AbrirDelivery"/> y solo cambia a través del pedido, así la concurrencia
/// optimista del pedido (RN-73) también la protege. Custodia su propio ciclo (RN-74).
/// </summary>
public class Entrega : Entidad
{
    public const int DireccionMaxLength = 250;
    public const int ReferenciaMaxLength = 200;
    public const int NombreContactoMaxLength = 100;
    public const int TelefonoMaxLength = 20;
    public const int ProveedorMaxLength = 50;
    public const int MotivoMaxLength = 200;

    /// <summary>Proveedor por defecto si no se indica otro.</summary>
    public const string ProveedorPorDefecto = "InDrive";

    /// <summary>Para EF.</summary>
    private Entrega()
    {
    }

    internal Entrega(DatosEntrega datos, string? proveedor, decimal? costoEnvio)
    {
        AsignarContacto(datos);
        Proveedor = string.IsNullOrWhiteSpace(proveedor) ? ProveedorPorDefecto : proveedor.Trim();
        CostoEnvio = ValidarCosto(costoEnvio);
    }

    public Guid PedidoId { get; private set; }
    public Pedido Pedido { get; private set; } = null!;

    public string Direccion { get; private set; } = null!;

    /// <summary>"Puerta verde, frente al parque".</summary>
    public string? Referencia { get; private set; }

    public string NombreContacto { get; private set; } = null!;

    public string TelefonoContacto { get; private set; } = null!;

    public string Proveedor { get; private set; } = null!;

    /// <summary>RN-79: informativo. No suma al total del pedido: lo cobra el repartidor al cliente.</summary>
    public decimal? CostoEnvio { get; private set; }

    public EstadoEntrega Estado { get; private set; } = EstadoEntrega.Pendiente;

    /// <summary>RN-78: obligatorio si está Fallido.</summary>
    public string? MotivoFallo { get; private set; }

    public DateTime? DespachadoEn { get; private set; }

    public DateTime? EntregadoEn { get; private set; }

    public bool EstaPendiente => Estado == EstadoEntrega.Pendiente;

    /// <summary>RN-74: Pendiente → EnCamino. El proveedor y el costo se pueden fijar ahora (el repartidor cotiza al llegar).</summary>
    internal void Despachar(string? proveedor, decimal? costoEnvio, DateTime ahora)
    {
        Exigir(EstadoEntrega.Pendiente, "despachar");

        if (!string.IsNullOrWhiteSpace(proveedor))
        {
            Proveedor = proveedor.Trim();
        }

        if (costoEnvio is not null)
        {
            CostoEnvio = ValidarCosto(costoEnvio);
        }

        Estado = EstadoEntrega.EnCamino;
        DespachadoEn = ahora;
    }

    /// <summary>RN-74: EnCamino → Entregado.</summary>
    internal void ConfirmarEntrega(DateTime ahora)
    {
        Exigir(EstadoEntrega.EnCamino, "confirmar");
        Estado = EstadoEntrega.Entregado;
        EntregadoEn = ahora;
    }

    /// <summary>RN-74 y RN-78: EnCamino → Fallido, con motivo. El momento queda en ActualizadoEn.</summary>
    internal void RegistrarFallo(string motivo)
    {
        Exigir(EstadoEntrega.EnCamino, "marcar como fallida");

        if (string.IsNullOrWhiteSpace(motivo))
        {
            throw new ReglaDominioException("Indica el motivo por el que no se pudo entregar.");
        }

        Estado = EstadoEntrega.Fallido;
        MotivoFallo = motivo.Trim();
    }

    /// <summary>RN-74: Pendiente → Cancelada. Solo la llama <see cref="Pedido.Cancelar"/>.</summary>
    internal void Cancelar()
    {
        Exigir(EstadoEntrega.Pendiente, "cancelar");
        Estado = EstadoEntrega.Cancelada;
    }

    /// <summary>CU-45: el cliente corrige la dirección o el teléfono antes de que salga el repartidor.</summary>
    internal void Corregir(DatosEntrega datos)
    {
        Exigir(EstadoEntrega.Pendiente, "corregir");
        AsignarContacto(datos);
    }

    private void Exigir(EstadoEntrega esperado, string accion)
    {
        if (Estado != esperado)
        {
            throw new ReglaDominioException(
                $"No se puede {accion} una entrega {Estado}: debe estar {esperado}.");
        }
    }

    private void AsignarContacto(DatosEntrega datos)
    {
        if (string.IsNullOrWhiteSpace(datos.Direccion) || string.IsNullOrWhiteSpace(datos.NombreContacto)
            || string.IsNullOrWhiteSpace(datos.TelefonoContacto))
        {
            throw new ReglaDominioException("La entrega necesita dirección, nombre y teléfono de contacto.");
        }

        Direccion = datos.Direccion.Trim();
        Referencia = string.IsNullOrWhiteSpace(datos.Referencia) ? null : datos.Referencia.Trim();
        NombreContacto = datos.NombreContacto.Trim();
        TelefonoContacto = datos.TelefonoContacto.Trim();
    }

    /// <summary>RN-79: opcional y nunca negativo (el request ya lo valida; la entidad no confía en eso).</summary>
    private static decimal? ValidarCosto(decimal? costo) =>
        costo < 0 ? throw new ReglaDominioException("El costo de envío no puede ser negativo.") : costo;
}
