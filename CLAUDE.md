# Consultorio médico: API (.NET 10 + Dapper + PostgreSQL)

Backend de un sistema de gestión de consultorio médico en Honduras.
**Proyecto nuevo, construido desde cero sobre PostgreSQL.** No existe ni
existió una versión en SQL Server en este repo.

## Documentos

- `docs/especificacion.md`: **especificación funcional** (módulos, pantallas, reglas de negocio, decisiones). Es la fuente de verdad de *qué* hace el sistema.
  - La sección 1 tiene las fases de construcción y la sección 12 cómo se trabaja.
- `docs/plan.md`: plan de construcción por fases (lo crea la Fase 0).
- `docs/database.md`: esquema real de la base, funciones y códigos de error. Se mantiene al día en cada fase.
- `docs/produccion.md`: procedimientos de producción (credenciales, rol de la API, base de pruebas, migraciones y comprobaciones).
- `docs/progreso.md`: bitácora de avance. Leerla al iniciar cada sesión y actualizarla al cerrar cada fase.

## Repositorios

| Repo | Ruta |
|---|---|
| Backend (este) | `C:\proyectos\consultorios\consultorio backend\consultorio-api` |
| Frontend | `C:\proyectos\consultorios\consultorio frontend\consultorio` (directorio adicional) |

## Stack y arquitectura

- .NET 10 Web API · Dapper · Npgsql · JWT · BCrypt.
- Controller delgado → Service → Repository (Dapper). `[Permiso("PANTALLA","ACCION")]` en cada endpoint.
- Respuesta uniforme `{ success, data, message, errors }`. Listados con tope `{ items, totalFilas, limite, truncado }`.
- Consultas siempre parametrizadas. **Nada se borra:** los registros cambian de estado.
- Esquemas PostgreSQL: `seg`, `cfg`, `cat`, `pac`, `cli`, `inv`, `fac`, `egr`, `rep`. Nombres en `snake_case`.
- Migraciones SQL versionadas en el repo; nunca cambios de esquema hechos a mano en la base.
- Lógica crítica en la base (funciones PL/pgSQL dentro de transacciones): correlativos SAR y recibos, inventario y costo promedio, caja y bloqueo de meses cerrados.
- Errores de negocio con códigos 510xx–518xx por esquema, generados en PostgreSQL y traducidos por el middleware. Nunca exponer excepciones ni detalles de la base.
- Confirmaciones (por ejemplo, facturar sin stock) responden 409.
- Hora de Honduras: una sola función en la base (`cfg.fn_ahora()`, zona `America/Tegucigalpa`) y `TimeProvider` en el backend con la misma zona. El frontend toma "hoy" de `GET /api/sistema/fecha`.
- Orden global de bloqueos: cierre de mes → sucursal → sesión de caja → tipo de documento → CAI → documento → salida de caja → compra, consumo o ajuste → artículos → egreso.

## Reglas de trabajo

1. Construir **por fases** (ver `docs/plan.md`). Una fase por sesión. Al terminar: pruebas en verde, actualizar `docs/progreso.md` y `docs/database.md`, commit en `dav_cambios` y **detenerse** para revisión. El cierre se reporta solo con "listo para publicar" y qué repos cambiaron (ver Git).
2. **No inventar reglas** clínicas, fiscales ni contables. Si algo es ambiguo, anotarlo en `docs/progreso.md` y preguntar.
3. **No agregar funcionalidades** fuera de la especificación (ver sección 8 "Fuera de alcance").
4. Cada regla de negocio lleva su prueba automática.

## Base de datos y MCP

> **REGLA FIJA:** para cualquier trabajo con la base de datos (consultar,
> crear, alterar, insertar seeds, limpiar) se usa **siempre el MCP de
> PostgreSQL y nada más**. No se usan migradores, scripts de .NET, `psql`,
> `.env`, user-secrets ni variables de entorno de Windows para conectarse a
> la base. Nada global.

