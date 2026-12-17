---
name: venn-board
description: Diseña en el Venn Board (artefacto "Venn Board de módulos", tablero "RestSistem") cada módulo, caso de uso, regla de negocio, entidad y tabla ANTES de programarlo, y lo mantiene sincronizado con el código. Úsala al empezar un módulo o funcionalidad nueva, al cambiar una tabla o regla, al terminar de implementar algo (para marcarlo ✅) o cuando el usuario pida ver, revisar o actualizar el board.
argument-hint: "[disenar <módulo o funcionalidad> | sincronizar | revisar]"
---

# Venn Board: primero el board, después el código

El board es el mapa del sistema. **Nada se programa si antes no está en el board** (módulo, casos de uso, reglas,
entidades y tablas), y nada se da por terminado si el board no refleja lo implementado.

## Dónde vive

| Qué | Valor |
|---|---|
| Artefacto | "Venn Board de módulos", slug `f72b4375-38e7-47d6-b6fa-8ad6a589874c` |
| Tablero | `boards/restaurante` → `{ name, updatedAt, by, data: { v:2, modules[], rels[], seq{cu,rn,en,tb} } }` (~15 KB) |
| Elementos | **un documento por elemento**: `boards/restaurante/elementos/{id}` (~0,5 KB cada uno) |
| Herramientas | `db_get` / `db_query` para leer, `db_write` para escribir (con `ifVersion` si el documento ya existe) |

Formato v2 (desde 2026-12-14). Antes (v1) todos los elementos iban dentro de `data.elements` del tablero y cada
cambio reescribía ~80 KB; **ya no existe `data.elements` en `boards/restaurante`**: no lo vuelvas a escribir ahí.
La página guarda por diferencia y escucha la subcolección, así que lo que escribas aparece en vivo en el board abierto.

- **module**: `{id, name, color, desc, x, y, w, h}`. Ids `m_xxx` (`m_acc`, `m_car`, `m_sal`, `m_coc`, `m_del`, `m_caj`, `m_ext`, `m_f2`).
- **element** (común): `{id, type: cu|rn|en|tb, code, name, desc, x, y, mods[]}` + campos del Kanban `estado, ord, asig, prio, fecha, checks`.
  - `cu`: `actor, pre, flujo (un paso por línea), post`.
  - `rn`: `cat` ∈ Validación, Cálculo, Restricción, Autorización, Política, Derivación.
  - `en`: `attrs[{n,t,pk,fk,ref,req}]` + `fns[{n,d}]`. `tb`: solo `attrs`.
- **rel**: `{id, a, b, k: usa|aplica|valida|incluye|extiende|depende|er, card}`. Las FK de `attrs` (`fk:true, ref:<id>`) se dibujan solas: no dupliques con `er`.

## Convenciones del proyecto (respétalas siempre)

- **Ids legibles** por tipo: `cu_tomarPedido`, `rn_snapshot`, `en_pedido`, `tb_pedidos`. Nunca reutilices un id.
- **Códigos** `CU-NN`, `RN-NN`, `EN-NN`, `TB-NN`: el siguiente es `seq[tipo] + 1`, y actualiza `seq` en la misma escritura.
- **Estado de avance en `desc`**, primera frase: `✅ Implementado.` · `🆕 Fase 1.` · `🔮 Fase 2.` (lo que no está en código ni en `docs/modelo-datos.md` no lleva ninguno: es una propuesta).
- **Actor de un CU = el permiso que lo protege** (`permiso pedidos.crear`), nunca un rol. Si falta el permiso, proponlo también (constante + `Permisos.Catalogo`).
- **Entidad + tabla por cada tabla**: la entidad con nombres y tipos C# (`Guid`, `string(100)`, `decimal`, `DateTime?`); la tabla en snake_case con tipos PostgreSQL (`uuid`, `varchar(100)`, `numeric(10,2)`, `timestamptz`). Las FK de la entidad apuntan a entidades (`en_…`) y las de la tabla a tablas (`tb_…`).
  `id`, `creado_en` y `actualizado_en` son implícitos (heredados de `Entidad`): solo se lista `id`.
- **Únicos, índices, CHECK y `OnDelete`** van en la `desc` de la tabla (`Únicos: (local_id, numero). local_id Restrict.`).
- **Reglas reales**: una RN por cada `throw` de negocio del servicio (409, 422, 403) o restricción de BD. Indica el código HTTP cuando aplique.
- **Elementos compartidos**: si un elemento pertenece a dos módulos (`mods` con dos ids), colócalo en el hueco entre ambos; la silueta de cada módulo se estira hasta él.
- **Kanban** (`estado: todo|doing|review|done`, `ord`, `asig`, `prio`, `fecha`, `checks[{t, ok}]`): es parte del flujo (Flujos A y B). `done` solo si cumple la Definición de terminado de CLAUDE.md (tests incluidos); si falta algo, `review` con esa subtarea en `ok:false`. Nunca marques `ok:true` algo que no verificaste en el código. Al editar un elemento existente, **copia todos sus campos** y cambia solo lo necesario.
- **Subtareas verificables**: nombran el artefacto concreto (`POST /api/productos`, `ProductoService.CrearAsync`, `Test: Crear_duplicado_devuelve_409`), no actividades genéricas ("implementar la lógica").

