# Bitácora de avance

> Leer al iniciar cada sesión; actualizar al cerrar cada fase.
> Plan detallado en `docs/plan.md`; convenciones y esquema en `docs/database.md`.

## Estado de las fases

| Fase | Contenido | Estado |
|---|---|---|
| 0 | Revisión de repos y base; `plan.md`, `database.md`, `progreso.md`; decisiones técnicas | En revisión |
| 1 | Base del proyecto, migraciones, hora de Honduras, errores, login (SEG-01) y JWT | Pendiente |
| 2 | Seguridad (SEG-02 a SEG-06), permisos y menú dinámico | Pendiente |
| 3 | Configuración (CFG-01 a CFG-04) y mantenimientos (MNT-01 a MNT-08) | Pendiente |
| 4 | Pacientes, agenda y expediente (PAC-01, PAC-02, CLI-01 a CLI-05, IMP-01 a IMP-03) | Pendiente |
| 5 | Inventario (INV-01 a INV-05) | Pendiente |
| 6 | Facturación (FAC-01 a FAC-04) y hoja matricial | Pendiente |
| 7 | Egresos (EGR-01, EGR-02) y revisión de listados con tope | Pendiente |
| 8 | Reportes (REP-01 a REP-10) y dashboard (DSH-01) | Pendiente |
| 9 | Cierre de mes (CFG-05), notas aclaratorias, constancias (IMP-04) y caja (FAC-05) | Pendiente |
| 10 | Puesta en producción en Render | Pendiente |

---

## Fase 0 · 2026-12-06

**Hecho**
- Revisados ambos repos y la base `clinica_kw1m` (PostgreSQL 18.7) por MCP, solo lectura. Resultado en `docs/plan.md` §0.
- Creados `docs/plan.md`, `docs/database.md` y este archivo.
- No se escribió código de la aplicación ni se crearon objetos en la base.

**Hallazgos**
- Ya existe un login mínimo (backend .NET 10 y frontend de prueba) y objetos en `seg`/`cfg` creados sin migraciones versionadas, con nombres PascalCase adaptados de SQL Server. No cumplen las convenciones actuales (D1).
- El MCP de Postgres (`@modelcontextprotocol/server-postgres`) ejecuta todo en transacciones de solo lectura: **no puede aplicar migraciones** (D2).
- Docker no está instalado en la máquina de desarrollo (afecta D4).
- `render.yaml` declara el Web Service en plan `free` (sin disco persistente ni comando de pre-deploy) (D5).
- No hay proyecto de pruebas en el backend ni ESLint en el frontend.
- El frontend guarda el token en `localStorage`; la especificación pide `sessionStorage`.
- `.gitignore` del frontend tiene `.env ` con espacio final; ambos repos tienen un `test.txt` vacío versionado.
- `CLAUDE.md` (modificado) y `docs/especificacion.md` (nuevo) no están en Git (D11).


**Ambigüedades de la especificación**
1. **Alcance del cierre de mes:** resuelto con D7.
2. **Cantidades de inventario:** resuelto. **Enteras, sin decimales.**
3. **"Administrador" en las reglas** (último administrador, notas aclaratorias, anular constancias): resuelto. Es el usuario cuyo rol está marcado como administrador de sistema (`es_sistema = true`).
4. **Diferencias en el cierre de caja:** **pendiente con el contador** (§9.8). Mientras tanto solo se registran con observación; no generan gasto ni ingreso.
5. **Documento con total 0:** **pendiente con el contador** (§9.4). Mientras tanto se bloquea, según §7.

---

## Fase 0 · Respuestas del usuario (2026-12-06)

### Regla fija (agregada a `CLAUDE.md`)
Todo trabajo con la base (consultar, crear, alterar, insertar seeds, limpiar) se hace **siempre con el MCP de PostgreSQL y nada más**. No se usan migradores, scripts de .NET, `psql`, `.env`, user-secrets ni variables de entorno de Windows para conectarse a la base. Nada global.

### Por qué el MCP es de solo lectura
- Los dos `.mcp.json` apuntan al mismo lanzador `mcp/postgres.mjs` del backend. El del frontend usa su ruta absoluta desde el commit `64c239b`. Ninguno tiene credenciales. No hay otro servidor MCP configurado a nivel de usuario.
- `mcp/postgres.mjs` lee `DATABASE_URL` del `.env` del backend y ejecuta `npx -y @modelcontextprotocol/server-postgres "<url>"`. Es el mismo servidor desde el primer commit (`e14f538`).
- Ese servidor (versión 0.6.2, el de referencia de Anthropic, archivado y deprecado en npm) tiene **fijo en su código** `BEGIN TRANSACTION READ ONLY` antes de cada consulta y `ROLLBACK` al final. **No tiene ninguna opción** para habilitar escritura, ni en `.mcp.json` ni por argumento.
- Las tablas que existen hoy no se crearon por el MCP. Se crearon con `npm run db:aplicar` (`database/aplicar.mjs`, conexión directa con `pg`). Su propio comentario dice: "El MCP de Postgres es de solo lectura; este runner es el que crea y modifica objetos".
- **Qué cambiar (lo hace el usuario):** en `mcp/postgres.mjs`, la línea del `spawn`, reemplazar el paquete `@modelcontextprotocol/server-postgres` por un servidor MCP de PostgreSQL que permita DDL y DML. Los `.mcp.json` no necesitan cambios. Después, recargar la ventana de VS Code para que el MCP se reinicie.
  - Candidatos: `mcp-postgres-full-access` (lectura y escritura completas, DDL incluido) o `mcp-postgres-secure` con `--access-mode full` (tiene modos `readonly`, `dml` y `full`).
  - Al iniciar la Fase 1 verifico con el nuevo MCP: conexión a `clinica_kw1m`, que se puede escribir y cómo maneja las transacciones.

