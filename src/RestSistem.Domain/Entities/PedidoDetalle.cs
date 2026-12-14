using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// Un plato del pedido. También es la cola de cocina: no hay tabla aparte, se filtra por EstadoCocina.
/// Se crea solo desde <see cref="Pedido.AgregarDetalle"/>, que aplica las reglas del pedido.
/// </summary>
public class PedidoDetalle : Entidad
{
    public const int NotaMaxLength = 200;
    public const int MotivoMaxLength = 200;

    /// <summary>Para EF.</summary>
    private PedidoDetalle()
    {
    }

    internal PedidoDetalle(Guid productoId, int cantidad, decimal precioUnitario, string? nota, bool requiereCocina, DateTime ahora)
    {
        if (cantidad <= 0)
        {
            throw new ReglaDominioException("La cantidad debe ser mayor que cero.");
        }

        ProductoId = productoId;
        Cantidad = cantidad;
        PrecioUnitario = precioUnitario;
        Nota = nota;

        // RN-66: lo que no se prepara (una gaseosa) no entra a la cola: nace Listo.
        if (requiereCocina)
        {
            EstadoCocina = EstadoCocina.Pendiente;
        }
        else
        {
            EstadoCocina = EstadoCocina.Listo;
            ListoEn = ahora;
        }
    }

    public Guid PedidoId { get; private set; }
    public Pedido Pedido { get; private set; } = null!;

    public Guid ProductoId { get; private set; }
    public Producto Producto { get; private set; } = null!;

    public int Cantidad { get; private set; }

    /// <summary>RN-28: copia del precio de la sede al pedir. Si mañana cambia el precio, este pedido no cambia.</summary>
    public decimal PrecioUnitario { get; private set; }

    /// <summary>"Sin cebolla".</summary>
    public string? Nota { get; private set; }

    public EstadoCocina EstadoCocina { get; private set; }

    /// <summary>Cuándo cocina empezó a prepararlo. Null si nunca pasó por EnPreparacion (salto a Listo o sin cocina).</summary>
    public DateTime? IniciadoEn { get; private set; }

    public DateTime? ListoEn { get; private set; }

    /// <summary>Cuándo el mesero lo entregó (CU-43).</summary>
    public DateTime? EntregadoEn { get; private set; }

    /// <summary>Obligatorio si se cancela cuando cocina ya empezó (RN-71).</summary>
    public string? MotivoCancelacion { get; private set; }

    public bool EstaCancelado => EstadoCocina == EstadoCocina.Cancelado;

    /// <summary>Cantidad × precio. No se mapea: EF ignora las propiedades sin setter.</summary>
    public decimal Importe => Cantidad * PrecioUnitario;

    /// <summary>
    /// RN-33: cocina solo avanza. Pendiente → EnPreparacion → Listo, con salto Pendiente → Listo para lo que ya está armado.
    /// No se retrocede: un error se corrige cancelando el plato (CU-42). Entregar es aparte (<see cref="Entregar"/>).
    /// </summary>
    internal void CambiarEstadoCocina(EstadoCocina destino, DateTime ahora)
    {
        if (destino is not (EstadoCocina.EnPreparacion or EstadoCocina.Listo))
        {
            throw new ReglaDominioException("La cocina solo marca un plato EnPreparacion o Listo.");
        }

        var permitido = (EstadoCocina, destino) is
            (EstadoCocina.Pendiente, EstadoCocina.EnPreparacion) or
            (EstadoCocina.Pendiente, EstadoCocina.Listo) or
            (EstadoCocina.EnPreparacion, EstadoCocina.Listo);
        if (!permitido)
        {
            throw new ReglaDominioException(EstadoCocina switch
            {
                EstadoCocina.Cancelado => "El plato está cancelado: ya no se prepara.",
                EstadoCocina.Entregado => "El plato ya se entregó.",
                _ when EstadoCocina == destino => $"El plato ya está {destino}.",
                _ => $"Un plato {EstadoCocina} no puede volver a {destino}: el ciclo de cocina solo avanza.",
            });
        }

        if (destino == EstadoCocina.EnPreparacion)
        {
            IniciadoEn = ahora;
        }
        else
        {
            ListoEn = ahora;
        }

        EstadoCocina = destino;
    }

    /// <summary>RN-33: el mesero entrega lo que está Listo (CU-43). Después ya no se cancela (RN-71).</summary>
    internal void Entregar(DateTime ahora)
    {
        if (EstadoCocina != EstadoCocina.Listo)
        {
            throw new ReglaDominioException($"Solo se entrega un plato Listo (este está {EstadoCocina}).");
        }

        EstadoCocina = EstadoCocina.Entregado;
        EntregadoEn = ahora;
    }

    /// <summary>
    /// RN-71: un plato entregado ya se consumió y no se cancela. Si cocina ya lo empezó, hace falta un motivo
    /// (quién puede hacerlo es un permiso: lo decide el servicio, no la entidad).
    /// </summary>
    internal void Cancelar(string? motivo)
    {
        switch (EstadoCocina)
        {
            case EstadoCocina.Cancelado:
                throw new ReglaDominioException("El plato ya está cancelado.");
            case EstadoCocina.Entregado:
                throw new ReglaDominioException("Un plato entregado no se puede cancelar.");
            case EstadoCocina.EnPreparacion or EstadoCocina.Listo when string.IsNullOrWhiteSpace(motivo):
                throw new ReglaDominioException("El plato ya está en cocina: indica el motivo de la cancelación.");
        }

        EstadoCocina = EstadoCocina.Cancelado;
        MotivoCancelacion = string.IsNullOrWhiteSpace(motivo) ? null : motivo.Trim();
    }
}