## Flujo A: diseñar un módulo o funcionalidad nueva (`disenar`)

1. Lee `docs/modelo-datos.md` y el board actual (`db_get boards/restaurante`). Anota `version` y `seq`.
2. Propón al usuario, en una lista corta: casos de uso (con permiso), reglas, entidades y tablas, y en qué módulo cae cada uno. **Espera el OK.**
3. Escribe en el board (ver "Cómo escribir"). Los elementos nuevos llevan `🆕 Fase N.` (o nada si aún es propuesta).
4. Si cambió una tabla, actualiza también `docs/modelo-datos.md` (el board y el documento no pueden contradecirse).
5. **Crea las tareas en el Kanban** para cada elemento que se va a programar: `estado: "todo"` (al empezar a programarlas, pásalas a `"doing"`: es una escritura pequeña por elemento) y `checks` con las subtareas verificables, en `ok:false`. Típicas: entidad + configuración EF, migración revisada, servicio con sus reglas (una subtarea por excepción), endpoint con su permiso, y **un test por cada código HTTP** que el CU o la RN prometen. Muéstrale al usuario la lista de tareas.
6. Recién entonces programa (skill `/nuevo-modulo`), usando el board como especificación: campos y longitudes de la entidad, reglas → excepciones, CU → endpoints y permisos.
7. Al terminar, aplica el Flujo B.

## Flujo B: sincronizar después de implementar (`sincronizar`)

1. Compara el código con el board: entidades (`src/RestSistem.Domain/Entities`), configuraciones EF (únicos, `OnDelete`),
   servicios (`throw new …Exception` = reglas), controllers (`[Http…]` + `[Authorize(Policy = …)]` = casos de uso) y `Permisos.cs`.
2. Cambia `🆕 Fase N.` → `✅ Implementado.` en lo terminado, agrega el endpoint a la `desc` del CU (`POST /api/mesas`),
   y corrige atributos, longitudes y reglas que cambiaron al programar.
3. Agrega lo que surgió en el código y no estaba en el board (reglas nuevas, columnas). Nunca borres un elemento sin preguntar.
4. **Kanban**: marca `ok:true` solo las subtareas comprobadas (el test existe y pasa); mueve a `done` lo que cumple la Definición de terminado y a `review` lo que no, dejando en `ok:false` lo que falta.

## Flujo C: revisar (`revisar`)

Informa diferencias board ↔ código ↔ `modelo-datos.md` sin escribir nada: elementos `✅` sin código, código sin elemento,
CU sin permiso, tablas sin entidad, FK con `ref` vacío, reglas sin CU que las aplique.

## Cómo escribir sin pisar a nadie

**Elementos (lo habitual: crear, editar, mover tarjetas del Kanban)**
1. Lee solo los elementos que vas a tocar: `db_get boards/restaurante/elementos/{id}` (o `db_query` sobre la colección
   `boards/restaurante/elementos` con `where` sobre campos simples, p. ej. `{"estado":"todo"}` o `{"type":"rn"}`). Guarda su `version`.
2. Editar: `db_write` con `{op:"update", path:"boards/restaurante/elementos/{id}", ifVersion:<version>, data:{…solo los campos que cambian…, by:"claude"}}`.
   `update` fusiona campos, pero los **arrays se reemplazan enteros** (`checks`, `attrs`, `mods`, `fns`): mándalos completos.
3. Crear: `{op:"set", path:"boards/restaurante/elementos/{nuevoId}", data:{…elemento completo…, by:"claude"}}` (sin `ifVersion`),
   y en la misma llamada sube `seq` del tablero (`{op:"update", path:"boards/restaurante", ifVersion:…, data:{data:{seq:{…}}}}`).
4. Borrar: `{op:"delete", path:"boards/restaurante/elementos/{id}", ifVersion:…}` y quita sus relaciones de `rels` en el tablero.
5. Hasta 50 operaciones por llamada; agrupa las de un bloque en una llamada.

**Tablero (módulos, relaciones, `seq`)**: `db_get boards/restaurante`, y `db_write` `update` con `ifVersion`. `rels` y `modules`
son arrays: mándalos completos. No hace falta tocar `updatedAt`.

Si una escritura responde conflicto de versión, alguien editó ese documento: vuelve a leerlo y reaplica tu cambio.

Coordenadas: los módulos son rectángulos `(x, y, w, h)`; dentro, una columna de 232 px por tipo (cu, rn, en, tb) y filas cada 52 px
empezando en `y + 78`. Un elemento debe quedar **dentro** del rectángulo de su módulo (o en el hueco entre dos, si es compartido).

## Al terminar

Di qué elementos creaste o cambiaste (por código: `CU-42`, `RN-57`…), la versión nueva del documento y recuérdale al usuario
que puede verlo en el board (vista Board; capas Entidades y Tablas se activan en el dock inferior).
