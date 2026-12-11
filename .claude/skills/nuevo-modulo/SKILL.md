---
name: nuevo-modulo
description: Crea un módulo CRUD completo en el backend (entidad, configuración EF, migración, DTOs, servicio, controller y tests de integración) siguiendo el patrón de Categorias. Úsala cuando el usuario pida agregar una entidad, un recurso o un endpoint nuevo (por ejemplo Productos, Mesas, Pedidos).
argument-hint: <NombreEntidad> [descripción de campos y reglas]
---

# Nuevo módulo: $ARGUMENTS

El módulo de referencia es **Categorias**. Antes de escribir nada, lee estos archivos para copiar su estilo exacto:
`src/RestSistem.Domain/Entities/Categoria.cs`, `src/RestSistem.Infrastructure/Persistence/Configurations/CategoriaConfiguration.cs`,
`src/RestSistem.Application/Categorias/*.cs`, `src/RestSistem.Api/Controllers/CategoriasController.cs`,
`tests/RestSistem.IntegrationTests/CategoriasTests.cs`.

## 0. Aclarar antes de programar

Si el usuario no lo dijo, pregunta (en una sola pregunta agrupada):
- Campos con su tipo, cuáles son obligatorios y sus longitudes máximas.
- Relaciones con otras entidades (FK) y qué pasa al borrar (Restrict, Cascade o borrado lógico con `Activo`).
- Qué roles pueden leer y cuáles pueden crear, editar o borrar.
- Reglas de negocio (únicos, rangos, transiciones de estado).

Propón un diseño corto (tabla de campos + endpoints + roles) y espera el OK si el módulo tiene relaciones o estados.

## 1. Domain
- `src/RestSistem.Domain/Entities/<Entidad>.cs`: hereda de `Entidad`, propiedades `required` para las obligatorias y constantes `XxxMaxLength`.
- Si hay estados, crea un enum en `Domain/Enums/`. Las reglas puras (p. ej. `PuedeCancelarse()`) van como métodos de la entidad.
- Dinero: `decimal`. Fechas: `DateTime` UTC.

## 2. Infrastructure
- `Persistence/Configurations/<Entidad>Configuration.cs`: `ToTable("<plural_snake>")`, `HasMaxLength`, índices (únicos y de búsqueda), FK con `OnDelete` explícito, enums con `HasConversion<string>()` y `decimal` con `HasPrecision(10, 2)`.
- Agrega el `DbSet` en `Application/Common/Interfaces/IAppDbContext.cs` **y** en `Infrastructure/Persistence/AppDbContext.cs`.

## 3. Application (`Application/<Plural>/`)
- `<Entidad>Dtos.cs`: `<Entidad>Dto` con `Desde()`, `Crear<Entidad>Request`, `Actualizar<Entidad>Request` (DataAnnotations que reutilicen las constantes de la entidad) y `Listar<Plural>Query : PaginacionQuery` con filtros.
- `<Entidad>Service.cs`: la interfaz `I<Entidad>Service` + una clase `internal sealed`. En lecturas usa `AsNoTracking()` y `Select` a DTO. Usa `PaginarAsync`. Si no encuentra algo, lanza `NoEncontradoException`; si hay duplicados, `ConflictoException`; si se viola una regla, `ReglaNegocioException`. Verifica que las FK referenciadas existan (si no, `NoEncontradoException`).
- Regístralo en `Application/DependencyInjection.cs`.

## 4. Api
- `Controllers/<Plural>Controller.cs`: ruta `api/<plural-kebab>`, `[Authorize]` a nivel de clase y `[Authorize(Policy = Permisos.X)]` en cada acción protegida (nunca `Roles`). Si el permiso no existe, agrégalo a `Domain/Seguridad/Permisos.cs` (constante + `Catalogo`) y dile al usuario qué roles base deberían tenerlo. `ProducesResponseType` para cada código. POST devuelve `CreatedAtRoute` y DELETE devuelve `NoContent`. Sin lógica y sin try/catch.

## 5. Migración
Usa la skill `/nueva-migracion Agregar<Plural>` (genera la migración y la revisa).

## 6. Tests (`tests/RestSistem.IntegrationTests/<Plural>Tests.cs`)
Copia la estructura de `CategoriasTests`. Mínimo: crear (201), 400 por validación, 401 sin token, 403 con personal sin el permiso (`api.CrearClientePersonalAsync("Mesero")`), 404, 409 (si hay únicos), listar con filtro y paginación, y el flujo actualizar → eliminar. Agrega tests unitarios si hay reglas de dominio.

## 7. Verificar
Ejecuta `/verificar`. Agrega las peticiones de ejemplo a `src/RestSistem.Api/RestSistem.Api.http`.
Si el módulo maneja permisos o dinero, sugiere al usuario revisarlo con el agente `revisor-api`.
Cierra con un resumen: archivos creados, endpoints con sus roles y resultado de los tests.
