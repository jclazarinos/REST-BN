# RestSistem: Backend

API REST para la gestión de un restaurante (personal, carta, mesas, pedidos, cocina, caja).
ASP.NET Core 10 · EF Core 10 · PostgreSQL 17 · JWT + roles · xUnit + Testcontainers · Docker.
El frontend vive en `../REST-FRONTEND` (otro repo); CORS en `Cors:Origenes`.

## Comandos

```bash
docker compose up -d db                      # solo PostgreSQL (para dotnet run), en localhost:5433
dotnet run --project src/RestSistem.Api      # API en http://localhost:5241/swagger
docker compose up -d --build                 # todo en Docker → http://localhost:8080/swagger
dotnet build RestSistem.slnx
dotnet test tests/RestSistem.UnitTests       # rápido, sin Docker
dotnet test                                  # todo; los de integración NECESITAN Docker encendido
dotnet ef migrations add <Nombre> -p src/RestSistem.Infrastructure -s src/RestSistem.Api -o Persistence/Migrations
```

Admin de desarrollo: `admin@restsistem.local` / `Admin123!` (se crea si la tabla usuarios está vacía).

## Arquitectura (Clean Architecture, 4 capas)

Las dependencias van solo hacia adentro: `Api → Infrastructure → Application → Domain`.

| Proyecto | Contiene | NO debe |
|---|---|---|
| `Domain` | Entidades, enums, reglas puras | Depender de nada (ni EF, ni ASP.NET) |
| `Application` | Casos de uso (commands y queries con Mediator; servicios en los módulos aún no migrados), DTOs, interfaces, excepciones | Conocer Npgsql, HTTP o controllers |
| `Infrastructure` | `AppDbContext`, configuraciones EF, migraciones, JWT, hashing | Tener lógica de negocio |
| `Api` | Controllers, manejador de excepciones, `Program.cs` | Tener lógica de negocio ni acceder a `DbContext` |

**Módulo de referencia: `Categorias`.** Para crear un módulo nuevo, copia su patrón (usa la skill `/nuevo-modulo`):
`Domain/Entities/Categoria.cs` → `Infrastructure/Persistence/Configurations/CategoriaConfiguration.cs` →
`Application/Categorias/{CategoriaDtos.cs, Consultas/*.cs, Comandos/*.cs}` → `Api/Controllers/CategoriasController.cs` →
`tests/RestSistem.IntegrationTests/CategoriasTests.cs`.

### CQRS con Mediator (RN-113 a RN-118; piloto: Categorias; agregado: Pedidos)

`Categorias` y `Pedidos` ya usan CQRS ligero; los demás módulos siguen con su servicio (`IXxxService`) hasta que migren, uno por rama.
Mismo PostgreSQL y mismo `AppDbContext`: solo se separan los caminos de lectura y de escritura.

- **Un caso de uso, un archivo** con su mensaje y su handler: `Application/<Módulo>/Consultas/ListarX.cs`
  (`record ... : IQuery<T>` + `internal sealed class ...Handler : IQueryHandler<,>`) y `Comandos/CrearX.cs`
  (`ICommand<T>` o `ICommand` sin resultado, que devuelve `Unit`). Los handlers devuelven `ValueTask`.
- **Despachador:** librería `Mediator` (martinothamar, MIT, generada al compilar; **no MediatR**). El controller solo recibe
  `IMediator` y hace `await mediator.Send(...)`. `AddMediator` (en `Application/DependencyInjection.cs`) registra todos los
  handlers como **Scoped** porque dependen del `AppDbContext`: no se registran a mano.
- **Las queries solo leen** con `ILecturaDb` (cada propiedad ya trae `AsNoTracking` y no hay `SaveChangesAsync`); proyectan
  con una expresión compartida (`CategoriaDto.Proyeccion`). Al migrar un módulo, agrega a `ILecturaDb` y a `LecturaDb` las
  entidades que lean sus queries. Los **commands** de un módulo simple (como `Categorias`) escriben con `IAppDbContext`.
- **Commands sobre un agregado (RN-117 y RN-118; referencia: `Application/Pedidos/Comandos`):** cargan la raíz SOLO con su
  repositorio (`IPedidoRepositorio.CargarVisibleAsync`: agregado completo, con tracking y con la visibilidad de la sesión,
  RN-23/RN-32 → 404), aplican la regla en la entidad y guardan con `IUnidadDeTrabajo.GuardarAsync` (mismo `SaveChangesAsync`:
  `xmin` → 409, RN-73). El repositorio es solo del lado de escritura: no lista ni proyecta DTOs. Para responder, el command usa la
  misma lectura que la query (`PedidoLectura.ObtenerAsync` con `ILecturaDb`), no envía otra query por el mediator. Interfaces
  en `Application/Common/Interfaces`, implementación en `Infrastructure/Persistence` (`PedidoRepositorio`; `AppDbContext`
  implementa `IUnidadDeTrabajo`).
