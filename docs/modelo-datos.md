# Modelo de datos: RestSistem

> Estado: **v4.3** (v3 aprobada el 2026-12-06; v3.1 del 2026-12-11: diseño detallado de la Carta, ver §2; v3.2 del 2026-12-14: diseño detallado de Salón y pedidos, ver §3; v3.3 del 2026-12-14: Cocina, tiempos del plato en `pedido_detalles`; v3.4 del 2026-12-15: Delivery, `entregas` con `motivo_fallo` y estado `Cancelada`; v3.5 del 2026-12-15: Caja, turnos, cuentas y pagos; v3.6 del 2026-12-15: Comprobantes, series por local y tipo, `descuento` global y bitácora con `operacion` y `resultado`; v3.7 del 2026-12-15: caché DNI/RUC con vigencia y upsert; v3.8 del 2026-12-16: Fase 2, `clientes` con consentimiento y anonimización, ver §6; v3.9 del 2026-12-16: `promociones`, `promocion_locales` y cliente y promoción congelada en `pedidos`; v4.0 del 2026-12-16: `reservas` con restricción de exclusión por mesa y horario; v4.1 del 2026-12-16: `roles.codigo` y reparto de permisos nuevos a los roles base; v4.2 del 2026-12-19: `empresa` emisora única y emisor congelado en `comprobantes`, ver §4; v4.3 del 2026-12-25: Inventario, ver §7). Cualquier cambio de tabla se refleja aquí antes de programarlo. Incluye: varios locales, permisos, carta por sede, cuenta dividida,
> comprobantes con SUNAT (vía proveedor) y consulta de DNI/RUC.
> Contexto: empresa con varios locales en Perú (boleta/factura SUNAT, IGV 18 %, Yape/Plin, delivery con terceros como InDrive).

Todas las tablas tienen `id uuid PK` (Guid v7), `creado_en timestamptz` y `actualizado_en timestamptz NULL` (heredadas de `Entidad`).
Nombres en `snake_case`. Enums guardados como `varchar`. Dinero siempre en `numeric(10,2)`.
✅ = ya existe · 🆕 = fase 1 · 🔮 = fase 2

## Mapa por módulos (25 tablas en fase 1 + 4 en fase 2)

```
ACCESO            CARTA                 SALÓN Y PEDIDOS            CAJA Y COMPROBANTES          SERVICIOS EXTERNOS
──────────        ─────────────         ──────────────────         ────────────────────         ──────────────────
locales           categorias ✅         mesas                      turnos_caja                  documentos_consultados
usuarios ✅       productos             pedidos                    cuentas                      comprobante_envios
refresh_tokens ✅ producto_locales      pedido_detalles            cuenta_items
roles                                   contadores_pedido          pagos                        FASE 2 🔮
permisos                                entregas                   series_comprobante           clientes, promociones,
rol_permisos                                                       comprobantes                 promocion_locales,
usuario_locales                                                    comprobante_detalles         reservas
                                                                   empresa (v4.2)
```

## Diagrama de relaciones

```mermaid
erDiagram
    locales ||--o{ usuario_locales : ""
    usuarios ||--o{ usuario_locales : ""
    roles ||--o{ usuario_locales : ""
    roles ||--o{ rol_permisos : ""
    permisos ||--o{ rol_permisos : ""
    usuarios ||--o{ refresh_tokens : ""

    categorias ||--o{ productos : ""
    productos ||--o{ producto_locales : "se ofrece en"
    locales ||--o{ producto_locales : ""

    locales ||--o{ mesas : ""
    locales ||--o{ pedidos : ""
    locales ||--o{ contadores_pedido : ""
    mesas |o--o{ pedidos : ""
    usuarios ||--o{ pedidos : "mesero"
    pedidos ||--|{ pedido_detalles : ""
    productos ||--o{ pedido_detalles : ""
    pedidos ||--o| entregas : "delivery"

    pedidos ||--|{ cuentas : "se divide en"
    cuentas ||--o{ cuenta_items : ""
    pedido_detalles ||--o{ cuenta_items : ""
    cuentas ||--o{ pagos : ""
    turnos_caja ||--o{ pagos : ""
    locales ||--o{ turnos_caja : ""
    cuentas ||--o{ comprobantes : ""
    comprobantes ||--|{ comprobante_detalles : ""
    comprobantes ||--o{ comprobante_envios : "envíos a SUNAT"
    locales ||--o{ series_comprobante : ""
```

---

## 1. Acceso: locales, personal y permisos

### 🆕 `locales`
| Columna | Tipo | Regla |
|---|---|---|
| nombre | varchar(100) | único |
| direccion | varchar(250) | también es la dirección del establecimiento en los comprobantes |
| telefono | varchar(20) NULL | |
| codigo_sunat | varchar(4) NULL | código de establecimiento anexo ante SUNAT |
| delivery_habilitado | boolean | funcionalidad activada o desactivada para este local |
| reservas_habilitadas | boolean | ídem (fase 2) |
| pantalla_cocina | boolean, `false` | RN-162: la cocina marca los platos en pantalla. Apagada, nacen `Listo` y la comanda solo se imprime |
| activo | boolean | borrado lógico |

`xmin` como versión (migración `ConcurrenciaFichas`, sin cambios en la tabla): el `PUT` la exige y responde 409 si cambió (RN-150).

### ✅ `usuarios` (con cambios)
| Columna | Tipo | Regla |
|---|---|---|
| nombre | varchar(100) | |
| email | varchar(150) | único |
| password_hash | text | |
| es_super_admin | boolean | 🆕 dueños: acceso total a todos los locales; se salta los permisos |
| activo | boolean | |
| ~~rol~~ | | ❌ **se elimina**: ahora el rol depende del local (ver `usuario_locales`) |

### ✅ `refresh_tokens`
usuario_id FK→usuarios (Cascade), token_hash varchar(64) único, expira_en, revocado_en NULL.
🆕 `local_id` FK→locales NULL: el local elegido en esa sesión.