### Decisiones tomadas
| # | Decisión |
|---|---|
| Orden de fases | El de la especificación (§1) |
| Base | Se empieza desde cero |
| D1 | **Autorizado.** Script `db/scripts/001__limpieza_objetos_previos.sql` con `DROP` de `seg.rol`, `seg.usuario`, `seg.bitacora`, `cfg.fn_ahora()` y las funciones `seg.usp_*`. Se ejecuta con el MCP en la Fase 1, **con OK explícito del usuario** en esa sesión |
| D2 | **Sin migrador.** Migración en `db/migrations/` → commit → aplicar con el MCP → registrar en `public.schema_migrations` (versión, nombre, checksum, fecha) con el MCP → verificar los objetos con el MCP. Flujo en `CLAUDE.md` y `docs/database.md` §4 |
| D3 | Se decide en la Fase 4 (preferencia: Cloudflare R2) |
| D4 | xUnit v3 + `WebApplicationFactory`. **Opción A aprobada:** `conexion.local.json` en la raíz del backend, ignorado por Git, solo para la API local y las pruebas; el agente nunca lo abre. Pruebas con base siempre con rollback, también las de concurrencia |
| D5 | El usuario revisa los planes en Render |
| D6 | Admin inicial en un seed versionado aplicado con el MCP. El seed lleva **solo el hash BCrypt**; la contraseña temporal se entrega únicamente en la conversación. Cambio obligatorio en el primer ingreso |
| D7 | El bloqueo por mes cerrado aplica a `fac`, caja, `inv` y `egr`; no a lo clínico (`pac`, `cli`) |
| D8 | `timestamp(0)` en hora local de Honduras con `cfg.fn_ahora()` |
| D9 | JavaScript, React Router 7, CSS propio, sesión en `sessionStorage` |
| D10 | Excel de REP-04 con ClosedXML en el backend |
| D11 | Hecho: commits `a933ff6` (backend: especificación y `CLAUDE.md`) y `f7d8d05` (frontend: `CLAUDE.md`) |

### Correcciones hechas
- `CLAUDE.md` del backend: regla fija y flujo de migraciones con el MCP en "Base de datos y MCP". Se quitó la mención a user-secrets para la conexión local de la API, que queda sujeta a D4.
- `.gitignore` del frontend: `.env ` → `.env`.
- `docs/plan.md` y `docs/database.md`: se quitó el migrador y se agregaron el flujo con el MCP, las cantidades enteras, la definición de administrador y el script de limpieza.

---

## Fase 0 · Segunda ronda de decisiones (2026-12-06)

### MCP propio (decisión 1)
- `mcp/postgres.mjs` se reescribió como **servidor MCP propio** con `@modelcontextprotocol/sdk` 1.32, `pg` 8.23 y `zod` 4.6, instalados como dependencias locales del `package.json` del backend. No usa paquetes MCP de terceros ni `npx`.
- Sigue tomando la URL de `DATABASE_URL` en el `.env` del backend, como antes. Nunca la muestra: los mensajes de error ocultan la URL, el usuario, la contraseña y el host.
- Herramientas: `query` (lectura y escritura), `aplicar_migracion` (archivo de `db/migrations/` en HEAD, todo o nada, con registro en `schema_migrations` en la misma transacción) y `ejecutar_script` (archivo de `db/scripts/` en HEAD, todo o nada).
- Candado en `mcp/candado.mjs`: rechaza `DROP` (incluido `ALTER … DROP`), `TRUNCATE`, y `DELETE`/`UPDATE` sin `WHERE`, salvo con `/* autorizado */`. Ignora comentarios, literales de texto e identificadores entre comillas, y no confunde `ON DELETE`, `ON UPDATE`, `FOR UPDATE`, `DO UPDATE SET` ni triggers `BEFORE UPDATE`.
- Se eliminaron `database/aplicar.mjs` y el script `db:aplicar`. El único camino a la base es el MCP.
- Verificado **sin conectarse a la base**:
  - `node --check`;
  - 27 casos del candado sin fallos;
  - arranque por protocolo MCP con una URL ficticia (`127.0.0.1`): lista las 3 herramientas, el candado bloquea, rechaza archivos sin commit y nombres con rutas, y el error de conexión sale sin datos de la URL.
- **Pendiente:** el usuario recarga VS Code y se prueba el MCP nuevo contra `clinica_kw1m`. Hasta entonces sigue corriendo el servidor viejo, que es de solo lectura.

### D4 (decisión 2)
- Opción A aprobada. Se agregó `conexion.local.json` al `.gitignore` y se creó `conexion.local.example.json` sin valores. `CLAUDE.md` documenta la excepción acotada.

### D6 (decisión 3)
- Hash BCrypt de la contraseña temporal en el seed versionado; la contraseña en texto solo en la conversación (Fase 1).

### Pendiente para iniciar la Fase 1
1. Recargar VS Code y probar el MCP nuevo:
   - conexión a `clinica_kw1m`;
   - una escritura de prueba, con rollback;
   - que el candado bloquea en real.
2. Crear `conexion.local.json` (usuario) antes de las pruebas de integración de la Fase 1.
3. OK explícito para ejecutar `db/scripts/001__limpieza_objetos_previos.sql` (D1).