- **Guardado explícito:** cada command llama a `SaveChangesAsync` por su cuenta. Ningún behavior del pipeline guarda ni
  abre transacciones (rompería la emisión de comprobantes, que llama a SUNAT fuera de la transacción del correlativo).
- **El contrato HTTP no cambia:** el `Request` sigue siendo el cuerpo HTTP (con sus DataAnnotations) y el command lo envuelve
  junto con el id de la ruta (`ActualizarCategoriaCommand(Guid Id, ActualizarCategoriaRequest Datos)`). Una query sin datos de
  ruta puede ser el propio objeto del query string (`ListarCategoriasQuery : PaginacionQuery, IQuery<...>`).
  Al migrar un módulo, compara `/openapi/v1.json` antes y después: debe salir idéntico.
- Las excepciones de negocio y `ManejadorExcepciones` siguen igual (el Result pattern está pospuesto).

## Reglas del proyecto

- **Idioma:** el dominio, los nombres y los mensajes van en español (`Categoria`, `CrearAsync`, `NoEncontradoException`). Los términos técnicos estándar van en inglés (`Dto`, `Request`, `Service`, `Controller`).
- **Entidades:** heredan de `Entidad` (Id Guid v7 + `CreadoEn`/`ActualizadoEn` automáticos). Las longitudes máximas son constantes en la entidad (`NombreMaxLength`) y se reutilizan en la configuración de EF y en los DTOs.
- **Nunca exponer entidades** en la API: siempre DTO (`record`) con `static Desde(entidad)`.
- **Validación de forma** con DataAnnotations en los Request (el `[ApiController]` devuelve 400 automáticamente). La **validación de negocio** va en el servicio, lanzando excepciones.
- **Errores:** los servicios lanzan `NoEncontradoException` (404), `ConflictoException` (409), `NoAutorizadoException` (401), `ReglaNegocioException` (422) o `ServicioNoDisponibleException` (503, un servicio externo caído sin alternativa). `ManejadorExcepciones` las traduce a ProblemDetails. **Nada de try/catch en los controllers.**
- **Consultas EF:** usa `AsNoTracking()` en lecturas, proyecta con `Select` a DTO, filtra y pagina en la BD (`PaginarAsync`) y no en memoria. Usa `Include` solo si hace falta. Pasa siempre el `CancellationToken`.
- **BD:** nombres en snake_case (automático). Los enums se guardan como texto (`HasConversion<string>()`). Cada entidad nueva lleva su `IEntityTypeConfiguration` y su `DbSet` en `IAppDbContext` **y** en `AppDbContext`.
- **Migraciones:** nunca editar ni borrar una migración ya aplicada o commiteada; para corregir, crea una nueva. Revisa siempre el archivo generado antes de aplicarlo.
- **Seguridad, por PERMISOS (nunca por roles):** `[Authorize]` por defecto en los controllers, y `[Authorize(Policy = Permisos.X)]` en cada acción que lo requiera, con las constantes de `Domain/Seguridad/Permisos.cs`. **Nunca** `[Authorize(Roles = …)]`: los roles son datos que los dueños editan. ¿Falta un permiso? Agrega la constante **y** su entrada en `Permisos.Catalogo` (un test lo exige); se siembra al arrancar.
Si un rol base debe traerlo, agrégalo también a su lista en `SemillaSeguridad.RolesBase`: en las BD que ya existen se le agrega
solo, una vez, en el arranque en que aparece (RN-112; los roles base se reconocen por `roles.codigo`, no por el nombre). El JWT lleva `local` (local de la sesión), `perm` (permisos del rol en ese local) y `sa` (super admin, pasa todo). El local de la sesión se lee con `User.LocalId()`. Ningún secreto va en `appsettings.json` (en producción se pasan por variables de entorno: `Jwt__Key`, `ConnectionStrings__Default`).
- **Agregado `Pedido`:** sus platos, su entrega (delivery) y sus cuentas con ítems y pagos (caja) solo cambian a través de `Pedido`, cargado completo: en los commands de Pedidos, con `IPedidoRepositorio` (RN-117); Caja, Delivery, Promociones, Cocina y Reservas siguen con `ConAgregado()` (`Application/Pedidos/PedidoConsultas.cs`) hasta que migren. La concurrencia es optimista sobre la raíz (RN-73: `xmin`, y `AppDbContext` marca el pedido si cambia cualquier parte); un choque responde 409. Modificar una parte sin su pedido cargado lanza `InvalidOperationException`. `TurnoCaja` es otro agregado con su propio `xmin` (RN-86): un pago nuevo toca su turno, que debe estar cargado.
- **Fichas con versión** (clientes, reservas, roles, productos, mesas, locales y promociones; RN-142, RN-144, RN-148, RN-150): el DTO trae `Version` (`xmin`, propiedad sombra), el `PUT` la exige (`ActualizarXRequest : GuardarXRequest`) y responde 409 si cambió. Si parte de la ficha vive en otra tabla, `AppDbContext` toca la raíz.
- **Servicios externos** (SUNAT, DNI/RUC): una interfaz en `Application/Common/Interfaces` y la implementación en Infrastructure. Nunca se llaman dentro de una transacción; en los tests de integración, `ApiFactory.Sunat` (`SunatDePrueba`, por local) y `ApiFactory.Documentos` (`ConsultaDocumentosDePrueba`, por número) se programan para rechazar, no responder o fallar.
- **Tests con personal:** `api.CrearClientePersonalAsync("Mesero")` da un cliente autenticado con ese rol base en el local principal; `CrearPersonalAsync(rol, locales…)` y `CrearLocalAsync()` sirven para escenarios con varios locales.
- **Versiones NuGet** solo en `Directory.Packages.props` (línea 10.0.x; EF/ASP.NET 11 requieren net11.0). En los `.csproj` no se pone `Version`.
- **Tests:** cada endpoint nuevo lleva tests de integración que cubran el camino feliz, 400, 401/403, 404 y 409 cuando apliquen. Usa `Json.Unico("prefijo")` para datos únicos, porque la BD se comparte entre tests.
- **Caja abierta (RN-152 a RN-154):** todo sitio que abra un pedido lo hace dentro de `ICandadoCaja.CompartidoAsync` y toma su caja con `CajaAbierta.ExigirAsync` (422 sin caja; antes de pedir el número). Cerrar un turno va en `ExclusivoAsync`: la última caja del local no se cierra con pedidos sin cobrar. En los tests, `api.CrearCajaAsync(localId)` abre una caja con un cajero propio.