- Se trabaja **directamente** sobre PostgreSQL en Render, base `clinica_kw1m`, accesible por el MCP. Es un servicio de producción, pero el sistema aún no está en uso, así que se construye ahí.
- Al iniciar cada sesión, confirmar con el MCP que la conexión es a `clinica_kw1m`.

### El MCP (servidor propio)

- `mcp/postgres.mjs`: servidor MCP propio, hecho con `@modelcontextprotocol/sdk` y `pg`, que son dependencias locales del `package.json` del backend. No se usan paquetes MCP de terceros. Lo lanza `.mcp.json`; el del frontend apunta al mismo archivo.
- Toma su URL de `DATABASE_URL` en el `.env` del backend. Esa es la configuración del MCP: el agente no abre el `.env` ni lo usa para nada más. Nunca muestra la URL ni sus partes.
- Herramientas:
  - `query`: lectura y escritura. Varias sentencias sin parámetros corren en una sola transacción implícita.
  - `aplicar_migracion`: ejecuta un archivo de `db/migrations/` **tal como está en el commit** (HEAD), todo o nada, y lo registra en `public.schema_migrations` en la misma transacción. Rechaza archivos sin commit o con cambios pendientes, versiones ya aplicadas, saltos de versión y archivos con `BEGIN`/`COMMIT` propios.
  - `ejecutar_script`: igual para `db/scripts/`, sin registro en `schema_migrations`.
- **Candado** (`mcp/candado.mjs`): las tres herramientas rechazan `DROP` (incluido `ALTER … DROP`), `TRUNCATE`, y `DELETE` o `UPDATE` sin `WHERE`, salvo que el texto lleve el comentario `/* autorizado */`. **El agente solo agrega `/* autorizado */` cuando el usuario lo autoriza explícitamente para esa sentencia o ese archivo.**
- **Dos servidores, el mismo archivo** (`mcp/destino.mjs`): `postgres` (`DATABASE_URL`, base `clinica_kw1m`) y `postgres-pruebas` (`--pruebas`, `DATABASE_URL_PRUEBAS`, base `consultorio_pruebas`). Cada uno rechaza la base del otro.
- Si se cambia `mcp/`, hay que recargar VS Code para que el MCP se reinicie.

### Flujo de migraciones (sin migrador)

1. Todo objeto (esquemas, tablas, funciones, índices, seeds) se escribe **primero** como migración versionada en `db/migrations/` (`V001__descripcion.sql`, `V002__...`), sin `BEGIN`/`COMMIT`.
2. Se hace commit de la migración.
3. Se aplica **con el MCP** (`aplicar_migracion`). En la misma transacción se registra en `public.schema_migrations`: versión, nombre, checksum SHA-256 del archivo confirmado y fecha.
4. Se verifica **con el MCP** (`query` sobre el catálogo de PostgreSQL) que los objetos existen.
5. Se actualiza `docs/database.md`.

- Una migración aplicada nunca se edita: una corrección es una migración nueva. La base siempre se puede reconstruir desde Git.
- Scripts que no son migraciones (por ejemplo, limpiezas autorizadas) van en `db/scripts/NNN__descripcion.sql` y se ejecutan con `ejecutar_script`.

### Reglas

- Durante la construcción se pueden crear y alterar objetos libremente.
- Prohibido sin mi autorización explícita: `DROP` de esquemas o tablas con datos, `TRUNCATE` y `DELETE` masivo.
- Las pruebas automáticas que escriban en la base usan transacciones con rollback. No se dejan datos de prueba permanentes en la base.
- **Pruebas de concurrencia** (patrón fijo para todas las fases; ejemplo: `CatalogosConcurrenciaTests` y `Infraestructura/Concurrencia.cs`):
  - Usan dos o más conexiones reales. Cada prueba crea y confirma sus propios datos con una marca única (`Concurrencia.Marca()`), ejecuta las conexiones y los borra al final en un `finally`, aunque falle.
  - Nada de lo que la prueba confirma pasa por funciones que escriben en `seg.bitacora` (no se puede borrar): las funciones reales corren en transacciones que se revierten, y el lado que confirma usa SQL directo que toma los mismos bloqueos.
  - Solo corren con `CONSULTORIO_PRUEBAS_CONCURRENCIA=1`, como variable del proceso de pruebas o en `pruebas.local.runsettings` (raíz del backend, ignorado por Git; plantilla `pruebas.local.example.runsettings`). Sin eso se omiten.
