---
name: nueva-migracion
description: Genera y revisa una migración de EF Core después de cambiar entidades o configuraciones. Úsala cuando cambie el modelo de datos (entidad nueva, campo nuevo o modificado, índice, relación) o cuando el usuario pida una migración.
argument-hint: <NombreMigracion en PascalCase, p. ej. AgregarProductos>
---

# Nueva migración: $ARGUMENTS

1. **Compila primero:** `dotnet build RestSistem.slnx`. Si falla, corrige antes de seguir.

2. **Genera:**
   ```bash
   dotnet ef migrations add $ARGUMENTS -p src/RestSistem.Infrastructure -s src/RestSistem.Api -o Persistence/Migrations
   ```
   Si el nombre no está en PascalCase, conviértelo. Si dice "No changes", no hay nada que migrar: avísalo.

3. **Revisa el archivo generado** (`src/RestSistem.Infrastructure/Persistence/Migrations/*_$ARGUMENTS.cs`) y reporta al usuario:
   - Tablas y columnas creadas o modificadas (tipos, nullability, longitudes).
   - Índices y FK (con su `onDelete`).
   - ⚠️ **Señales de peligro**, que hay que destacar y explicar:
     - `DropColumn`, `DropTable` o `RenameColumn` mal detectado como drop + add → **pérdida de datos**.
     - Una columna `nullable: false` agregada a una tabla con datos y sin `defaultValue`: la migración falla en producción.
     - Un cambio de tipo que trunca (p. ej. de `varchar(200)` a `varchar(50)`).
     - `onDelete: Cascade` donde se esperaba `Restrict` (p. ej. borrar una categoría borraría sus productos).

4. **Si hay algo mal:** `dotnet ef migrations remove -p src/RestSistem.Infrastructure -s src/RestSistem.Api` (solo si **no** se aplicó todavía), corrige la configuración y vuelve a generar. No edites a mano una migración salvo para agregar `defaultValue` o SQL de datos, y explica por qué lo hiciste.

5. **Aplicar:** la API aplica las migraciones al arrancar en desarrollo (`BaseDatos:MigrarAlIniciar`). Los tests de integración también las aplican sobre su contenedor. Para producción, genera el script idempotente:
   ```bash
   dotnet ef migrations script --idempotent -p src/RestSistem.Infrastructure -s src/RestSistem.Api -o artifacts/migracion.sql
   ```

Reglas: **nunca** modificar ni borrar migraciones ya commiteadas o aplicadas, y **nunca** ejecutar `dotnet ef database drop`.
