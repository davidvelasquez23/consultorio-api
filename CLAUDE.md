# Consultorio médico: API (.NET 10 + Dapper)

Backend del sistema de gestión de consultorio médico (Honduras).
Estamos en la **Fase 10**: migración de SQL Server a PostgreSQL en Render
(base `clinica_kw1m`) y puesta en producción.

## Documentos que mandan

- `docs/plan-fase10-postgresql.md`: especificación funcional completa y plan de la Fase 10. **Es la fuente de verdad.**
- `docs/database.md`: esquema de base, procedimientos y códigos de error.
- `docs/plan.md`: plan general del sistema.
- `docs/progreso.md`: bitácora de avance. Leerla al iniciar cada sesión y actualizarla al cerrar cada etapa.

## Repositorios

| Repo | Ruta | Contenido |
|---|---|---|
| Backend (este) | `C:\proyectos\consultorios\consultorio backend\consultorio-api` | .NET 10 Web API, Dapper, migraciones, pruebas |
| Frontend | `C:\proyectos\consultorios\consultorio frontend\consultorio` | React + Vite, una carpeta por módulo |

El frontend está agregado como directorio adicional. Solo se modifica cuando
un cambio del backend lo exige; los contratos `{ success, data, message, errors }`
y `{ items, totalFilas, limite, truncado }` no cambian.

## Comandos

```powershell
dotnet build
dotnet test
# frontend
cd "C:\proyectos\consultorios\consultorio frontend\consultorio"; npm run lint; npm run build
```

(Si los comandos reales del proyecto son otros, corregir esta sección.)

## Arquitectura que se conserva

- Controller delgado → Service → Repository (Dapper). `[Permiso("PANTALLA","ACCION")]` en cada endpoint.
- Consultas siempre parametrizadas. Nada se borra: los registros cambian de estado.
- Errores de negocio con códigos 510xx–518xx según esquema (`seg`, `cfg`, `cat`, `pac`, `cli`, `inv`, `fac`, `egr`, `rep`). Nunca exponer excepciones ni detalles de la base.
- Confirmaciones (por ejemplo, facturar sin stock) responden 409.
- Hora de Honduras: una sola fuente en la base (equivalente a `cfg.fn_Ahora()`) y `TimeProvider` en el backend. En Linux/Render usar la zona IANA `America/Tegucigalpa`.
- Orden global de bloqueos: cierre de mes → sesión de caja → tipo de documento → CAI → documento → salida de caja → compra o consumo → artículos → egreso.

## Reglas de trabajo (obligatorias)

1. **No reconstruir desde cero** ni reemplazar módulos que funcionan. Adaptar.
2. **No inventar reglas** clínicas, fiscales ni contables. Si algo es ambiguo, documentarlo en `docs/progreso.md` y preguntar.
3. **No agregar funcionalidades** que no estén en el plan.
4. Trabajar **por etapas** (ver `docs/progreso.md`). Al terminar una etapa: pruebas en verde, actualizar `docs/progreso.md`, commit y detenerse a esperar revisión.
5. No dar por migrado un módulo hasta que sus pruebas pasen contra PostgreSQL.

## Base de datos y MCP

- El MCP de PostgreSQL apunta a Render. **Antes de cualquier escritura**, confirmar motor, servidor y base (`clinica_kw1m`) y pedirme autorización explícita.
- Todo cambio de esquema va primero como **migración versionada en Git**; el MCP no sustituye el control de versiones.
- **Prohibido:** `DROP`, `TRUNCATE`, `DELETE` masivo, reiniciar secuencias o cualquier operación destructiva.
- Las pruebas de integración corren contra un PostgreSQL **local**, nunca contra Render.
- Nunca imprimir credenciales ni cadenas de conexión (ni en código, ni en logs, ni en documentos).

## Git

- Dos repos independientes. Trabajar en la rama `fase-10-postgresql` en **ambos**. Nunca commit ni push a `main`.
- Commits separados por repo y por paso lógico. Si un cambio toca ambos, usar el mismo prefijo: `fase10(<esquema o pantalla>): ...`.
- **No hacer push** salvo que yo lo pida (Render despliega automáticamente desde `main`).
- Nunca subir `.mcp.json` con credenciales, `.env`, ni `.claude/settings.local.json`.