- Nunca imprimir credenciales ni cadenas de conexión.

### Dónde corren las pruebas (Fase 10)

- **Nunca contra `clinica_kw1m`.** Las pruebas leen solo `ConnectionStrings:Pruebas` y se omiten si falta, si apunta a `clinica_kw1m` o si la base no termina en `_pruebas` (`CandadoPruebas`).
- La base `consultorio_pruebas` va en la misma instancia de Render que producción: **las corridas completas de pruebas van siempre fuera del horario de atención.**
- Una migración se aplica y se prueba primero en `consultorio_pruebas` (cuando exista) y después en `clinica_kw1m`. Si crea una tabla o una escritura nueva, lleva su `GRANT` a `consultorio_api`.

### Conexión de la API y de las pruebas (excepción acotada a la regla fija)

- En Render, la API toma la conexión de las variables de entorno del servicio.
- En local, **solo el proceso de la API y el de las pruebas** leen `conexion.local.json`, en la raíz del backend. Ese archivo está ignorado por Git, lo crea y lo mantiene el usuario, y su plantilla sin valores es `conexion.local.example.json`.
- **El agente nunca abre, lee, imprime ni edita `conexion.local.json`**, y no lo usa para trabajar con la base. Eso sigue siendo solo con el MCP.

## Git

- Rama de trabajo: `dav_cambios` en ambos repos. Nunca commit ni push a `main`.
- **REGLA FIJA: el agente nunca hace push ni fusiones a `main`.** Ni push a `dav_cambios`, ni merge, rebase o push hacia `main`, aunque se le pida dentro de una tarea. El push a `dav_cambios` y la publicación a `main` los hace siempre el usuario.
- Al terminar cada fase, el agente solo dice **"listo para publicar"** e indica qué repos cambiaron (backend, frontend o ambos).
- **Hook local que rechaza commits en `main`** (en los dos repos): `.githooks/pre-commit` está versionado, pero solo se activa con la configuración local `git config core.hooksPath .githooks` (ya puesta en las copias de trabajo actuales; en un clon nuevo hay que ponerla). Si la rama actual es `main`, el commit se rechaza con un mensaje y los cambios quedan en la copia de trabajo. `.gitattributes` fija LF para `.githooks/*`. No se salta con `--no-verify`. En la Fase 10 el usuario lo desactiva para fusionar a `main` (ver `docs/plan.md`); el agente no lo toca.
- Commits separados por repo y por paso lógico. Si un cambio toca ambos repos, usar el mismo prefijo: `fase<N>(<pantalla>): ...`.
- Render despliega automáticamente desde `main`: por eso la publicación queda solo en manos del usuario.
- Nunca subir `.env`, `conexion.local.json`, `.mcp.json` con credenciales, `appsettings.*.json` con secretos ni `.claude/settings.local.json`.
- **Prohibido ejecutar comandos que borren archivos ignorados o sin seguimiento**: `git clean` (en especial `-x` y `-X`), `git stash -u`/`--include-untracked` y `git stash -a`/`--all`. Ahí viven `conexion.local.json`, `.env` y `pruebas.local.runsettings`, que no se recuperan desde Git.
- Antes de cambiar de rama, revisar que la rama destino no tenga versionado un archivo local ignorado: al volver de ella, Git lo borra del disco. (Así se perdió `conexion.local.json`: estaba versionado en `main`.)
