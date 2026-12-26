namespace RestSistem.Domain.Seguridad;

/// <summary>
/// Catálogo de permisos: la ÚNICA fuente de verdad. Al arrancar, la tabla permisos se sincroniza
/// con esta lista. Para agregar un permiso: constante + entrada en <see cref="Catalogo"/>,
/// y luego usarlo en el código ([Authorize(Policy = Permisos.X)]).
/// Formato del código: "modulo.accion" en minúsculas.
/// </summary>
public static class Permisos
{
    // Acceso
    public const string LocalesGestionar = "locales.gestionar";
    public const string UsuariosGestionar = "usuarios.gestionar";
    public const string RolesGestionar = "roles.gestionar";

    // Carta
    public const string CartaGestionar = "carta.gestionar";
    public const string CartaDisponibilidad = "carta.disponibilidad";

    // Salón y pedidos
    public const string MesasGestionar = "mesas.gestionar";
    public const string PedidosCrear = "pedidos.crear";
    public const string PedidosVerTodos = "pedidos.ver_todos";
    public const string PedidosCancelar = "pedidos.cancelar";
    public const string PedidosAnularPlato = "pedidos.anular_plato";
    public const string PedidosAplicarDescuento = "pedidos.aplicar_descuento";
    public const string CocinaVer = "cocina.ver";
    public const string CocinaActualizar = "cocina.actualizar";
    public const string DeliveryGestionar = "delivery.gestionar";

    // Caja y comprobantes
    public const string CajaOperar = "caja.operar";
    public const string CajaVerCierres = "caja.ver_cierres";
    public const string PagosRegistrar = "pagos.registrar";
    public const string PagosAnular = "pagos.anular";
    public const string CuentasDividir = "cuentas.dividir";
    public const string ComprobantesEmitir = "comprobantes.emitir";
    public const string ComprobantesAnular = "comprobantes.anular";

    // Gestión
    public const string ReportesVer = "reportes.ver";

    // Clientes, promociones y reservas (Fase 2)
    public const string ClientesGestionar = "clientes.gestionar";
    public const string PromocionesGestionar = "promociones.gestionar";
    public const string PromocionesAplicar = "promociones.aplicar";
    public const string ReservasGestionar = "reservas.gestionar";

    // Inventario
    public const string InsumosGestionar = "insumos.gestionar";
    public const string InventarioOperar = "inventario.operar";

    public sealed record Definicion(string Codigo, string Modulo, string Descripcion);

    public static readonly IReadOnlyList<Definicion> Catalogo =
    [
        new(LocalesGestionar, "Acceso", "Crear y editar locales y sus funcionalidades"),
        new(UsuariosGestionar, "Acceso", "Crear usuarios y asignarlos a locales"),
        new(RolesGestionar, "Acceso", "Crear roles y elegir sus permisos"),
        new(CartaGestionar, "Carta", "Crear productos y decidir en qué sedes se muestran y a qué precio"),
        new(CartaDisponibilidad, "Carta", "Marcar productos como agotados en su local"),
        new(MesasGestionar, "Salón", "Crear y editar las mesas del local"),
        new(PedidosCrear, "Pedidos", "Tomar pedidos y agregar platos"),
        new(PedidosVerTodos, "Pedidos", "Ver los pedidos de todo el local, no solo los propios"),
        new(PedidosCancelar, "Pedidos", "Cancelar un pedido completo"),
        new(PedidosAnularPlato, "Pedidos", "Anular un plato ya enviado, indicando si se preparó"),
        new(PedidosAplicarDescuento, "Pedidos", "Aplicar descuentos a un pedido"),
        new(CocinaVer, "Cocina", "Ver la cola de cocina"),
        new(CocinaActualizar, "Cocina", "Cambiar el estado de los platos en preparación"),
        new(DeliveryGestionar, "Delivery", "Registrar y despachar pedidos de delivery"),
        new(CajaOperar, "Caja", "Abrir y cerrar su turno de caja"),
        new(CajaVerCierres, "Caja", "Ver los cierres de caja del local"),
        new(PagosRegistrar, "Caja", "Registrar pagos"),
        new(PagosAnular, "Caja", "Anular o ajustar un pago mal registrado (anular con su turno abierto; ajustar el método si ya cerró)"),
        new(CuentasDividir, "Caja", "Dividir la cuenta de un pedido"),
        new(ComprobantesEmitir, "Comprobantes", "Emitir notas de venta, boletas y facturas"),
        new(ComprobantesAnular, "Comprobantes", "Anular comprobantes emitidos"),
        new(ReportesVer, "Gestión", "Ver reportes de ventas del local"),
        new(ClientesGestionar, "Clientes", "Registrar, editar y anonimizar clientes y colaboradores (cartera de todas las sedes)"),
        new(PromocionesGestionar, "Promociones", "Crear y editar las promociones y elegir en qué sedes aplican"),
        new(PromocionesAplicar, "Promociones", "Aplicar o quitar una promoción vigente a un pedido de su local"),
        new(ReservasGestionar, "Reservas", "Registrar, confirmar, cancelar y atender las reservas de su local"),
        new(InsumosGestionar, "Inventario", "Crear insumos y armar las recetas de los productos (todas las sedes)"),
        new(InventarioOperar, "Inventario", "Ver el stock de su local y registrar compras, mermas y conteos"),
    ];
}