## Definición de "terminado"

1. `dotnet build` sin errores ni avisos nuevos.
2. `dotnet test` en verde (con Docker encendido).
3. Si se cambió el modelo: hay migración nueva y está revisada.
4. Endpoint visible y documentado en Swagger (`ProducesResponseType`).

## Modelo de datos

El diseño de todas las tablas (actuales y futuras) está en [docs/modelo-datos.md](docs/modelo-datos.md). **Léelo antes de crear un módulo** y mantenlo actualizado si cambia una tabla.

## Diseño: primero el Venn Board

Usa la skill `/venn-board` (diseñar, sincronizar, revisar). El orden es obligatorio:

1. **Diseñar** en el Venn Board (artefacto "Venn Board de módulos", tablero "RestSistem") los casos de uso, reglas, entidades y tablas. Espera el OK del usuario.
2. **Crear las tareas** en el Kanban del mismo board: cada elemento a programar pasa a `Por hacer` (o `En curso` si se programa enseguida) con **subtareas verificables** (archivo, endpoint, test concreto). Sin tareas no se programa.
3. **Programar** contra esas tareas, marcando las subtareas a medida que se cumplen.
4. **Cerrar**: `Hecho` solo si cumple la "Definición de terminado" (con sus tests); si falta algo (p. ej. tests), `En revisión` con esa subtarea sin marcar. En el board, la descripción pasa a `✅ Implementado`.

## Dominio (roles)

