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

**Ambigüedades de la especificación (a confirmar)**
1. **Alcance del cierre de mes** (D7): la especificación nombra EGR-01, INV-02, FAC-04 y EGR-02 "y cualquier otra función que modifique operaciones fechadas". No dice si incluye lo clínico (citas, atenciones, recetas, notas aclaratorias, constancias, adjuntos).
2. **Cantidades de inventario:** ¿enteras o con decimales (por ejemplo, 0.5 frasco)?
3. **"Administrador" para las reglas de SEG** (último administrador, notas aclaratorias, anular constancias): se asume = usuario con el rol de sistema Administrador.
4. **Diferencias en el cierre de caja:** solo se registran con observación; no generan gasto ni ingreso (pendiente con el contador, §9.8).
5. **Documento con total 0:** se bloquea según §7, a la espera del contador (§9.4).

---

## Decisiones pendientes antes de la Fase 1

Cada una con su recomendación. Marcar la opción elegida y la fecha.

### D1 · Qué hacer con lo que ya existe
Objetos en la base (`seg.rol` 4 filas, `seg.usuario` 1, `seg.bitacora` 13, `cfg.fn_ahora`, 4 funciones `seg.usp_*`) y código (`database/`, `aplicar.mjs`, clases del login).
- **Recomendación:** rehacer desde `V001` con las convenciones nuevas. Autorizar el `DROP` de esas tres tablas (solo tienen datos de prueba) y de las funciones, en una migración propia de la Fase 1. Reutilizar en el backend lo que sirve (middleware, `ApiResponse`, `TokenService`, hasher) adaptándolo, y retirar `database/` y `aplicar.mjs`.
- Alternativa: renombrar las tablas a `snake_case` con `ALTER` y conservar las filas. Más trabajo para datos que no tienen valor.

### D2 · Cómo se aplican las migraciones
El MCP es de solo lectura, así que `CLAUDE.md` ("se aplica con el MCP") no se puede cumplir tal cual.
- **Recomendación:** migrador propio en .NET (`backend/Consultorio.Migrador`, consola pequeña con Npgsql) con `public.schema_migrations`, checksum SHA-256 y `pg_advisory_lock`. En desarrollo lo ejecuto yo después del commit; en Render, como *Pre-Deploy Command* del Web Service (una sola vez por despliegue, no por instancia). El MCP queda para verificar. Ajustar el texto de `CLAUDE.md`.
- Nota: el *Pre-Deploy Command* de Render solo existe en planes de pago; en `free` las migraciones se aplican a mano con el migrador antes de hacer merge a `main`.
- Alternativas: (a) DbUp (librería madura, pero usa su propia tabla de control); (b) darle permisos de escritura al MCP (no recomendado: cualquier consulta de inspección podría modificar producción).

### D3 · Dónde guardar los adjuntos clínicos (y los comprobantes de gastos)
- **Recomendación:** almacenamiento de objetos compatible con S3 (por ejemplo Cloudflare R2 o AWS S3), *bucket* privado con versionado, acceso solo a través de la API. En la base, metadatos y clave del objeto (`cli.adjunto`). En desarrollo, una implementación en disco local detrás de la misma interfaz. Ventajas: no depende del servicio de Render, permite redeploys sin interrupción y tiene respaldo independiente.
- Alternativa: *Persistent Disk* de Render (requiere plan de pago, ata el servicio a una sola instancia, impide despliegues sin interrupción; snapshots diarios). Más simple, aceptable para un consultorio pequeño.

### D4 · Librería y base para las pruebas
- **Recomendación backend:** xUnit v3 + `Microsoft.AspNetCore.Mvc.Testing` (`WebApplicationFactory`) + aserciones de xUnit (FluentAssertions 8 ya no es gratuita para uso comercial). Las pruebas de integración y concurrencia necesitan datos confirmados entre conexiones, lo que no encaja con "rollback" sobre la base de producción. Propuesta: una **base de pruebas aparte** `clinica_pruebas` en la misma instancia de Render (el usuario puede crear bases), que el migrador reconstruye desde `V001` antes de cada corrida; así también se prueba que la base se reconstruye desde Git. Las pruebas que toquen `clinica_kw1m` serán solo de lectura.
- Alternativa: instalar Docker Desktop y usar Testcontainers con PostgreSQL 18 local (pruebas más rápidas y aisladas, sin depender de la red).
- **Frontend:** ESLint (config plana de Vite). Vitest solo para utilidades puras (formatos, total en letras si se duplica en el cliente); sin pruebas de componentes por ahora.

### D5 · Planes de Render
- Confirmar el plan de la base: las bases `free` de Render vencen a los 30 días de creadas. Como se construye directamente sobre ella, **recomiendo pasarla a un plan de pago ahora** (o al menos antes de la Fase 4, cuando empiezan los datos clínicos), con respaldos.
- El Web Service está en `free` (se duerme tras 15 min, sin disco ni pre-deploy). Recomiendo plan de pago desde la Fase 10.

### D6 · Administrador inicial
- **Recomendación:** no versionar ningún hash de contraseña. El migrador crea el usuario `admin` solo si no existe ningún administrador, con la contraseña tomada de una variable de entorno de un solo uso (`ADMIN_CONTRASENA_INICIAL`) y `debe_cambiar_contrasena = true`.
- Alternativa: seed con el hash de una contraseña temporal conocida (más simple; el hash queda en Git).

### D7 · Alcance del bloqueo por mes cerrado
- **Recomendación:** aplica a todo lo que tiene efecto financiero o de inventario: documentos (`fac`), caja, compras, ajustes, consumos y gastos (`inv`, `egr`). Lo clínico (citas, atenciones, recetas, notas aclaratorias, constancias, adjuntos) no se bloquea, porque ya tiene sus propias reglas de fecha y no entra en REP-03.

### D8 · Tipo de las columnas de fecha y hora
- **Recomendación:** `timestamp(0)` sin zona en hora local de Honduras, siempre con `cfg.fn_ahora()`. Coincide con lo que ve el usuario, simplifica reportes por día y mes, y Honduras no tiene horario de verano. `timestamptz` solo en `schema_migrations`.
- Alternativa: `timestamptz` en todo y conversión en cada consulta.

### D9 · Frontend
- **Recomendación:** JavaScript (la especificación habla de `services/*.js`), React Router 7 en modo librería, CSS propio sin librería de componentes, sesión en `sessionStorage`. Static Site de Render con rewrite SPA.
- Alternativa: TypeScript (más seguridad de tipos, más trabajo inicial).

### D10 · Excel de REP-04 (puede decidirse en la Fase 8)
- **Recomendación:** generarlo en el backend con ClosedXML (licencia MIT).

### D11 · Documentos sin commit
- `docs/especificacion.md` y los cambios de `CLAUDE.md` (en ambos repos) son tuyos y no están en Git. En esta sesión solo se hizo commit de `plan.md`, `database.md` y `progreso.md`. **Recomendación:** que los incluya en un commit aparte (`fase0: especificación y CLAUDE.md`) con tu visto bueno.

### Orden de fases
- Se siguió `docs/especificacion.md` §1, que difiere de la solicitud de la Fase 0 en tres puntos (hora de Honduras en la Fase 1, listados con tope desde la Fase 2, IMP-04 en la Fase 9). Ver el final de `docs/plan.md`. Confirmar.