### 🆕 `roles`
nombre varchar(50) único · descripcion varchar(200) NULL · es_sistema boolean (los roles base no se pueden borrar) ·
codigo varchar(50) NULL (v4.1, migración `AgregarCodigoRolBase`): identidad **estable** de un rol base (`administrador_local`,
`mesero`, `cocinero`, `cajero`), porque los dueños pueden renombrarlos. Único parcial `ux_roles_codigo`; CHECK
`ck_roles_codigo_sistema` (solo en roles `es_sistema`). La API no lo edita; `RolDto` lo muestra.
`xmin` como versión (migración `ConcurrenciaRol`, sin cambios en la tabla): `RolDto.Version` vuelve en el `PUT`; cambiar solo
`rol_permisos` también la mueve (RN-148).

### 🆕 `permisos` (catálogo fijo, sembrado desde el código)
codigo varchar(60) único · modulo varchar(40) · descripcion varchar(200).

Catálogo inicial: `locales.gestionar`, `usuarios.gestionar`, `roles.gestionar`,
`carta.gestionar` (crear productos, elegir en qué sedes se muestran y a qué precio), `carta.disponibilidad` (marcar "agotado hoy" en su local),
`mesas.gestionar`, `pedidos.crear`, `pedidos.ver_todos`, `pedidos.cancelar` (el pedido completo), `pedidos.anular_plato`, `pedidos.aplicar_descuento`,
`cocina.ver`, `cocina.actualizar`, `delivery.gestionar`, `caja.operar`, `caja.ver_cierres`, `pagos.registrar`, `cuentas.dividir`,
`comprobantes.emitir`, `comprobantes.anular`, `reportes.ver`. Fase 2: `clientes.gestionar`, `promociones.gestionar`,
`promociones.aplicar`, `reservas.gestionar`. Inventario: `insumos.gestionar` (solo dueños) e `inventario.operar`.

**Siembra (RN-14 y RN-112):** en cada arranque, la tabla `permisos` se sincroniza con `Permisos.Catalogo`. Los roles base solo
se crean si no hay roles, **pero** un permiso que aparece por primera vez se agrega, en ese mismo arranque y **una sola vez**, a
los roles base (por `codigo`) que lo traen en `SemillaSeguridad.RolesBase`. Si después un dueño se lo quita, queda quitado. Los
roles propios nunca reciben permisos solos. Un rol base sin `codigo` (renombrado antes de la migración) se avisa en el log.

### 🆕 `rol_permisos`
rol_id FK (Cascade) + permiso_id FK (Cascade). **PK compuesta** (rol_id, permiso_id).

### 🆕 `usuario_locales`
usuario_id FK (Cascade) · local_id FK (Restrict) · rol_id FK (Restrict) · activo boolean.
**PK compuesta** (usuario_id, local_id): **un rol por local**; roles distintos en locales distintos.

---

## 2. La carta

> **Quién y qué.** Que un producto *se muestre* en una sede es un **dato** (`producto_locales`).
> Quién puede *cambiar* ese dato es un **permiso** (`carta.gestionar`, que en la práctica tendrán solo los dueños o un rol central).
> El personal del local solo tiene `carta.disponibilidad`: puede marcar "agotado hoy", pero no puede cambiar precios ni sacar el producto de la carta.

### ✅ `categorias`: global
nombre varchar(80) único · descripcion varchar(300) NULL · orden int · activa boolean.
🆕 v3.1: `DELETE` responde **409** si la categoría tiene productos (activos o no); hay que moverlos o desactivarla.

### 🆕 `productos`: global (el catálogo maestro)
| Columna | Tipo | Regla |
|---|---|---|
| categoria_id | uuid FK→categorias | Restrict; la categoría debe estar activa (422) |
| nombre | varchar(100) | único (sin distinguir mayúsculas) |
| descripcion | varchar(500) NULL | |
| precio_base | numeric(10,2) | > 0; precio sugerido al publicarlo en una sede |
| requiere_cocina | boolean | `false` para lo que no se prepara (bebidas embotelladas) |
| activo | boolean | borrado lógico (retirado de **todas** las sedes) |

`xmin` como versión (migración `ConcurrenciaFichas`, sin cambios en la tabla): el `PUT` la exige y responde 409 si cambió (RN-150).

### 🆕 `producto_locales`: en qué sede se muestra cada producto y a qué precio
| Columna | Tipo | Regla |
|---|---|---|
| producto_id | uuid FK→productos | Cascade |
| local_id | uuid FK→locales | Cascade |
| precio | numeric(10,2) | > 0; puede diferir entre sedes; si no se indica al publicar, toma `precio_base` |
| visible | boolean | si se muestra en la carta de esa sede (lo controlan los dueños) |
| agotado_el | date NULL | 🆕 v3.1 (reemplaza a `disponible boolean`): "agotado hoy" si es igual a la fecha de hoy en America/Lima; al día siguiente vuelve solo, sin procesos programados (lo controla el local) |

**PK compuesta** (producto_id, local_id). Si no hay fila, el producto no existe en esa sede.
El precio se guarda contra lo que se veía (RN-151): el `PUT` lleva en `anterior` el precio y la visibilidad mostrados (null si no estaba
publicado) y responde 409 si ya no son esos. Sin `xmin`: `agotado_el` vive en esta fila y lo marca la cocina. `precio` y `visible` son tokens de concurrencia en EF.
Índice en `local_id` (la carta se consulta por sede y la PK empieza por `producto_id`).
Solo se publica un producto activo en un local activo (422). La carta de una sede muestra lo que cumple
`visible ∧ productos.activo ∧ categorias.activa`, ordenado por `categorias.orden` y nombre.

---

## 3. Salón, pedidos, cocina y delivery

### 🆕 `mesas`
local_id FK (Restrict) · numero int (**único por local**, 409; otro local puede repetirlo) · capacidad int > 0 · zona varchar(50) NULL · activa boolean.
El estado libre/ocupada **no se guarda**: una mesa está ocupada si tiene un pedido `Abierto` o `PorCobrar`.
🆕 v3.2: sin `DELETE`; una mesa se desactiva. Todo se filtra por el local de la sesión.
`xmin` como versión (migración `ConcurrenciaFichas`, sin cambios en la tabla): el `PUT` la exige y responde 409 si cambió (RN-150).