`Admin` (todo), `Mesero` (mesas y pedidos), `Cocinero` (cola de cocina), `Cajero` (cobros y cierre de caja).
Hechos: Acceso (locales, roles, permisos, personal con sus roles asignables (CU-66); con la caja abierta no se retira a nadie, RN-139; un rol: nadie lo gestiona con más permisos que los suyos,
se guarda con su versión, y no pierde la caja con un turno abierto, RN-147 a RN-149), Carta (categorías, productos, publicación por sede y completar la carta de un local (RN-137), `GET /api/carta`, agotado hoy; el precio por local se guarda contra el que se veía, `anterior`, RN-151),
Salón y pedidos (mesas (una en uso no se desactiva, RN-138), tomar pedido, platos, ver, pedir cuenta, cancelar, descuento, concurrencia), Cocina (cola, pase, avanzar y entregar platos)
Delivery (`/api/delivery`: registrar, panel, corregir, despachar, entregado o fallido) y Caja (`/api/caja/turnos`: abrir, mi turno, cerrar
con cuadre, cierres; `/api/pedidos/{id}/division`, `/cuentas` y `/pagos`: el pedido pasa a `Pagado` al saldar sus cuentas; `/pagos/{pagoId}/anular`
con `pagos.anular`: solo con el turno del pago abierto y sin comprobante vigente; el pago anulado no se borra y deja de contar, RN-124 y RN-125;
`/pagos/{pagoId}/ajuste` con `pagos.anular`: si el turno del pago ya cerró, mueve el monto a otro método en un turno abierto del local,
uno por pago; no toca ese cierre ni el esperado del turno abierto, solo los reportes por método, RN-129 a RN-132) y Comprobantes
(series por local, emitir nota de venta/boleta/factura con correlativo sin huecos, SUNAT detrás de `IFacturacionElectronica` con `FacturacionFalsa`, anular, reenviar la emisión
Pendiente o la baja que SUNAT aún no aceptó (`bajaPendiente`, se deduce de la bitácora, RN-140); ver acepta `comprobantes.emitir` o `comprobantes.anular` (`Politicas`);
empresa emisora única en `/api/empresa` con `locales.gestionar`, copiada en cada comprobante al emitir, RN-127; cada cuenta lista sus comprobantes vigentes)
DNI/RUC (`GET /api/documentos/{tipo}/{numero}` con caché y vigencia detrás de `IConsultaDocumentos`; autocompletado al emitir)
y Reportes (`/api/reportes/ventas`, `/productos`, `/meseros` y `/cajas`: solo pedidos Pagado por día de operación; todas las secciones cuadran).
Fase 2: Clientes (`/api/clientes` con `clientes.gestionar`: cartera global de clientes y colaboradores, documento único, consentimiento
para promociones según la Ley 29733, nombre desde el DNI/RUC, y sin DELETE: se anonimiza; el PUT exige la `version` leída, 409 si cambió, RN-142) y Promociones (`/api/promociones` con
`promociones.gestionar`, solo dueños: porcentaje o monto fijo, fechas de Lima, sedes y público, con `situacion` (RN-141) y `usada`; `PUT /api/pedidos/{id}/cliente` y
`/api/pedidos/{id}/promocion` con `promociones.aplicar`: la promoción CALCULA el descuento único del pedido y se congela en él) y Reservas
(`/api/reservas` con `reservas.gestionar`: agenda del día en hora de Lima, confirmar, cancelar, no asistió y llegada, que abre el pedido de
salón con el cliente y solo vale desde el día de la reserva (RN-145); el PUT exige la `version` leída (RN-144); el plano del salón
avisa la próxima reserva de cada mesa sin datos del cliente (RN-146); una mesa no tiene dos reservas activas que se crucen: restricción de exclusión `ex_reservas_mesa_horario` con
`btree_gist`, escrita a mano en la migración y traducida a 409 en `AppDbContext`).
Inventario (`/api/inventario`: insumos globales con `insumos.gestionar` (solo dueños), stock, mínimo y costo por local, compras, mermas, conteos y
movimientos con `inventario.operar`; `/api/productos/{id}/receta` con `insumos.gestionar`). El stock solo cambia con un método de `InsumoLocal`, que devuelve
su movimiento (RN-155), y siempre dentro de `IAlmacenDeExistencias.CambiarAsync`, que bloquea las filas en orden (RN-157). `DescontadorDeRecetas` es la
única función que descuenta una receta (RN-156).
**Envío a cocina (RN-160 a RN-162):** Pedidos no conoce el inventario: publica `PlatosEnviados` y `PlatosAnulados` (`Application/Pedidos/Eventos`,
`INotification` de Mediator) y los escucha `Application/Inventario/Eventos`. Se publican después de guardar y **dentro** de la transacción
(`ICandadoCaja.CompartidoAsync` al enviar, `IUnidadDeTrabajo.EnTransaccionAsync` al anular): si el inventario falla, el pedido tampoco queda. Todo
sitio nuevo que agregue platos usa `PlatosDelPedido.AgregarAsync` y publica `PlatosEnviados`. `locales.pantalla_cocina` está apagada por defecto: los
platos nacen `Listo`. En los tests, `CrearLocalAsync` la enciende; `pantallaCocina: false` da el caso real.
Pendiente (fuera del código): elegir los proveedores reales de SUNAT y de DNI/RUC.
El estado al día de cada caso de uso y regla está en el Kanban del Venn Board.
