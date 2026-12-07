---
name: verificar
description: Comprueba que el backend está sano (build, tests unitarios y de integración, arranque en Docker y health check) antes de dar una tarea por terminada o antes de un commit. Úsala al final de cada cambio de código o cuando el usuario pregunte si todo funciona.
---

# Verificación completa del backend

Ejecuta en orden y **detente en el primer fallo**: diagnostica la causa raíz, corrígela y vuelve a empezar desde ese paso. No marques nada como OK sin haber visto la salida.

1. **Docker encendido:** `docker info --format "{{.ServerVersion}}"`. Si falla, pide al usuario que abra Docker Desktop (los tests de integración lo necesitan).

2. **Build:** `dotnet build RestSistem.slnx -nologo`. Cero errores. Si aparecen avisos nuevos, corrígelos (los de nulabilidad son errores en este proyecto).

3. **Modelo vs. migraciones:** `dotnet ef migrations has-pending-model-changes -p src/RestSistem.Infrastructure -s src/RestSistem.Api`. Si hay cambios sin migración, usa `/nueva-migracion`.

4. **Tests:** `dotnet test RestSistem.slnx -nologo`. Todos en verde. Si un test falla, no lo borres ni lo debilites para que pase: arregla el código o, si el test estaba mal, explica por qué.

5. **Arranque real (opcional; hazlo si cambiaron Program.cs, Docker, configuración o migraciones):**
   ```bash
   docker compose up -d --build
   ```
   Luego espera a que `GET http://localhost:8080/health` responda 200 (reintenta unos 60 s) y haz login con el admin de desarrollo. Si falla, revisa `docker compose logs api --tail 50`.

6. **Informe final**, breve:
   ```
   Build ✅ | Migraciones ✅ | Tests ✅ 28/28 | Docker ✅ (o "no ejecutado")
   ```
   más cualquier riesgo o pendiente que hayas visto.
