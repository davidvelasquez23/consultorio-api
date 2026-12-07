# Consultorio médico: API (.NET 10 + Dapper + PostgreSQL)

Backend de un sistema de gestión de consultorio médico en Honduras.
**Proyecto nuevo, construido desde cero sobre PostgreSQL.** No existe ni
existió una versión en SQL Server en este repo.

## Documentos

- `docs/especificacion.md`: **especificación funcional** (módulos, pantallas, reglas de negocio, decisiones). Es la fuente de verdad de *qué* hace el sistema.
  - La sección 1 tiene las fases de construcción y la sección 12 cómo se trabaja.
- `docs/plan.md`: plan de construcción por fases (lo crea la Fase 0).
- `docs/database.md`: esquema real de la base, funciones y códigos de error. Se mantiene al día en cada fase.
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
- Orden global de bloqueos: cierre de mes → sesión de caja → tipo de documento → CAI → documento → salida de caja → compra o consumo → artículos → egreso.

## Reglas de trabajo

1. Construir **por fases** (ver `docs/plan.md`). Una fase por sesión. Al terminar: pruebas en verde, actualizar `docs/progreso.md` y `docs/database.md`, commit y **detenerse** para revisión.
2. **No inventar reglas** clínicas, fiscales ni contables. Si algo es ambiguo, anotarlo en `docs/progreso.md` y preguntar.
3. **No agregar funcionalidades** fuera de la especificación (ver sección 8 "Fuera de alcance").
4. Cada regla de negocio lleva su prueba automática.

## Base de datos y MCP

- Se trabaja **directamente** sobre PostgreSQL en Render, base `clinica_kw1m`, accesible por el MCP. Es un servicio de producción, pero el sistema aún no está en uso, así que se construye ahí.
- Al iniciar cada sesión, confirmar con el MCP que la conexión es a `clinica_kw1m`.
- Todo objeto (esquemas, tablas, funciones, índices, seeds) se escribe **primero** como migración versionada en `db/migrations/` (`V001__descripcion.sql`, `V002__...`), se hace commit y **después** se aplica en la base con el MCP. La base siempre se puede reconstruir desde Git.
- Llevar en la base una tabla de control de migraciones aplicadas (por ejemplo `public.schema_migrations`) para no aplicar dos veces la misma.
- Durante la construcción se pueden crear y alterar objetos libremente.
- Prohibido sin mi autorización explícita: `DROP` de esquemas o tablas con datos, `TRUNCATE` y `DELETE` masivo.
- Las pruebas automáticas que escriban en la base usan transacciones con rollback. Los datos de prueba que queden se marcan y se limpian antes de la puesta en producción (Fase 10).
- Nunca imprimir credenciales ni cadenas de conexión. En la API la conexión sale de variables de entorno (Render) o de user-secrets (local).

## Git

- Rama de trabajo: `dav_cambios` en ambos repos. Nunca commit ni push a `main`.
- Commits separados por repo y por paso lógico. Si un cambio toca ambos repos, usar el mismo prefijo: `fase<N>(<pantalla>): ...`.
- **No hacer push** salvo que yo lo pida (Render despliega automáticamente desde `main`).
- Nunca subir `.env`, `.mcp.json` con credenciales, `appsettings.*.json` con secretos ni `.claude/settings.local.json`.