### 🆕 `pedidos`
| Columna | Tipo | Regla |
|---|---|---|
| local_id | uuid FK→locales | Restrict |
| fecha | date | 🆕 v3.2: fecha de Lima en que se abrió |
| numero | int | 🆕 v3.2: **por local y por día** (#1, #2…); sale de `contadores_pedido`. Único (local_id, fecha, numero) |
| tipo | varchar(20) | `Salon` / `ParaLlevar` / `Delivery` |
| mesa_id | uuid FK→mesas NULL | obligatorio si tipo = Salon (CHECK) |
| mesero_id | uuid FK→usuarios | Restrict |
| estado | varchar(20) | `Abierto → PorCobrar → Pagado` · `Cancelado` |
| modo_division | varchar(20) | `Unica` / `PorItems` / `PartesIguales` / `Montos` (default `Unica`) |
| descuento | numeric(10,2) | default 0; requiere el permiso `pedidos.aplicar_descuento` |
| observaciones | varchar(300) NULL | |
| cerrado_en | timestamptz NULL | |
| motivo_cancelacion | varchar(200) NULL | obligatorio si está Cancelado (CHECK) |
| cliente_id / promocion_id | uuid NULL | 🔮 fase 2 (no se crean aún) |
| turno_apertura_id | uuid FK→turnos_caja NULL | 🆕 (2026-12-25, migración `AgregarCajaDeAperturaAlPedido`) Restrict, con índice. La caja de referencia (RN-153): la propia de quien abre el pedido o, si no, la abierta más reciente del local. Obligatoria en los nuevos; NULL solo en los anteriores, que no se rellenan |

El total no se guarda: `SUM(cantidad × precio_unitario)` de los platos **no cancelados** `− descuento`.

🆕 v3.2, reglas:
- **Una mesa, un pedido abierto:** índice único parcial `(mesa_id) WHERE estado IN ('Abierto','PorCobrar')` → 409. El servicio lo comprueba, pero solo la BD lo garantiza ante dos meseros simultáneos.
- La mesa debe ser del local de la sesión (404) y estar activa (422).
- `POST /api/pedidos` acepta `Salon` y `ParaLlevar`; `Delivery` → 422 (se crea con su entrega).
- Se puede abrir un pedido de salón **sin platos** (la mesa queda ocupada); pedir la cuenta exige al menos un plato no cancelado (422).
- Solo se agregan platos en `Abierto`. El descuento es ≥ 0 y no supera el subtotal (422).
- Cancelar el pedido cancela sus platos no entregados y libera la mesa.
- 🆕 **Caja abierta (RN-152, 2026-12-25):** ningún pedido nuevo (salón, para llevar, delivery o llegada de reserva) sin al menos una caja abierta en el local → 422. Los ya abiertos siguen. `GET /api/caja/estado` le dice a cualquier sesión si la hay (CU-68).
- Sin `pedidos.ver_todos`, el usuario ve solo los pedidos donde es mesero (los ajenos → 404).
- **Ediciones simultáneas (RN-73, 2026-12-14):** concurrencia optimista con `xmin`, la columna de sistema de PostgreSQL (no se crea: la migración `ConcurrenciaPedido` es vacía en SQL). Todo cambio al pedido **o a sus platos** actualiza la fila de `pedidos` y el `UPDATE` exige el `xmin` leído; si otro guardó antes → 409 y no se guarda nada. Los platos solo se modifican con su pedido cargado.

### 🆕 `contadores_pedido` (v3.2)
local_id FK (Cascade) · fecha date · ultimo int. **PK compuesta** (local_id, fecha).
El número se obtiene con un upsert atómico: `INSERT … ON CONFLICT (local_id, fecha) DO UPDATE SET ultimo = contadores_pedido.ultimo + 1 RETURNING ultimo`.

### 🆕 `pedido_detalles`: también es la cola de cocina
| Columna | Tipo | Regla |
|---|---|---|
| pedido_id | uuid FK→pedidos | Cascade |
| producto_id | uuid FK→productos | Restrict |
| cantidad | int | > 0 |
| precio_unitario | numeric(10,2) | ⭐ **snapshot** de `producto_locales.precio` al momento de pedir |
| nota | varchar(200) NULL | "sin cebolla" |
| estado_cocina | varchar(20) | `Pendiente → EnPreparacion → Listo → Entregado` · `Cancelado` |
| iniciado_en | timestamptz NULL | 🆕 v3.3: cuándo cocina lo empezó (NULL si saltó a Listo o no requiere cocina) |
| listo_en | timestamptz NULL | |
| entregado_en | timestamptz NULL | 🆕 v3.3: cuándo el mesero lo entregó |
| motivo_cancelacion | varchar(200) NULL | Obligatorio al anular un plato (RN-161) |

🆕 v3.2: un plato de un producto con `requiere_cocina = false` nace `Listo`. El producto debe estar publicado, visible, activo, con su categoría activa y no agotado hoy en el local (422).
**Anular un plato (RN-161, cambia RN-71):** todo plato de un pedido ya se envió, así que en cualquier estado exige `pedidos.anular_plato` (Cajero y
Administrador de local), motivo y `preparado`. Preparado: sus insumos pasan a merma. Si no: vuelven al stock. `Entregado` no se anula (422). Cancelar el
pedido manda a merma todos sus platos, también los entregados.
**Sin pantalla de cocina (RN-162):** `locales.pantalla_cocina = false` hace nacer `Listo` a todos los platos. Al apagarla, los `Pendiente` y `EnPreparacion`
del local pasan a `Listo` en la misma transacción; la migración `AgregarEnvioACocina` hizo lo mismo con los que había.

🆕 v3.3, cocina:
- **Ciclo (RN-33), solo hacia adelante:** cocina (`cocina.actualizar`) hace `Pendiente → EnPreparacion → Listo` (puede saltar de `Pendiente` a `Listo`); el mesero (`pedidos.crear`) hace `Listo → Entregado`. No se retrocede: un error se corrige cancelando el plato. `Entregado` y `Cancelado` son finales (422).
- El estado del pedido no frena la cocina (un Para llevar se cobra antes de que salga la comida).
- Los cambios de estado pasan por el pedido (RN-73): editar a la vez el mismo pedido → 409.
- **La cola** son los platos `Pendiente` y `EnPreparacion` del local, por orden de llegada (`creado_en`); **el pase** son los `Listo`. Índice parcial `ix_pedido_detalles_en_curso (estado_cocina, creado_en) WHERE estado_cocina IN ('Pendiente','EnPreparacion','Listo')`.

### 🆕 `entregas`: delivery, 1:1 con pedidos de tipo Delivery
pedido_id FK **único** (Cascade) · direccion varchar(250) · referencia varchar(200) NULL · nombre_contacto varchar(100) ·
telefono_contacto varchar(20) · proveedor varchar(50) ("InDrive" por defecto) · costo_envio numeric(10,2) NULL ·
estado (`Pendiente → EnCamino → Entregado` · `Fallido` · `Cancelada`) · motivo_fallo varchar(200) NULL · despachado_en / entregado_en NULL.

🆕 v3.4 (2026-12-15, migración `AgregarEntregas`), reglas:
- **Parte del agregado `Pedido`:** la entrega nace con el pedido (`Pedido.AbrirDelivery`, `POST /api/delivery`) y solo cambia a través de él, así la concurrencia optimista del pedido (`xmin`, RN-73) también la cubre. Solo los pedidos `Delivery` tienen entrega, y todos la tienen. Se activa por sede: `locales.delivery_habilitado` (422 al registrar).
- **Ciclo (RN-74), solo hacia adelante:** `Pendiente → EnCamino` (despachar) `→ Entregado | Fallido`. `Pendiente → Cancelada` solo al cancelar el pedido. Los tres finales no cambian (422).
- **Despachar (RN-75, RN-76):** exige al menos un plato y todos los no cancelados `Listo` (422); al despachar, esos platos pasan a `Entregado` (salen del pase).
- **Despachado, los platos no cambian (RN-77):** con la entrega fuera de `Pendiente` no se agregan ni quitan platos (422); con `EnCamino` o `Entregado` tampoco se cancela el pedido. Tras un `Fallido` sí se puede cancelar.
- CHECK `ck_entregas_motivo_fallo`: motivo_fallo obligatorio si `Fallido` (RN-78). CHECK `ck_entregas_costo_envio`: `costo_envio >= 0`.
- **El costo de envío no suma al total del pedido** (RN-79): lo cobra el repartidor al cliente; es informativo.
- Sin índice extra: el panel (`GET /api/delivery`) parte de `pedidos` del local (`tipo = 'Delivery'`) y une por `pedido_id` (único).

---

## 4. Caja, cuenta dividida y comprobantes

### Cómo se divide una cuenta

**Todo pedido tiene al menos una cuenta.** "Pagar todo junto" es simplemente una sola cuenta. Así no hay dos caminos en el código.

```
Pedido #152 · total S/ 150 · modo PorItems
 ├─ Cuenta 1 "Ana"     S/ 50 ── pago Yape S/ 50      ── Boleta B001-124 (DNI)
 ├─ Cuenta 2 "Luis"    S/ 40 ── pago Efectivo S/ 40  ── Nota de venta NV01-88
 └─ Cuenta 3 "Empresa" S/ 60 ── pago Tarjeta S/ 30   ── Factura F001-12 (RUC)
                              └ pago Yape S/ 30
```

Modos: `Unica` (una cuenta por el total), `PorItems` (cada quien paga sus platos; se puede repartir una cantidad,
p. ej. 1 de 3 cervezas a cada uno), `PartesIguales` (total ÷ n) y `Montos` (montos libres que sumen el total).
Solo se divide un pedido `PorCobrar` (ya no se agregan platos) y solo se puede re-dividir si todavía no hay pagos.

### 🆕 `cuentas`
| Columna | Tipo | Regla |
|---|---|---|
| pedido_id | uuid FK→pedidos | Cascade |
| numero | smallint | único por pedido (1, 2, 3…) |
| etiqueta | varchar(50) NULL | "Ana", "Empresa" |
| monto | numeric(10,2) | ⭐ snapshot al dividir; la suma de las cuentas = total del pedido |
| estado | varchar(20) | `Pendiente` / `Pagada` |

### 🆕 `cuenta_items`: solo en el modo PorItems
cuenta_id FK (Cascade) · pedido_detalle_id FK (Restrict) · cantidad int > 0.
**PK compuesta** (cuenta_id, pedido_detalle_id). Regla: lo repartido de cada detalle no supera su cantidad.

### 🆕 `turnos_caja`
local_id FK · cajero_id FK (**un solo turno abierto por cajero**: índice único parcial `WHERE cerrado_en IS NULL`) ·
monto_inicial · cerrado_en NULL · monto_esperado / monto_declarado / diferencia NULL (⭐ snapshot al cerrar) · observaciones NULL.

🆕 2026-12-25, RN-152 a RN-154:
- **La última caja abierta del local no se cierra** con pedidos `Abierto` o `PorCobrar`, de cualquier día (422, dice cuáles). Se cobran, o un administrador los cancela con su motivo (CU-21). Las demás cajas sí se cierran.
- **Candado (`ICandadoCaja`):** abrir un pedido toma la fila del local con `FOR SHARE` y cerrar una caja con `FOR NO KEY UPDATE`, así no se cruzan. El `xmin` no basta: cada operación guarda filas distintas.
- **Atendido y cobrado:** el detalle del turno (`atendido`) y `GET /api/reportes/cajas` (CU-69) separan los pedidos que nacieron con el turno del dinero que entró en él. Es informativo: el cuadre no cambia (RN-44).

### 🆕 `pagos`
| Columna | Tipo | Regla |
|---|---|---|
| cuenta_id | uuid FK→cuentas | Restrict (una cuenta puede pagarse con varios métodos) |
| turno_caja_id | uuid FK→turnos_caja | Restrict |
| metodo | varchar(20) | `Efectivo` / `Tarjeta` / `Yape` / `Plin` / `Transferencia` |
| monto | numeric(10,2) | > 0 |
| referencia | varchar(100) NULL | número de operación |
| anulado_en | timestamptz NULL | 🆕 MVP (CU-62): cuándo se anuló |
| anulado_por_id | uuid FK→usuarios NULL | 🆕 MVP: quién lo anuló. Restrict |
| motivo_anulacion | varchar(200) NULL | 🆕 MVP: por qué. CHECK `ck_pagos_anulacion`: las tres anulado_* van juntas |

🆕 MVP (2026-12-19, migración `AgregarAnulacionDePagos`), anular un pago (CU-62, RN-124, RN-125):
- `POST /api/pedidos/{id}/pagos/{pagoId}/anular {motivo}` con el permiso `pagos.anular` (rol base Administrador de local).
- **Cuándo (RN-124, 422):** solo con el turno DEL PAGO abierto (un turno cerrado ya cuadró), si su cuenta no tiene un comprobante `Emitido` (primero se anula el comprobante) y si no se anuló antes.
- **Qué pasa (RN-125):** el pago **no se borra**; deja de contar en lo pagado y el saldo de su cuenta (vuelve a `Pendiente`), en el estado `Pagado` del pedido (vuelve a `PorCobrar` y ocupa su mesa: si otro pedido ya la ocupa → 409, RN-64), en "con pagos no se cancela", en el esperado y los totales por método del turno, y en los reportes. Toca el turno del pago (RN-86): anular y cerrar a la vez → 409.
- **Rastro:** con un pago anulado, la división del pedido ya no cambia (422) y cancelar el pedido no borra sus cuentas: borrarlas borraría el pago anulado (FK Restrict).

### 🆕 `ajustes_caja`: corregir el método de un pago de un turno ya cerrado (MVP, CU-64)
| Columna | Tipo | Regla |
|---|---|---|
| turno_caja_id | uuid FK→turnos_caja | Restrict. Turno ABIERTO donde se anota (no el del pago) |
| pago_id | uuid FK→pagos | Restrict. **Único** (`ux_ajustes_caja_pago`): un ajuste por pago (RN-130, 409) |
| metodo_origen | varchar(20) | copia del método del pago |
| metodo_destino | varchar(20) | el método correcto. CHECK `metodo_origen <> metodo_destino` |
| monto | numeric(10,2) | CHECK > 0 y ≤ monto del pago (lo valida el turno): todo el pago o una parte |
| motivo | varchar(200) | obligatorio |
| registrado_por_id | uuid FK→usuarios | Restrict. Quién lo hizo |

🆕 MVP (2026-12-19, migración `AgregarAjustesDeCaja`), reglas RN-129 a RN-132:
- `POST /api/pedidos/{id}/pagos/{pagoId}/ajuste {turnoCajaId?, metodo, monto, motivo}` con `pagos.anular` → 200 con las cuentas (el pago lleva su ajuste).
- **Cuándo:** solo si el turno del pago ya cerró (con el turno abierto se anula con CU-62) y el pago no está anulado (422).
- **Dónde se anota:** en un turno abierto del local; si no se indica `turnoCajaId`, el de quien ajusta (sin turno propio: 422; cerrado: 422; de otro local: 404). Es parte del agregado `TurnoCaja` y toca su `xmin` (RN-86).
- **Qué mueve:** solo el método (RN-131): el pedido y la cuenta siguen `Pagado`. En los reportes por método del día del pedido, origen −monto y destino +monto (siguen cuadrando, RN-98). **No** cambia el efectivo esperado ni los totales del turno donde se anota (ese día nadie movió dinero). El turno cerrado no se toca: su detalle muestra los ajustes posteriores a sus pagos.

🆕 v3.5 (2026-12-15, migración `AgregarCaja`), reglas de turnos, cuentas y pagos:
- **Agregados:** `cuentas`, `cuenta_items` y `pagos` son parte del agregado `Pedido` (cambian solo a través de él; RN-73 los protege: dos cobros a la misma cuenta a la vez → 409). `turnos_caja` es otro agregado con su propio `xmin` (RN-86): un pago nuevo toca su turno, así cerrar el turno mientras se guarda un cobro → 409 y el cuadre nunca omite un pago.
- **Turnos:** `observaciones` varchar(300); CHECK `monto_inicial >= 0`; único parcial `ux_turnos_caja_cajero_abierto` (cajero_id) WHERE cerrado_en IS NULL (409); índice (local_id, creado_en). Al cerrar: esperado = monto_inicial + Σ pagos en **Efectivo** del turno; diferencia = declarado − esperado (snapshot).
- **Cobrar:** solo un pedido `PorCobrar` (422). El pago va al turno abierto de quien cobra, en el local de la sesión (sin turno → 422). No supera el saldo de la cuenta (422); el vuelto no se guarda. Sin dividir, el primer pago crea la cuenta Unica. Con todas las cuentas `Pagada`, el pedido pasa a `Pagado` (cerrado_en) y la mesa queda libre.
- **Dividir:** `PartesIguales` redondea a céntimos y el residuo va a la última cuenta; `PorItems` reparte cada plato no cancelado completo y prorratea el descuento. Mientras haya cuentas, el total queda congelado (no hay descuento ni se quitan platos: 422; se deshace con `DELETE …/division` si no hay pagos). Una cuenta de monto 0 nace `Pagada`.
- **Con pagos (vigentes), el pedido no se cancela** (422). Un pago se anula con CU-62 (ver arriba).
- CHECKs: `cuentas.monto >= 0`, `cuenta_items.cantidad > 0`, `pagos.monto > 0`. `cuenta_items.pedido_detalle_id` Restrict; `pagos.cuenta_id` y `pagos.turno_caja_id` Restrict.

### 🆕 `empresa`: la empresa que emite (v4.2, una sola fila)
| Columna | Tipo | Regla |
|---|---|---|
| ruc | varchar(11) | 11 dígitos con su verificador (RN-92; CHECK `ck_empresa_ruc` de forma) |
| razon_social | varchar(200) | |
| nombre_comercial | varchar(100) NULL | el nombre del restaurante si difiere de la razón social |
| domicilio_fiscal | varchar(250) | |

- **Una sola empresa** (RN-128): un RUC emite para todas las sedes (las series siguen por local). `PUT /api/empresa` la crea
  la primera vez y después la actualiza; la BD lo garantiza con el índice único `ux_empresa_unica ON empresa ((true))`,
  escrito a mano en la migración `AgregarEmpresaYEmisorEnComprobantes`. La configuran los dueños (`locales.gestionar`).
- La dirección del establecimiento y su código de anexo SUNAT siguen en `locales` (`direccion`, `codigo_sunat`).

### 🆕 `series_comprobante`
local_id FK · tipo (`NotaVenta`/`Boleta`/`Factura`) · serie varchar(4) **única** (`NV01`, `B001`, `F001`) ·
ultimo_correlativo int (se incrementa de forma atómica con `UPDATE … RETURNING`).

### 🆕 `comprobantes`: documento inmutable, uno o más por **cuenta**
| Columna | Tipo | Regla |
|---|---|---|
| local_id | uuid FK→locales | |
| cuenta_id | uuid FK→cuentas | Restrict |
| tipo | varchar(20) | `NotaVenta` (interna, no va a SUNAT) / `Boleta` / `Factura` |
| serie + correlativo | varchar(4) + int | **únicos juntos** |
| cliente_tipo_doc | varchar(10) | `NINGUNO` / `DNI` / `RUC` / `CE` |
| cliente_num_doc | varchar(15) NULL | RUC obligatorio en una Factura (CHECK) |
| cliente_nombre | varchar(200) NULL | autocompletado desde `documentos_consultados` |
| cliente_direccion | varchar(250) NULL | |
| emisor_ruc / emisor_razon_social / emisor_nombre_comercial / emisor_domicilio_fiscal | varchar(11/200/100/250) NULL | ⭐ v4.2: copia de `empresa` al emitir (RN-127) |
| establecimiento_direccion / establecimiento_codigo | varchar(250/4) NULL | ⭐ v4.2: copia de `locales.direccion` y `codigo_sunat` al emitir |
| op_gravada / igv / total | numeric(10,2) | ⭐ snapshot (los precios de carta incluyen IGV) |
| estado | varchar(20) | `Emitido` / `Anulado` |
| motivo_anulacion | varchar(200) NULL | |
| estado_sunat | varchar(20) NULL | `Pendiente` / `Aceptado` / `Rechazado` (NULL en una NotaVenta) |
| entorno_sunat | varchar(10) NULL | `Beta` / `Produccion`: con qué entorno se emitió |
| enlace_pdf / hash | varchar NULL | los devuelve el proveedor |

Regla: **solo una boleta o factura vigente por cuenta** (índice único parcial en `cuenta_id WHERE tipo IN ('Boleta','Factura') AND estado = 'Emitido'`).
Las notas de venta pueden repetirse (reimpresión).

🆕 v3.6 (2026-12-15, migración `AgregarComprobantes`), reglas:
- **Series:** una por local y tipo (único `(local_id, tipo)`) y la serie no se repite en la empresa (único `serie`); 4 caracteres, Boleta con B y Factura con F. Las configuran los dueños (`locales.gestionar`).
- **Correlativo sin huecos:** el `UPDATE series_comprobante … RETURNING` y el `INSERT` del comprobante van en **la misma transacción** (la fila de la serie queda bloqueada hasta el COMMIT); si algo falla, el número no se pierde. Único `(serie, correlativo)`.
- **Emitir** solo para una cuenta `Pagada`. Una factura exige RUC y razón social (CHECK); una boleta de S/ 700 o más exige documento y nombre. Los montos: `op_gravada = total ÷ 1.18` redondeado, `igv = total − op_gravada`.
- **Líneas:** Unica copia los platos no cancelados; PorItems, los ítems de la cuenta; PartesIguales y Montos, una línea "Por consumo". 🆕 `descuento numeric(10,2)` = suma de líneas − total (descuento global: nunca una línea negativa).
- **SUNAT:** el comprobante se guarda ANTES de llamar al proveedor; sin respuesta queda `Pendiente` y se reenvía; un `Rechazado` se anula y se emite otro. Anular una boleta o factura aceptada comunica la baja. Implementación actual: `FacturacionFalsa` (`Sunat:Proveedor = Falso`, `Sunat:Entorno = Beta`).
- CHECKs: `ck_comprobantes_factura_ruc`, `ck_comprobantes_montos` (≥ 0), `ck_comprobantes_motivo_anulacion`; `comprobante_detalles.cantidad > 0`. `local_id` y `cuenta_id` Restrict; detalles y envíos Cascade. Índice `(local_id, creado_en)`.
- `enlace_pdf` varchar(500), `hash` varchar(100). `cliente_id` llega en 🔮 fase 2.
- 🆕 v4.2 (2026-12-19, migración `AgregarEmpresaYEmisorEnComprobantes`): **emisor congelado** (RN-127). Al emitir, el
  comprobante copia los datos de `empresa` y del local (establecimiento), leídos antes de la transacción del correlativo.
  Reimprimir muestra lo que se envió a SUNAT aunque la empresa o el local cambien después. Sin empresa configurada se emite
  igual y las columnas quedan NULL (también en los comprobantes anteriores a v4.2). `GET /api/pedidos/{id}/cuentas` lista,
  por cuenta, sus comprobantes vigentes (`Emitido`) para no ofrecer emitir otra boleta o factura (RN-45).

### 🆕 `comprobante_detalles`
comprobante_id FK (Cascade) · descripcion varchar(200) · cantidad int · precio_unitario · total. Es una **copia**: no cambia aunque cambie la carta.
En los modos `PartesIguales` y `Montos` lleva una sola línea: "Por consumo".

---

## 5. Servicios externos (SUNAT y consulta de documentos)

Ambos se integran **detrás de una interfaz** en Application, con la implementación en Infrastructure (igual que `ITokenService`):

```
Application                            Infrastructure
IFacturacionElectronica  ◀───────────  ProveedorOseFacturacion (HTTP, entorno Beta o Producción según configuración)
                         ◀───────────  FacturacionFalsa        (desarrollo y tests: no sale a internet)
IConsultaDocumentos      ◀───────────  ApiConsultaDocumentos   (HTTP a un proveedor que consulta RENIEC y SUNAT)
```

### 🆕 `comprobante_envios`: bitácora de cada intento de envío a SUNAT
comprobante_id FK (Cascade) · intento smallint (único con comprobante_id) · 🆕 operacion (`Emision`/`Baja`) · 🆕 resultado (`Aceptado`/`Rechazado`/NULL = sin respuesta) · entorno (`Beta`/`Produccion`) · codigo_respuesta varchar(10) NULL ·
mensaje varchar(500) NULL · solicitud jsonb · respuesta jsonb · enviado_en.
Sirve para depurar rechazos y reintentar sin perder la historia.

### 🆕 `documentos_consultados`: caché de consultas DNI/RUC
| Columna | Tipo | Regla |
|---|---|---|
| tipo_doc | varchar(10) | `DNI` / `RUC` |
| numero | varchar(15) | **único junto** con tipo_doc |
| nombre | varchar(200) | nombre completo (DNI) o razón social (RUC) |
| direccion | varchar(250) NULL | domicilio fiscal (RUC) |
| estado / condicion | varchar(20) NULL | RUC: `ACTIVO` / `HABIDO` (una factura a un RUC no habido es un problema) |
| consultado_en | timestamptz | se vuelve a consultar si tiene más de N días (RUC) |

Evita pagar o consultar dos veces el mismo documento y acelera la caja. Guarda **solo** lo necesario para emitir comprobantes (Ley 29733 de protección de datos personales).

🆕 v3.7 (2026-12-15, migración `AgregarDocumentosConsultados`), reglas:
- Único `ux_documentos_consultados_documento (tipo_doc, numero)`; CHECK `tipo_doc IN ('DNI','RUC')`. Sin FK: la caché es global (sirve a todos los locales).
- **Vigencia** (configurable en `ConsultaDocumentos`): DNI 365 días, RUC 7 días. Vencida, se vuelve a consultar y se actualiza la misma fila.
- **Upsert atómico** (`INSERT … ON CONFLICT (tipo_doc, numero) DO UPDATE`): dos consultas simultáneas del mismo documento no chocan; se conservan `id` y `creado_en`.
- **Datos mínimos:** de un DNI solo el nombre (sin dirección, estado ni condición). Un RUC se valida con su dígito verificador (módulo 11) antes de consultar.
- **Proveedor caído:** se devuelve la consulta vencida marcada `desactualizado`; sin nada guardado, 503. Un documento que no existe (404) no se guarda.
- **Al emitir** con DNI o RUC y sin nombre (o una factura sin dirección), se autocompleta desde la consulta, ANTES de la transacción del correlativo. DNI inexistente sin nombre: 422; consulta caída: se sigue sin completar y decide la regla del comprobante.
- Implementación actual: `ConsultaDocumentosFalsa` (`ConsultaDocumentos:Proveedor = Falso`).

---

## 6. 🔮 Fase 2: clientes, promociones y reservas

- ✅ `clientes` (v3.8, migración `AgregarClientes`): cartera **global**, sin `local_id` (el mismo cliente en todas las sedes).

  | Columna | Tipo | Notas |
  |---|---|---|
  | id | uuid PK | Guid v7 |
  | tipo | varchar(20) | `Cliente` / `Colaborador` |
  | tipo_doc | varchar(10) NULL | `DNI` / `RUC` / `CE`; NULL = sin documento |
  | num_doc | varchar(15) NULL | formato según su tipo (RUC con verificador) |
  | nombres | varchar(200) | con DNI/RUC y sin nombre, se completa con la consulta (RN-102) |
  | telefono, email | varchar(20) / varchar(150) NULL | teléfono sin espacios, guiones ni paréntesis (RN-143); email en minúsculas |
  | fecha_nacimiento | date NULL | solo con consentimiento (RN-99) |
  | acepta_promociones | boolean | `false` por defecto; solo se marca a pedido del cliente |
  | consentimiento_en | timestamptz NULL | cuándo aceptó (RN-99) |
  | anonimizado_en | timestamptz NULL | supresión de datos (RN-101); no vuelve atrás |
  | usuario_id | uuid NULL FK → usuarios (SET NULL) | solo un `Colaborador` (RN-100) |
  | creado_en, actualizado_en | timestamptz | auditoría |

  - Concurrencia: `xmin` (columna de sistema) es la `version` de la ficha; el PUT la exige y responde 409 si cambió (RN-142, migración `ConcurrenciaCliente`, sin cambios en la tabla).
  - Índices únicos parciales: `ux_clientes_documento` (tipo_doc, num_doc) `WHERE num_doc IS NOT NULL` (RN-54) y `ux_clientes_usuario` (usuario_id) `WHERE usuario_id IS NOT NULL` (RN-100). Ambos responden 409.
  - CHECK: `ck_clientes_usuario_colaborador` (usuario_id solo en un colaborador), `ck_clientes_consentimiento` (aceptar promociones exige `consentimiento_en`; sin aceptarlas no hay `fecha_nacimiento`) y `ck_clientes_documento` (tipo y número van juntos).
  - **Ley 29733:** un cliente no se borra; se **anonimiza** (`POST /api/clientes/{id}/anonimizar`). El nombre pasa a "Cliente anonimizado" y se vacían el documento, el contacto, la fecha de nacimiento, el consentimiento y el usuario. La fila queda para que pedidos, comprobantes y reservas sigan cuadrando, y el documento queda libre.
  - Búsqueda por nombre con `ILIKE` sin índice (la tabla es chica); si crece, `pg_trgm`.
- ✅ `promociones` (v3.9, migración `AgregarPromociones`): catálogo **global** de los dueños (`promociones.gestionar`), sin `local_id`.

  | Columna | Tipo | Notas |
  |---|---|---|
  | id | uuid PK | Guid v7 |
  | nombre | varchar(100) | |
  | descripcion | varchar(300) NULL | |
  | tipo_descuento | varchar(20) | `Porcentaje` / `MontoFijo` |
  | valor | numeric(10,2) | > 0; un porcentaje, hasta 100 (`ck_promociones_valor`) |
  | vigente_desde, vigente_hasta | date, date NULL | calendario de **Lima**, ambas incluidas; sin hasta = no vence (`ck_promociones_vigencia`) |
  | dirigida_a | varchar(20) | `Todos` / `Clientes` (cualquier cliente registrado) / `Colaboradores` |
  | activa | boolean | |
  | creado_en, actualizado_en | timestamptz | auditoría |

  Índice (activa, vigente_desde). Una promoción usada por un pedido no se borra (FK Restrict, 409): se desactiva (RN-107).
- ✅ `promocion_locales`: PK (promocion_id, local_id). FK a promociones Cascade y a locales Restrict. Al menos una sede por promoción. Cambiar solo las sedes también mueve la `version` (`xmin`) de la promoción, que el PUT exige (RN-150).
- ✅ `pedidos` gana (todas NULL): `cliente_id` FK → clientes (Restrict), `promocion_id` FK → promociones (Restrict) y la **copia congelada** de la promoción `promocion_tipo`, `promocion_valor` y `promocion_publico` (RN-105; CHECK `ck_pedidos_promocion`: las cuatro van juntas).
  - La promoción **calcula** `pedidos.descuento` (RN-104: una sola rebaja; un descuento manual quita la promoción). Por eso cuentas, comprobantes y reportes no cambian.
  - Porcentaje: se recalcula al agregar o quitar platos (redondeo a 2 decimales, mitad hacia arriba). Monto fijo: tope en el subtotal.
  - `comprobantes.cliente_id` **no** se agrega: se llega por comprobante → cuenta → pedido → cliente.
- ✅ `reservas` (v4.0, migración `AgregarReservas`): la agenda de cada sede (`reservas.gestionar`), solo si `locales.reservas_habilitadas` (RN-56).

  | Columna | Tipo | Notas |
  |---|---|---|
  | id | uuid PK | Guid v7 |
  | local_id | uuid FK → locales (Restrict) | |
  | cliente_id | uuid FK → clientes (Restrict) | obligatorio; no anonimizado al reservar |
  | mesa_id | uuid NULL FK → mesas (Restrict) | opcional: se asigna después o al llegar |
  | inicio, fin | timestamptz | UTC; la API habla en fecha y hora de **Lima**. `[inicio, fin)`, por defecto 120 min (`Reservas:DuracionMinutos`), de 30 a 360 |
  | personas | int | 1 a 50 y, con mesa, no más que su capacidad |
  | estado | varchar(20) | `Pendiente` → `Confirmada` → `Atendida` · `Cancelada` · `NoAsistio` (RN-109) |
  | nota | varchar(300) NULL | pasa a las observaciones del pedido al llegar |
  | motivo_cancelacion | varchar(200) NULL | solo en `Cancelada` |
  | pedido_id | uuid NULL FK → pedidos (Restrict) | el pedido que abrió la llegada (RN-111) |
  | creado_en, actualizado_en | timestamptz | auditoría |
  | xmin (sistema) | xid | concurrencia optimista, como `pedidos`; viaja como `version` y el PUT la exige (RN-144) |

  - **RN-108:** restricción de exclusión `ex_reservas_mesa_horario`: `EXCLUDE USING gist (mesa_id WITH =, tstzrange(inicio, fin, '[)') WITH &&) WHERE (mesa_id IS NOT NULL AND estado IN ('Pendiente','Confirmada'))`. Requiere la extensión `btree_gist`. Se escribe a mano en la migración, porque EF no sabe declararla, y su violación (23P01) responde 409.
  - CHECKs: `ck_reservas_personas`, `ck_reservas_rango` (fin > inicio), `ck_reservas_motivo` y `ck_reservas_atendida_con_pedido` ((estado = 'Atendida') = (pedido_id IS NOT NULL)).
  - Índice (local_id, inicio) para la agenda del día.
  - **Llegada:** abre el pedido de Salón en la mesa, con el cliente, en el mismo `SaveChanges` que deja la reserva `Atendida`. Solo desde el día de la reserva, en fecha de Lima (RN-145).

Solo agregan tablas nuevas y columnas NULL. ✅ Fase 2 completa. Se pueden incorporar después sin romper nada.

---

## 7. Inventario (v4.3, migración `AgregarInventario`)

El **insumo** es global, como el producto; su **stock** es de cada sede. Cantidades en `numeric(14,3)`, siempre en la unidad del insumo.

- ✅ `insumos`: nombre varchar(100) único · unidad (`Gramo`, `Mililitro`, `Unidad`) · activo · `xmin` como versión. La unidad no
  cambia si el insumo ya está en una receta o tiene movimientos (422): las cantidades guardadas pasarían a significar otra cosa.
- ✅ `insumo_locales`: **PK compuesta** (insumo_id, local_id), ambas Restrict · stock numeric(14,3) · stock_minimo ≥ 0 · costo numeric(14,6) ≥ 0.
  Sin fila, el stock es 0. El stock **puede ser negativo** (RN-157): una venta no se frena porque falte registrar una compra.
  Sin `xmin`: los cambios se ponen en fila con `SELECT … ORDER BY insumo_id FOR UPDATE` (`AlmacenDeExistencias`), para no darle un 409 al mozo.
- ✅ `receta_items`: **PK compuesta** (producto_id Cascade, insumo_id Restrict) · cantidad numeric(12,3) > 0. Cambiar la receta mueve la
  versión del producto. Una gaseosa es una receta de 1 unidad. Sin receta, el producto no descuenta nada.
- ✅ `movimientos_inventario` (RN-155), no se edita ni se borra: local_id · insumo_id · tipo (`Compra`, `Venta`, `Merma`, `Ajuste`, `Anulacion`) ·
  cantidad ≠ 0 con signo · stock_resultante · costo_unitario · motivo varchar(200) · usuario_id · pedido_detalle_id NULL (el plato que lo causó, con índice); todas las FK en Restrict. La suma de cantidades es
  el stock. Índices (local_id, creado_en) y (local_id, insumo_id, creado_en).

**Costo (RN-158):** promedio ponderado de las compras; con stock 0 o negativo vale el de la compra nueva.
**Descontar (RN-156):** solo `DescontadorDeRecetas`. Lo llama el envío a cocina (RN-160): cada plato deja su propia salida,
con `pedido_detalle_id`, en la misma transacción que guarda el pedido.
**Anular (RN-161):** se deshace lo que dicen los movimientos del plato, no su receta de hoy. Siempre una `Anulacion` (+) y, si estaba preparado, además una
`Merma` (−). Venta + Anulacion de un plato suma 0 cuando ya se anuló: no vuelve dos veces.

---

## Orden de construcción propuesto

1. **Locales + roles + permisos** (refactor de la autenticación; filtro global por local).
2. Carta: productos + producto_locales.
3. Mesas.
4. Pedidos + detalles + cocina + entregas.
5. Turnos de caja + cuentas (división) + pagos.
6. Comprobantes: nota de venta → boleta/factura con `FacturacionFalsa` → proveedor real en **Beta**.
7. Consulta DNI/RUC + caché.
8. 🔮 Fase 2: clientes → promociones → reservas.

## Decisiones pendientes (fuera del código)

- Elegir el proveedor OSE/PSE para SUNAT y el proveedor de consulta DNI/RUC (ambos requieren registro y token).
- Para producción: RUC habilitado como emisor electrónico y series registradas por local.
