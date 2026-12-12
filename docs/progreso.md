# Bitácora de avance

> Leer al iniciar cada sesión; actualizar al cerrar cada fase.
> Plan detallado en `docs/plan.md`; convenciones y esquema en `docs/database.md`.

## Estado de las fases

| Fase | Contenido | Estado |
|---|---|---|
| 0 | Revisión de repos y base; `plan.md`, `database.md`, `progreso.md`; decisiones técnicas | Cerrada |
| 1 | Base del proyecto, migraciones, hora de Honduras, errores, login (SEG-01) y JWT | Terminada (2026-12-06) |
| 2 | Seguridad (SEG-02 a SEG-06), permisos y menú dinámico | Terminada (2026-12-06), en revisión |
| 3 | Configuración (CFG-01 a CFG-04) y mantenimientos (MNT-01 a MNT-08) | Terminada (2026-12-06): 3A y 3B |
| 4 | Pacientes, agenda y expediente (PAC-01, PAC-02, CLI-01 a CLI-05, IMP-01 a IMP-03) | **Terminada (2026-12-07):** 4A y 4B con sus revisiones; adjuntos en Cloudflare R2 funcionando |
| 4C | Varias sucursales (CFG-06), operando con una | **Terminada (2026-12-07)**, en revisión |
| 5 | Inventario (INV-01 a INV-05): 5A y 5B | **Terminada (2026-12-07):** 5A y 5B, en revisión |
| 6 | Facturación (FAC-01 a FAC-04) y hoja matricial: 6A y 6B | **Terminada:** 6A (2026-12-07) y 6B (2026-12-08), en revisión |
| 7 | Egresos (EGR-01, EGR-02) y revisión de listados con tope | **Terminada (2026-12-08)**, en revisión |
| 8 | Reportes (REP-01 a REP-10) y dashboard (DSH-01): 8A y 8B | **Terminada:** 8A (2026-12-11) y 8B (2026-12-12), revisadas |
| 9 | Cierre de mes (CFG-05), notas aclaratorias, constancias (IMP-04), caja (FAC-05) y ajustes de pantallas: 9A, 9B, 9C y 9D | **Terminada (2026-12-12):** 9A y 9B revisadas; 9C (cierre de mes) y **9D (ajustes de pantallas) terminadas**, en revisión |
| 10 | Puesta en producción en Render: partes A a E | **En curso:** 10B (técnica) hecha el 2026-12-12; 10A, del usuario |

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
| D3 | **Cloudflare R2** (Fase 4), bucket privado `consultorio-adjuntos`; en local, la carpeta `almacen/` si no hay variables de R2 |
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

---

## Fase 1 · 2026-12-06

### MCP probado en real
- Conexión confirmada a `clinica_kw1m` (PostgreSQL 18.7).
- Escritura: se creó `public.prueba_mcp`, se insertó y leyó una fila.
- Candado: rechazó el `DROP` sin marca. Con `/* autorizado */` (autorizado por el usuario solo para ese `DROP`) se borró la tabla.
- Corrección (`3d26fbf`): el MCP devolvía `timestamp` sin zona y `date` corridos por la zona de Windows (hora de Honduras con "Z"). Ahora los devuelve como texto. **Requiere recargar VS Code.**

### D1: limpieza ejecutada
- `db/scripts/001__limpieza_objetos_previos.sql` (`dac76c6`), escrito a partir del inventario real: `seg.bitacora` (13 filas), `seg.usuario` (1), `seg.rol` (4), sus secuencias e índices, `cfg.fn_ahora()` y las cuatro `seg.usp_*`. Sin `CASCADE`.
- Ejecutado con `ejecutar_script` (autorizado por el usuario en esta sesión). Verificado: `seg`, `cfg` y `public` sin objetos.

### Colores empresariales (nueva funcionalidad del usuario)
- Especificación §4.2 (CFG-01 y reglas) y SEG-01; plan de las Fases 1, 3, 4, 6, 8 y 9 (`1b3977b`).
- Valores predeterminados **propuestos por el agente** (el usuario no los fijó): primario `#1F5F8B`, secundario `#2A9D8F`. Con la regla de contraste, el texto sale blanco sobre el primario y negro sobre el secundario. **Pendiente de confirmar.**
- Texto calculado: blanco o negro, el de mayor contraste según WCAG 2.x (empate: blanco). Con esa regla siempre se alcanza al menos 4.5:1.

### Base de datos
- V001 a V004 aplicadas con `aplicar_migracion`, registradas con checksum y verificadas en el catálogo (detalle en `docs/database.md` §9).
- `V002` falló la primera vez por el candado: tomó `BEFORE TRUNCATE` de un trigger como un `TRUNCATE`. Como no se había aplicado (todo o nada), se quitó ese trigger (`e2471fe`) y se aplicó. No se usó `/* autorizado */`.
- Administrador inicial `admin`: la contraseña temporal se entregó solo en la conversación; en Git está solo el hash.
- Lógica de login, sesión, bitácora inmutable, colores y hora verificada con el MCP en un bloque `DO` con `ASSERT` que termina en error a propósito (se revierte todo). Pasó completo; la base quedó igual.

### Backend (`ab56872`)
- `IDb` (Dapper, snake_case → PascalCase) sobre funciones; se retiraron `EnvLocal`, `SqlExecutor` y la carpeta `database/`.
- Conexión: `conexion.local.json` solo en desarrollo; `DATABASE_URL` en Render. Sin clave JWT en desarrollo, la API genera una temporal; en producción exige `Jwt__Clave`.
- Middleware: 510xx–518xx según `HINT`, 23505 por restricción, el resto 500 genérico.
- JWT con `VersionSesion` validada en la base en cada petición; todo endpoint exige token salvo `[AllowAnonymous]`; límite de 10 logins por minuto por IP (configurable); `/health`.
- Endpoints: `POST /api/auth/login`, `GET /api/auth/yo`, `GET /api/sistema/fecha`, `GET /api/sistema/consultorio-publico`.
- Pruebas: `dotnet test --project backend/Consultorio.Tests` (xUnit v3 con Microsoft.Testing.Platform, `backend/global.json`).

### Frontend (`5ccd9a9`)
- Colores solo por variables CSS (`src/tema/tema.css`); una prueba recorre `src/` y falla si encuentra un color fijo.
- Al cargar: `consultorio-publico` → aplica colores, calcula el texto, título de la pestaña; recién entonces muestra el login.
- React Router 7 con módulos en `React.lazy`, layout (menú en primario, encabezados en secundario), `api()` (401 → login, 409 con confirmación, 423), sesión en `sessionStorage`, ESLint plano y Vitest.

### Pruebas
| Conjunto | Resultado |
|---|---|
| Backend sin base (hasher, middleware, reloj, JWT sin token, health, límite del login) | 18 de 18 en verde |
| Backend con base (login, bloqueo, sesión, fecha, consultorio, bitácora, colores) | **30 omitidas: no existe `conexion.local.json`** |
| Frontend (`npm test`): contraste, aplicación de colores, predeterminados, sin colores fijos | 9 de 9 en verde; `npm run lint` y `npm run build` limpios |

### Pendientes
1. **`conexion.local.json` no existe** en `C:\proyectos\consultorios\consultorio backend\consultorio-api\` (solo está la plantilla). Crearlo ahí, con `ConnectionStrings:Consultorio` en formato Npgsql, y correr `dotnet test --project backend/Consultorio.Tests`. La fase no se cierra hasta que las 48 pasen.
2. Confirmar los colores predeterminados `#1F5F8B` / `#2A9D8F`.
3. Render (lo hace el usuario): en el Static Site del frontend, regla *Rewrite* `/*` → `/index.html` (Redirects/Rewrites). Render no lee archivos `_redirects`.
4. Recargar VS Code para que el MCP tome la corrección de fechas.
5. Candado: no distingue `BEFORE/AFTER TRUNCATE` de un trigger. Se puede corregir en `mcp/candado.mjs` si el usuario lo aprueba.

---

## Fase 1 · Segunda ronda (2026-12-06)

**Respuestas del usuario:** creó `conexion.local.json` (con la URL externa de Render), agregó el *Rewrite* en Render, recargó VS Code y **confirmó los colores `#1F5F8B` / `#2A9D8F`**.

**Hecho**
- `b50557f`: la API y las pruebas aceptan la URL `postgres://`/`postgresql://` (se convierte: puerto 5432 por defecto, `SSL Mode=Require` salvo otro `sslmode`) o el formato Npgsql. Prueba unitaria con URLs inventadas. Plantilla `.example` actualizada.
- `2d35338`: el candado ya no confunde `BEFORE/AFTER TRUNCATE` (ni `... OR TRUNCATE`) de un trigger con un `TRUNCATE`. Suite `mcp/candado.test.mjs` (`npm run test:mcp`): 11 de 11.
- `7f945c7`: `V005__seg_bitacora_proteger_truncate.sql` (trigger `BEFORE TRUNCATE` → 51001). **No aplicada:** el MCP en ejecución cargó el candado anterior y la rechazó (todo o nada: no quedó nada aplicado).
- Prueba `La_bitacora_no_se_vacia_con_TRUNCATE`. Se corrigió la prueba de `cfg.fn_error`, que usaba `51999` (fuera de rango; la función lo rechazó correctamente).
- API levantada en local: `/health` 200, `consultorio-publico` con nombre y colores, `sistema/fecha` sin token 401, CORS para `localhost:5173`. No se probó el login con `admin` (escribiría en la bitácora real).

**Pruebas**
| Conjunto | Resultado |
|---|---|
| Backend (`dotnet test --project backend/Consultorio.Tests`) | 54 de 55, ninguna omitida. Falla solo `La_bitacora_no_se_vacia_con_TRUNCATE` hasta aplicar V005 |
| Candado del MCP | 11 de 11 |
| Frontend | 9 de 9; lint y build limpios |
| Base después de las pruebas | Sin datos de prueba (1 usuario, 4 roles, 1 registro de bitácora) |

**Pendiente para cerrar la Fase 1**
1. Recargar VS Code (el MCP toma el candado corregido).
2. Aplicar y verificar V005 con el MCP; correr las 55 pruebas; marcar la fase como terminada.

---

## Fase 1 · Cierre (2026-12-06)

- El usuario recargó VS Code. `V005__seg_bitacora_proteger_truncate.sql` aplicada con `aplicar_migracion` (checksum `41b16567…`) y verificada: `tg_bitacora_proteger_truncate` (`BEFORE TRUNCATE … FOR EACH STATEMENT`) en `seg.bitacora`.
- El candado corregido sigue bloqueando un `TRUNCATE seg.bitacora` real.
- Pruebas: backend **55 de 55, ninguna omitida**; candado 11 de 11; frontend 9 de 9; `npm run lint` y `npm run build` limpios.
- La base quedó sin datos de prueba: 1 usuario (`admin`), 4 roles y 1 registro de bitácora (el del seed).

**Fase 1 terminada.** Siguiente: Fase 2 (SEG-02 a SEG-06, permisos y menú dinámico), cuando el usuario dé el OK.

---

## Fase 2 · Decisiones (2026-12-06)

| # | Decisión |
|---|---|
| F2-1 | El rol `es_sistema` (Administrador) tiene **siempre todos** los permisos, implícitos; su fila en SEG-04 no se edita |
| F2-2 | Médico, Recepción y Cajero empiezan **sin permisos**; el administrador los asigna en SEG-04 (especificación §11) |
| F2-3 | La contraseña temporal del reseteo la **genera el sistema** cumpliendo la política y se muestra **una sola vez** al administrador |
| F2-4 | Tope de los listados: **200 filas**. Bitácora: páginas de **50** |
| F2-5 | Acciones aplicables por pantalla: tabla en `docs/database.md` §11. Correcciones del usuario: INV-03 y INV-04 con `IMPRIMIR`; FAC-05 con `ANULAR` (salidas de caja); CFG-05 con `VER`, `EDITAR` (cerrar el mes) y `ANULAR` (reabrir, siempre sin caché) |

---

## Fase 2 · 2026-12-06

Conexión confirmada con el MCP: `clinica_kw1m`.

### Base de datos (`5554ab9`)

- `V006__seg_pantallas_y_permisos.sql` (`518d66a3…`), `V007__seg_usuarios.sql` (`f7edbac4…`) y `V008__seg_roles_permisos_bitacora.sql` (`a1d8fe84…`), aplicadas con `aplicar_migracion` y verificadas con el MCP:
  - 46 pantallas (4 habilitadas) y 118 acciones aplicables.
  - El Administrador tiene 118 permisos efectivos y un menú de 4 pantallas; los demás roles tienen 0.
  - Los índices nuevos de la bitácora existen.
- Detalle de objetos y códigos 51004–51010 en `docs/database.md` §9 y §10. Acciones por pantalla en §11.
- **Agregado por mí, para revisión:** columna `seg.pantalla.habilitada`. Las 46 pantallas y sus acciones quedan cargadas desde ya, así la matriz de SEG-04 está completa y los permisos se pueden asignar antes. El menú solo muestra las pantallas habilitadas, para no tener enlaces a pantallas que aún no existen. Cada fase habilita las suyas con una migración. En SEG-04 las no habilitadas llevan la etiqueta "Próximamente".

### Backend (`19d3000`, `2f3266a`)

- Atributo `[Permiso]` con caché de 5 minutos por rol, medida con `TimeProvider`.
  - `ANULAR` va siempre a la base.
  - Guardar la matriz o cambiar el estado de un rol invalida su caché, así el cambio aplica de inmediato.
- En cada petición, la sesión se carga de la base con `fn_sesion_obtener`: el rol y la marca de "debe cambiar contraseña" no salen del token.
- Quien debe cambiar la contraseña recibe 403 en todo endpoint con `[Permiso]`. Solo puede usar `/api/auth/yo`, `/api/seg/menu`, `/api/sistema/fecha` y `/api/auth/cambiar-contrasena`.
- `POST /api/auth/cambiar-contrasena`:
  - Verifica la contraseña actual y aplica la política: 8 o más caracteres, con mayúscula, minúscula y número, y distinta de la actual.
  - Sube `version_sesion` y devuelve un token nuevo. El anterior y las demás sesiones dejan de valer.
- Usuarios, roles, permisos, menú y bitácora, con las rutas `/api/seg/...`.
  - Al crear un usuario o resetear su contraseña, el sistema genera una contraseña temporal de 12 caracteres. Se devuelve una sola vez y nunca va a la bitácora.
- Listados con tope de 200 filas (`{ items, totalFilas, limite, truncado }`). La bitácora va en páginas de 50.
- **Corrección durante la fase (`2f3266a`):** la matriz de SEG-04 leía los permisos efectivos, y un rol inactivo no tiene ninguno. Su matriz salía vacía y guardarla habría borrado los permisos guardados. Ahora lee los guardados; la autorización sigue con los efectivos.

### Frontend (`cd97450`)

- Menú lateral dinámico desde `/api/seg/menu`, agrupado por módulo.
  - Cada ruta `/seg/SEG-0X` exige `VER`.
  - Los botones se muestran según `CREAR` y `EDITAR`.
- Si el usuario debe cambiar la contraseña, toda ruta lo lleva a `/seg/SEG-05`. Al cambiarla se guarda el token nuevo y se recarga el menú.
- Pantallas:
  - SEG-02: filtros, aviso de tope, crear y editar, activar o desactivar con confirmación, resetear. La contraseña temporal se muestra una sola vez.
  - SEG-03: roles; el botón de desactivar se deshabilita si el rol tiene usuarios activos.
  - SEG-04: matriz solo con las acciones aplicables. Marcar una acción marca `VER`; quitar `VER` quita las demás de esa pantalla. El rol de sistema se ve en solo lectura.
  - SEG-05: lista de reglas que se marcan mientras se escribe.
  - SEG-06: filtros (por defecto hoy en Honduras, tomado de la API), paginación y detalle antes/después.
- El módulo Seguridad es un solo chunk (`Seg.jsx`). Componentes compartidos: `Modal` (`<dialog>`) y `MensajeError`. Sin colores fijos.

### Pruebas

- Backend: **104 de 104, ninguna omitida**.
  - Unitarias: política de contraseñas, generador, caché de permisos con reloj manual, y una auditoría por reflexión. Esta verifica que cada endpoint tenga exactamente una declaración de acceso y que solo el login y `consultorio-publico` sean anónimos.
  - Integración con rollback, con las reglas de la base:
    - Último administrador: no se desactiva ni se le quita el rol.
    - Nadie se desactiva a sí mismo.
    - Un rol con usuarios activos no se desactiva; el rol de sistema tampoco.
    - No se asigna un rol inactivo.
    - Los roles nuevos nunca son de sistema.
    - Cambiar el rol o resetear la contraseña sube `version_sesion`.
    - Los permisos del administrador no se editan.
    - Solo se guardan acciones aplicables.
    - Quitar un permiso no borra la fila y queda en la bitácora con antes y después.
    - Un rol inactivo no tiene permisos efectivos.
    - El menú muestra solo pantallas habilitadas con `VER`.
    - Todo `[Permiso]` de la API existe en `seg.pantalla_accion`.
    - La bitácora guarda la IP y el antes/después, nunca el hash.
    - La bitácora se pagina.
  - HTTP:
    - Cambio de contraseña: el token nuevo funciona y el viejo da 401.
    - Errores 422: contraseña actual incorrecta, contraseña débil (con su lista de errores) e igual a la actual.
    - Quien debe cambiar la contraseña recibe 403 hasta que la cambia.
    - Crear un usuario y resetear su contraseña devuelven una temporal que sirve para entrar.
    - Último administrador por HTTP.
    - Tope de 200 con `truncado`.
    - 403 sin permiso; con permiso, aplica de inmediato.
    - Matriz de un rol inactivo.
    - Los permisos del administrador no se editan.
    - Bitácora de 50 en 50.
- Candado del MCP: 11 de 11.
- Frontend: **21 de 21**. Las 12 nuevas cubren `puede`, la redirección a SEG-05, la lógica de la matriz y la política de contraseñas.
- `npm run lint` y `npm run build` limpios.
- La base quedó sin datos de prueba: 1 usuario, 4 roles, 0 filas en `rol_permiso` y 2 registros de bitácora (el del seed y un `LOGIN` real de `admin` desde `::1`).

### Pendientes y notas para revisión

- "Ligar a un médico" (SEG-02) queda para la Fase 3, cuando exista `cat.medico` (plan, Fase 2 y Fase 3).
- Las pantallas no se probaron en el navegador contra la API. Las reglas están cubiertas por las pruebas HTTP y las funciones puras del frontend.
- `package-lock.json` del frontend aparece modificado solo por fin de línea (CRLF); no lo toqué ni lo incluí en el commit.

**Fase 2 terminada.** Siguiente: Fase 3 (CFG-01 a CFG-04 y MNT-01 a MNT-08), cuando el usuario dé el OK.

---

## Fase 3A · Decisiones (2026-12-06)

Alcance: CFG-01 a CFG-04, con la edición de los colores en CFG-01, y la estructura del cierre de mes (V012). MNT-01 a MNT-08 quedan para la Fase 3B.

| # | Decisión |
|---|---|
| F3-1 | CAI con formato `XXXXXX-XXXXXX-XXXXXX-XXXXXX-XXXXXX-XX` en hexadecimal; se guarda en mayúsculas |
| F3-2 | Los rangos no se cruzan entre CAIs del mismo establecimiento, punto de emisión y tipo. La fecha límite debe ser hoy o después. El número siguiente arranca en el inicial del rango y se puede corregir mientras no haya facturas |
| F3-3 | Alertas del CAI: `CAI_ALERTA_DIAS = 30` y `CAI_ALERTA_NUMEROS = 50` |
| F3-4 | Agenda: `AGENDA_HORA_INICIO = 08:00`, `AGENDA_HORA_FIN = 17:00`, `CITA_DURACION_MINUTOS = 30` |
| F3-5 | RTN del consultorio: opcional, 14 dígitos sin guiones |
| F3-6 | Teléfonos: un solo campo de texto |
| F3-7 | Leyendas: `leyenda_factura` y `leyenda_recibo`, texto libre. **Pendiente con el contador:** el texto de la leyenda del pie de la factura SAR (especificación §9.3) |
| F3-8 | Recibo interno: prefijo `RI-` editable y 6 dígitos fijos. De los tipos de documento solo se edita el nombre; no se desactivan |
| F3-9 | V012 (estructura de `cfg.cierre_mes` y `cfg.fn_periodo_verificar_abierto`) va en la Fase 3A |

## Fase 3A · 2026-12-06

### Base de datos (`aed2478`)

- V009 a V012 aplicadas con el MCP (`aplicar_migracion`) y verificadas con `query`: 6 tablas en `cfg`, 27 funciones, seeds de parámetros y tipos de documento, CFG-01 a CFG-04 habilitadas (el menú del administrador tiene 8 pantallas).
- `fn_numero_sar('000','001','01',1)` → `000-001-01-00000001`; recibo → `RI-000001`.
- Al cerrar la fase la base quedó sin datos de prueba: 0 CAIs, 0 cierres, 0 cambios de tipo de documento, recibo en `RI-`/1, colores predeterminados y parámetros en sus valores iniciales.

### Backend (`36f0534`)

- `ConfiguracionRepository`, servicios `ConsultorioService`, `CaiService`, `TiposDocumentoService`, `ParametrosService` y sus controladores (`/api/cfg/consultorio`, `/api/cfg/cai`, `/api/cfg/tipos-documento`, `/api/cfg/parametros`), con `[Permiso]` en cada endpoint.
- Logos por `multipart/form-data` (campo `archivo`); `Imagenes` detecta PNG/JPEG por los bytes y limita a 512 KB.
- `EstadoCai` calcula el estado (ACTIVO, POR_VENCER, POR_AGOTARSE, VENCIDO, AGOTADO, INACTIVO) y las alertas con `CAI_ALERTA_DIAS` y `CAI_ALERTA_NUMEROS`, con la fecha de Honduras de la base.

### Frontend (`cfbbba8`)

- Módulo `cfg` en su propio chunk, con los componentes de `src/componentes/`.
- CFG-01: datos generales, logos de login y factura, colores con vista previa y restauración.
- CFG-02: CAI activo con estado, barra de uso y alertas; historial; registrar y corregir con vista previa del número.
- CFG-03: nombre de los dos tipos; prefijo y correlativo del recibo, que solo sube.
- CFG-04: parámetros por grupo; se envía solo lo que cambió y se puede descartar.

### Pruebas

- Backend: 154 en verde (`dotnet test --project Consultorio.Tests`): unitarias (`ImagenesTests`, `EstadoCaiTests`), de base con rollback (`ConfiguracionBaseTests`) y HTTP (`ConfiguracionHttpTests`). Se ajustaron dos de la Fase 2: el menú ahora usa INV-01 como pantalla no habilitada y el conteo del menú del administrador sale de la base.
- Frontend: 48 en verde (helpers de `modulos/cfg/cfg.js`: colores, imágenes, numeración, CAI, parámetros); lint y build en verde.

### Pendientes y notas para revisión

- **Pendiente con el contador (F3-7):** texto de la leyenda del pie de la factura SAR.
- Los mínimos y máximos de los parámetros enteros (`CAI_ALERTA_DIAS` 1–365, `CAI_ALERTA_NUMEROS` 1–1 000 000, `CITA_DURACION_MINUTOS` 5–240) los propuse yo; el usuario los confirmó en la revisión.
- `facturas_emitidas` en `cfg.cai` decide si un CAI se puede corregir; quedó como requisito de la Fase 6 en `docs/plan.md` (se incrementa en la misma transacción de emisión).
- "Ligar a un médico" (SEG-02) sigue pendiente para la Fase 3B, con `cat.medico`.
- Vitest falla al cargar todas las suites si se ejecuta desde una ruta con la unidad en minúscula (`c:\…`); desde `C:\…` pasa. Es del entorno, no del código.

## Fase 3A · Cierre (2026-12-06)

- El usuario probó CFG-01 a CFG-04 en el navegador contra la API: funcionan.
- Rangos de los parámetros enteros confirmados (1–365 días, 1–1 000 000 números, 5–240 minutos).
- Correcciones visuales pedidas en la revisión (frontend):
  - `103ac7e`: en CFG-01 los logos caben en su marco de vista previa y ya no tapan "Cambiar" y "Quitar". El logo del login no se tocó.
  - `6570e3b`: regla para todas las tablas: encabezados fijos al hacer scroll (la tabla tiene alto máximo y scroll propio). Se notaba en la matriz de SEG-04. Toda tabla nueva debe usar el componente `Tabla`.
- `facturas_emitidas` anotado como requisito de la Fase 6 en `docs/plan.md`.
- Pendiente con el contador: texto de la leyenda del pie de la factura SAR (F3-7).

**Fase 3A terminada.** Siguiente: Fase 3B (MNT-01 a MNT-08), cuando el usuario dé el OK.

---

## Fase 3B · Decisiones (2026-12-06)

Alcance: MNT-01 a MNT-08 y "ligar a un médico" en SEG-02.

| # | Decisión |
|---|---|
| F3B-1 | **Médico:** título opcional (Dr., Dra.; para las impresiones), nombre, especialidad (texto libre, opcional), número de colegiación (opcional, único si se llena), teléfono, firma y sello (PNG/JPEG ≤ 512 KB). Un usuario se liga a un solo médico y un médico a un solo usuario. No se liga un médico inactivo; desactivar un médico no quita el vínculo |
| F3B-2 | **Servicio:** nombre único, precio sin ISV mayor que 0 (el servicio gratis lleva 100 % de descuento al facturar) e impuesto. Sin código |
| F3B-3 | **Artículo:** código opcional (texto, único si se llena, sin importar mayúsculas), nombre único, presentación opcional (texto libre: tableta, frasco, caja…), categoría, precio sin ISV mayor que 0, costo promedio ≥ 0 (0 para muestras médicas), impuesto, control de inventario y existencia mínima (entero ≥ 0, solo con control de inventario). La búsqueda también busca por código. Sin unidad de medida |
| F3B-4 | **Impuestos:** código fijo `EXENTO`, `ISV15`, `ISV18`, que decide la columna de los totales (exento, gravado 15, gravado 18) aunque cambie el porcentaje. El Exento queda en 0 % y su porcentaje no se edita. **No se crean ni se desactivan. Pendiente: el usuario lo confirma con el contador** |
| F3B-5 | **Formas de pago:** seed Efectivo, Tarjeta y Transferencia. Solo "Efectivo" lleva `es_efectivo`; viene en el seed, la marca no se cambia y esa forma no se desactiva (la caja depende de ella). Además, siempre queda al menos una forma activa |
| F3B-6 | **Categorías de gasto:** seed solo de las dos de sistema ("Compras de insumos" y "Consumo de insumos"), que no se editan ni se desactivan. Las demás las crea el usuario |
| F3B-7 | **Proveedor:** nombre obligatorio y único (sin importar mayúsculas ni tildes); RTN opcional, 14 dígitos, único si se llena; teléfono y contacto en texto libre |
| F3B-8 | **Nombres únicos** en todos los catálogos, sin importar mayúsculas ni tildes, también contra los inactivos |

## Fase 3B · 2026-12-06

Conexión confirmada con el MCP: `clinica_kw1m`.

### Base de datos (`7a6ddcc`, `627a7b4`)

- V013 a V016 aplicadas con `aplicar_migracion` y verificadas con `query`:
  - 8 tablas en `cat`, 52 funciones en `cat`, y `cfg.fn_texto_clave`, `cfg.fn_texto_contiene`, `seg.fn_usuario_medico_ligar` y `seg.fn_usuario_medico_listar`.
  - 14 índices únicos.
  - Datos iniciales: impuestos Exento 0, ISV 15 % e ISV 18 %; formas de pago Efectivo (`es_efectivo`), Tarjeta y Transferencia; categorías de gasto de sistema `COMPRAS` y `CONSUMO`.
  - MNT-01 a MNT-08 habilitadas: el menú del administrador tiene 16 pantallas.
- V013 falló la primera vez: una función `LANGUAGE sql` usaba `cat.articulo` antes de crearla. No quedó nada aplicado. Se movió la función en un commit nuevo (`627a7b4`) y se aplicó.
- Las reglas nuevas se verificaron en la base real con el MCP, en un bloque `DO` con `ASSERT` que termina en error a propósito (se revirtió todo). Pasaron:
  - 51203 (nombre repetido sin mayúsculas ni tildes), 51205, 51207, 51209, 51210, 51215, 51220, 51223, 51226, 51012 y 51011;
  - el vínculo se conserva al desactivar el médico;
  - la búsqueda por código y la bitácora.
- Al cerrar, la base quedó sin datos de prueba: `cat` solo con los datos iniciales, ningún usuario ligado y 0 registros de MNT en la bitácora.

### Backend

- `CatalogosRepository` y los servicios de cada catálogo (`Medicos`, `Servicios`, `Articulos`, `CategoriasArticulo`, `Impuestos`, `FormasPago`, `CategoriasGasto`, `Proveedores`).
- Controladores en `/api/cat/medicos`, `servicios`, `articulos`, `categorias-articulo`, `impuestos`, `formas-pago`, `categorias-gasto` y `proveedores`, con `[Permiso]` en cada endpoint. Activar o desactivar (`PUT …/{id}/estado`) usa `EDITAR`.
- `GET /api/cat/servicios/opciones` y `GET /api/cat/articulos/opciones` traen los impuestos y las categorías con el `VER` de su propia pantalla, sin exigir MNT-04 ni MNT-05.
- Firma y sello en `PUT`/`DELETE /api/cat/medicos/{id}/imagenes/{firma|sello}`, validados con `Imagenes` (PNG o JPEG por sus bytes, hasta 512 KB). El listado no trae las imágenes; el detalle sí.
- SEG-02:
  - `medicoId` al crear y editar;
  - columna "Médico" en el listado;
  - `GET /api/seg/usuarios/medicos-ligables`, con el `VER` de SEG-02.
  - Crear y ligar van en una sola sentencia SQL: si el médico no se puede ligar, el usuario no se crea. Editar y ligar también van juntos.
- El middleware traduce los índices únicos nuevos (23505) a mensajes de negocio.

### Frontend

- Módulo `mnt` en su propio chunk (`Mnt.jsx`), con un componente común, `PantallaCatalogo`:
  - filtros, aviso de tope y listado con `Tabla`;
  - crear y editar en un modal;
  - activar o desactivar con confirmación. El botón se deshabilita, con el motivo, en la categoría con artículos activos, en Efectivo y en las categorías de gasto del sistema.
- MNT-01: título con sugerencias (Dr., Dra.) y vista "En las impresiones: …"; firma y sello en su propio modal.
- MNT-03: código y presentación; filtro por categoría. Con movimientos, el costo y el control de inventario quedan deshabilitados; sin control de inventario, la mínima queda en 0.
- MNT-05: solo se editan nombre y porcentaje; el del Exento está deshabilitado.
- SEG-02: selector "Médico ligado". Los médicos ya ligados a otro usuario aparecen deshabilitados, con el nombre de ese usuario.

### Pruebas

| Conjunto | Resultado |
|---|---|
| Backend sin base | 53 de 53 en verde (`dotnet test --project backend/Consultorio.Tests`). La auditoría de endpoints cubre los nuevos: una sola declaración de acceso cada uno |
| Backend con base | **130 omitidas: `conexion.local.json` no existe** en la raíz del backend (solo está la plantilla). Incluyen las 21 nuevas de reglas (`CatalogosBaseTests`) y las 8 HTTP nuevas (`CatalogosHttpTests`), que aún no se han ejecutado nunca |
| Frontend | 57 de 57 (9 nuevas en `mnt.test.js`); `npm run lint` y `npm run build` limpios |

Para compilar y probar usé `--artifacts-path obj/art`, porque había una API local corriendo (proceso 61816) que bloquea `bin/…/Consultorio.Api.exe`. No la detuve.

### Pendientes y notas para revisión

1. **Crear `conexion.local.json`** en `C:\proyectos\consultorios\consultorio backend\consultorio-api\` y correr `dotnet test --project backend/Consultorio.Tests`. La fase no se cierra hasta que pasen todas, incluidas las 29 nuevas que nunca se han ejecutado.
2. **Pendiente con el contador (F3B-4):** que los impuestos no se desactiven. El usuario lo confirma.
3. **Prueba de concurrencia con dos conexiones (desactivar una categoría mientras otra conexión activa un artículo de esa categoría): no la escribí.** Con la regla de rollback, los datos que crea una transacción no los ve la otra, y en `cat` no hay datos confirmados que sirvan para el caso. El orden de bloqueos (categoría `FOR SHARE`/`FOR UPDATE` → artículo) está en las funciones y documentado. Para probarlo habría que dejar datos marcados `[PRUEBA]` confirmados en la base. Decide el usuario.
4. **Costo promedio en `cat.articulo`:** el plan de la Fase 5 lo ponía en `inv.existencia`. Lo dejé en el artículo porque MNT-03 lo edita antes de que haya inventario. Quedó como requisito de la Fase 5 en `docs/plan.md`, junto con reemplazar `cat.fn_articulo_tiene_movimientos`.
5. **Agregado por mí:** el código fijo de las categorías de gasto de sistema (`COMPRAS`, `CONSUMO`), para que las compras y los consumos de las Fases 5 y 7 las encuentren sin depender del nombre.
6. **Agregado por mí:** el bloqueo de 51213 cuando la mínima es mayor que 0 sin control de inventario; la pantalla la pone en 0 sola.
7. `OpcionDto` (`roles-asignables`) trae ahora `activo`, para mostrar en artículos las categorías inactivas en el filtro.
8. Las pantallas no se probaron en el navegador contra la API.

---

## Fase 3B · Cierre (2026-12-06)

### `conexion.local.json` borrado: causa

- **Ningún comando del agente lo borró.** Se revisaron las transcripciones de todas las sesiones de este repo: no hubo `git clean`, `git stash`, `git checkout -- …` ni borrados de ese archivo.
- **Causa:** el commit `dedf5f8` ("con", 2026-12-06 21:02, en `main`) versionó `conexion.local.json` a pesar del `.gitignore`. Luego se fusionó en `main` y se subió a `origin/main`. `dav_cambios` no lo tiene. Al volver de `main` a `dav_cambios` (21:04 y 21:58 en el reflog), Git borró del disco el archivo que `main` versiona y `dav_cambios` no.
- **Riesgo:** la cadena de conexión está en el historial de `main` y en el remoto. Decisión del usuario, pendiente:
  - cambiar la contraseña de la base en Render;
  - sacar el archivo de `main` y, si se quiere, de su historial.
  - El agente no lo hace: implica commit o push a `main`.
- Reglas nuevas en `CLAUDE.md`:
  - prohibido `git clean -x/-X` y `git stash -u/-a`;
  - revisar, antes de cambiar de rama, que la rama destino no versione archivos locales ignorados.

### Concurrencia (`CatalogosConcurrenciaTests`)

- El patrón nuevo para todas las fases está en `CLAUDE.md` y `docs/plan.md`.
- Dos pruebas, con dos conexiones reales:
  - **Activar un artículo mientras se desactiva su categoría.** Las funciones reales se bloquean entre sí (`FOR UPDATE` contra `FOR SHARE`). Si la desactivación se confirma mientras la activación espera, esta falla con 51210.
  - **Desactivar la categoría mientras se activa un artículo.** La desactivación espera. Si la activación se confirma, la desactivación falla con 51207.
- **Datos:** cada ejecución crea una categoría y un artículo marcados `[CONCURRENCIA] <guid>`, confirmados con `INSERT` directo, y los borra en el `finally`.
- **Bitácora:** las funciones reales corren en transacciones que se revierten. El lado que confirma usa SQL directo con los mismos bloqueos, así que no se escribe bitácora (no se puede borrar).
- **Cuándo corren:** solo con `CONSULTORIO_PRUEBAS_CONCURRENCIA=1`. Se toma de la variable del proceso o de `pruebas.local.runsettings` (ignorado por Git; plantilla `pruebas.local.example.runsettings`). La prueba lee el archivo ella misma, porque xUnit v3 sobre Microsoft.Testing.Platform no acepta `dotnet test --settings`.
- Se corrió una vez: 2 de 2 en verde. Después, el MCP confirmó 0 categorías y 0 artículos `[CONCURRENCIA]`, y 0 registros de MNT-03 y MNT-04 en la bitácora.

### Pruebas

| Conjunto | Resultado |
|---|---|
| Backend | **185 de 185, ninguna omitida** (`dotnet test --project Consultorio.Tests` desde `backend/`), con `conexion.local.json` y las 2 de concurrencia activas |
| Frontend | 57 de 57; `npm run lint` y `npm run build` limpios |
| MCP (`npm run test:mcp`) | 11 de 11 |

- **Dos pruebas de la Fase 3A fallaron la primera vez, por depender de los datos reales.** El consultorio ya tiene logo de login y un cambio de colores en la bitácora, hechos por el usuario en CFG-01.
- Se corrigieron solo las pruebas, dentro de su transacción revertida:
  - `SistemaTests` quita el logo antes de comprobar que sale nulo;
  - `ConfiguracionHttpTests` cuenta los cambios de colores de la bitácora antes y después.
- Las tres cosas agregadas por el agente (pendientes 4 a 6 de arriba) quedaron aprobadas por el usuario.
- Sigue pendiente con el contador:
  - que los impuestos no se desactiven (F3B-4);
  - la leyenda del pie de la factura (F3-7).

**Fase 3B terminada. Fase 3 terminada.** Siguiente: Fase 4 (pacientes, agenda y expediente), cuando el usuario dé el OK.

---

## Datos iniciales reales de los catálogos (2026-12-06)

- **Datos reales, no de prueba**, pedidos por el usuario antes de la Fase 4A.
  - Se cargaron con el MCP en una sola transacción, llamando a las funciones de `cat` (`fn_categoria_articulo_crear`, `fn_articulo_crear`, `fn_servicio_crear` y `fn_categoria_gasto_crear`), a nombre del usuario `admin` (id 1).
  - Pasaron las validaciones y quedaron en la bitácora: MNT-04 ×5, MNT-03 ×12, MNT-02 ×5 y MNT-07 ×6. No es una migración.
- **Categorías de artículos (5):** Medicamentos orales, Inyectables, Material de curación, Insumos médicos, Vitaminas y suplementos.
- **Artículos (12):** todos controlan inventario.
  - Exentos: AMOX500, ACET500, IBU400, LORA10, DICLO75, DEXA4, COMPB y VITC.
  - Con ISV 15 %: GASA, VENDA4, JER3 y GUANTE.
- **Servicios (5), todos exentos:**
  - Consulta general, L 500.00
  - Consulta de control, L 300.00
  - Curación, L 250.00
  - Aplicación de inyección, L 100.00
  - Toma de glucosa, L 80.00
- **Categorías de gasto (6, además de las dos de sistema):** Alquiler, Energía eléctrica, Agua, Internet y teléfono, Papelería y limpieza, Salarios.
- No se tocaron las formas de pago. No se cargaron médicos: los agrega el usuario.
- **Pendiente con el contador:** confirmar el impuesto de cada artículo y servicio (exento o ISV 15 %).

---

## Fase 4A · Decisiones (2026-12-06)

Alcance: PAC-01 (pacientes) y PAC-02 (agenda). El expediente y las impresiones (CLI-01 a CLI-05, IMP-01 a IMP-03) quedan para la Fase 4B.

| # | Decisión |
|---|---|
| F4A-1 | **Identificación opcional**, única por tipo cuando se llena. Identidad: 13 dígitos, guardada sin guiones y mostrada `0801-1990-12345`. Pasaporte: letras y números en mayúsculas, hasta 20 |
| F4A-2 | **Posible duplicado:** al crear o editar, si ya existe un paciente con los mismos nombres, apellidos y fecha de nacimiento (sin importar mayúsculas ni tildes), se muestra un **aviso** con el paciente existente y se permite continuar. No bloquea: la base responde 409 de confirmación y el usuario decide |
| F4A-3 | **Datos generales.** Obligatorios: nombres, apellidos, fecha de nacimiento (la edad se calcula) y sexo (F o M). Opcionales: teléfono, correo, dirección, contacto de emergencia (nombre y teléfono) y tipo de sangre (A+, A-, B+, B-, AB+, AB-, O+, O-) |
| F4A-4 | **RTN del paciente:** opcional, de 14 dígitos, **no único** (un niño puede facturar con el RTN de uno de sus padres) |
| F4A-5 | ~~Los pacientes no se desactivan~~ **Reemplazada en la Fase 9D:** se desactivan y reactivan con motivo |
| F4A-6 | **No se crean ni se reprograman citas en el pasado**, según la hora de Honduras |
| F4A-7 | **Duración de la cita:** por defecto `CITA_DURACION_MINUTOS`, editable en cada cita (de 5 a 240 minutos) |
| F4A-8 | **Atendida:** en la 4A se marca a mano (PAC-02 · `EDITAR`). Una cita atendida o cancelada ya no cambia |
| F4A-9 | **Días de atención:** parámetro nuevo `AGENDA_DIAS` en CFG-04, con valor inicial de lunes a sábado. No se permiten citas en los días que no estén incluidos |
| F4A-10 | **Para la Fase 4B:** una atención **no requiere cita** (pacientes sin cita) |

## Fase 4A · 2026-12-06

Conexión confirmada con el MCP: `clinica_kw1m`.

### Base de datos (`f348153`)

- **V017 a V020** aplicadas con `aplicar_migracion` y verificadas con `query`:
  - tablas `pac.paciente` y `pac.cita`, y 16 funciones en `pac`;
  - `cfg.fn_dia_codigo`, `cfg.fn_dia_nombre` y `cfg.fn_agenda_atiende`;
  - `uq_paciente_identificacion`, `ex_cita_medico`, `ex_cita_paciente`, `ix_paciente_nombre_completo` (trigramas) e `ix_paciente_duplicado`;
  - extensión `btree_gist` 1.8;
  - `AGENDA_DIAS = LU,MA,MI,JU,VI,SA`;
  - PAC-01 y PAC-02 habilitadas.
- **`AGENDA_DIAS` sin borrar restricciones:** es un parámetro `OPCION` con una columna nueva, `multiple`. Así no hubo que tocar `ck_parametro_tipo`, cosa que habría requerido un `ALTER … DROP CONSTRAINT`, bloqueado por el candado.
- **Cruces de citas:** los garantiza la base con restricciones de exclusión, además de la validación con mensaje. Así, dos citas simultáneas nunca quedan ambas guardadas.
- **Verificación con el MCP en la base real:** las reglas se probaron en un bloque `DO` con `ASSERT` que termina en error a propósito, así que todo se revirtió. Pasaron:
  - identificación única por tipo, formato, mayúsculas del pasaporte y normalización del correo y del tipo de sangre;
  - posible duplicado (409 `DUPLICADO`, con el número y la identidad del existente) y su confirmación;
  - búsqueda por palabras sin tildes, por identidad y por teléfono; fecha de nacimiento futura;
  - bitácora de pacientes y de citas;
  - cruces por médico y por paciente; citas seguidas permitidas; horario, domingo, pasado y duración;
  - atender una cita futura, motivo de la cancelación, una cancelada que ya no cambia, y el horario libre después de cancelar;
  - exclusión con `INSERT` directo (`ex_cita_medico`);
  - normalización de `AGENDA_DIAS` (`" do , lu,LU"` → `LU,DO`) y la regla de al menos un día.
- Después, la base quedó sin datos de prueba: 0 pacientes, 0 citas, 0 registros de PAC en la bitácora y `AGENDA_DIAS` intacto.

### Backend (`544d83c`)

- `/api/pac/pacientes`:
  - búsqueda con tope de 200, crear y editar;
  - `confirmarDuplicado` para guardar a pesar del aviso.
- `/api/pac/citas`:
  - `opciones`: médicos activos, horario, duración, días y el médico ligado al usuario;
  - `pacientes`: búsqueda desde la agenda con el `VER` de PAC-02, con tope de 20;
  - listado por rango, de 31 días como máximo;
  - crear, reprogramar (`PUT`), `cancelar` y `atender`. Las tres últimas usan `EDITAR`.
- La hora de la cita va sin zona (hora de Honduras); si llega con zona (`Z`), responde 400 en vez de moverla.
- Los parámetros de CFG-04 traen `multiple`. El middleware traduce `uq_paciente_identificacion`.

### Frontend (`3d3bd74`)

- Módulo `pac` en su propio chunk.
- **PAC-01:**
  - búsqueda rápida y tabla con edad y tipo de sangre;
  - formulario con identificación opcional (la identidad se formatea mientras se escribe);
  - aviso de posible duplicado con "Guardar de todos modos".
- **PAC-02:**
  - vista por **día** (una columna por médico, o un solo médico) o por **semana** (un médico, solo los días de atención);
  - franjas según `CITA_DURACION_MINUTOS`; los días que no se atienden salen rayados;
  - las franjas libres y futuras abren "Nueva cita", donde el paciente se busca o se crea ahí mismo (con PAC-01 · `CREAR`);
  - el detalle permite reprogramar, cancelar con motivo y marcar atendida (solo citas de hoy o anteriores);
  - tabla de citas del período, incluidas las canceladas;
  - si el usuario está ligado a un médico, la agenda abre en ese médico.
- **CFG-04:** `AGENDA_DIAS` con casillas por día.

### Pruebas

| Conjunto | Resultado |
|---|---|
| Backend sin base | 53 de 53 en verde (incluida la auditoría de endpoints, que cubre los nuevos) |
| Backend con base | **163 omitidas: `conexion.local.json` no existe.** Incluyen las nuevas: `PacientesBaseTests` (20), `PacientesHttpTests` (10) y `AgendaConcurrenciaTests` (2), que aún no se han ejecutado |
| Reglas en la base real | Verificadas con el MCP (ver arriba) |
| Frontend | 73 de 73 (16 nuevas en `pac.test.js` y 1 en `cfg.test.js`); `npm run lint` y `npm run build` limpios |

### `conexion.local.json` y `pruebas.local.runsettings` se borraron otra vez

- **Causa:** la misma de la Fase 3B. A las 22:47, fuera de esta sesión, se hizo en `main` el commit `abd7442` ("rty"), que versiona `pruebas.local.runsettings`. Luego se fusionó `dav_cambios` en `main` (`55d6ce6`) y a las 22:52 se volvió a `dav_cambios`.
- `main` y `origin/main` versionan **los dos** archivos, así que el cambio de rama los borró del disco.
- `pruebas.local.runsettings` lo recreé desde su plantilla: no tiene secretos. `conexion.local.json` es del usuario: el agente no lo crea.
- **Para que no vuelva a pasar:** sacar los dos archivos de `main` con `git rm --cached` (el usuario decide, porque implica commit en `main`), o no cambiar a `main` en esta copia de trabajo.

### Pendientes y notas para revisión

1. **Recrear `conexion.local.json`** y correr `dotnet test --project Consultorio.Tests` desde `backend/`. La fase no se cierra hasta que pasen todas, incluidas las 32 nuevas y las 2 de concurrencia.
2. **Agregado por mí:** una cita de un día futuro no se marca atendida (51321).
3. **Agregado por mí:** el listado de citas abarca 31 días como máximo, y la búsqueda de pacientes desde la agenda trae 20 resultados.
4. **Agregado por mí:** al reprogramar, si solo cambia el motivo, no se valida el horario. Así se puede anotar algo en una cita vencida que sigue programada.
5. **Cambiar los parámetros de la agenda** (horario o días) no afecta las citas ya agendadas fuera del nuevo horario: se conservan.
6. **Desactivar un médico no cancela sus citas futuras.** La agenda las muestra en "Todos" solo si el médico sigue activo; en la tabla del período sí salen.
7. Las pantallas no se probaron en el navegador contra la API (requiere `conexion.local.json`).

### Revisión del usuario (2026-12-06)

- **Aprobadas** las cuatro cosas que agregué en la 4A:
  - no se marca atendida una cita de un día futuro (51321);
  - el listado de citas abarca 31 días como máximo, y la búsqueda de pacientes desde la agenda trae 20 resultados;
  - si al reprogramar solo cambia el motivo, no se valida el horario;
  - una hora de cita con zona responde 400.
- **`main` arreglado** con la autorización del usuario para un solo commit y push:
  - `dd05dac` "seguridad: sacar archivos locales del repo", en `origin/main`;
  - `.gitignore` con `conexion.local.json`, `.env`, `pruebas.local.runsettings` y `.claude/settings.local.json`;
  - `git rm --cached` de `conexion.local.json` y `pruebas.local.runsettings`, sin borrarlos del disco;
  - sin reescribir el historial: **la contraseña de la base sigue en el historial de `main`; conviene rotarla.**
- **`dav_cambios`:** `9e01b6a` agrega `pruebas.local.runsettings` explícito al `.gitignore`. Las otras líneas ya estaban.
- **Proveedores (MNT-08):** se cargaron con el MCP llamando a `cat.fn_proveedor_crear`, a nombre de `admin` (id 1). Quedaron en la bitácora como MNT-08 `CREAR` ×5. Son ids 414 a 418, sin RTN, contacto ni teléfono:
  - Distribuidora Médica Central
  - Droguería del Norte
  - Insumos Hospitalarios S. de R.L.
  - Farmacéutica Nacional
  - Suministros Clínicos Unidos

### Cierre de la Fase 4A (2026-12-06)

- Con `conexion.local.json` recreado por el usuario se corrieron todas las pruebas.

| Conjunto | Resultado |
|---|---|
| Backend | **216 de 216 en verde, 0 omitidas.** Incluye `PacientesBaseTests` (20), `PacientesHttpTests` (10) y `AgendaConcurrenciaTests` (2) |
| Frontend | 73 de 73; `npm run lint` y `npm run build` limpios |

- **Única falla, ya corregida:** `ConfiguracionHttpTests.Parametros_se_listan_por_grupo_y_un_valor_invalido_da_422` esperaba 9 parámetros, y `AGENDA_DIAS` (V017) es el décimo. Ahora espera 10 y comprueba que `AGENDA_DIAS` venga como `multiple`.
- Después de las pruebas, la base quedó sin datos de prueba: 0 pacientes, 0 citas y 0 médicos. Siguen los 5 proveedores, `AGENDA_DIAS = LU,MA,MI,JU,VI,SA` y `CITA_DURACION_MINUTOS = 30`.
- **Fase 4A terminada.** Sigue la 4B: expediente e impresiones.

---

## Fase 4B · Decisiones (2026-12-06)

Alcance: CLI-01 a CLI-05 e impresiones IMP-01 a IMP-03. Las notas aclaratorias y las constancias (IMP-04) son de la Fase 9.

| # | Decisión |
|---|---|
| F4B-1 | **Una atención no requiere cita.** Si viene de una cita programada del mismo paciente, al guardarla la cita pasa a `ATENDIDA` en la misma transacción. Una cita tiene a lo sumo una atención |
| F4B-2 | **Signos vitales, todos opcionales:** presión arterial (sistólica y diastólica), frecuencia cardíaca, frecuencia respiratoria, temperatura (°C), peso (kg), talla (cm), IMC (calculado), saturación de O₂ (%) y glucosa capilar (mg/dL). Solo se validan **rangos amplios de captura** para atrapar errores de digitación, no reglas clínicas: presión 40–300 / 20–200, FC 20–250, FR 5–80, temperatura 30–45, peso 0.5–400, talla 30–250, saturación 50–100, glucosa 10–1000. Los rangos están en un solo lugar (`cli.signo_vital`), para poder ajustarlos |
| F4B-3 | **Línea de receta:** medicamento (texto libre o tomado de un artículo), presentación, dosis o indicaciones, duración y cantidad. Si se toma de un artículo, la línea guarda una copia del nombre y la presentación |
| F4B-4 | **Las atenciones no se anulan.** `ANULAR` de CLI-02 queda para las constancias (Fase 9) |
| F4B-5 | **Editar una atención:** solo el mismo día, y solo el médico que la hizo o el administrador |
| F4B-6 | **Impresiones:** carta o media carta, con el encabezado del consultorio (**logo del login**) y los colores del tema, sin montos |
| F4B-7 | **Firma de la receta:** la imagen de la firma del médico si la tiene, con el nombre y el número de colegiación debajo. Si no tiene, una línea para firmar a mano |
| F4B-8 | **IMP-03:** sin rango máximo; por defecto, el último año |
| F4B-9 | **Bitácora de adjuntos:** se registran la subida, la anulación y **cada descarga** |
| F4B-10 | **El mes cerrado no aplica a datos clínicos** (atenciones, recetas, antecedentes y adjuntos) |
| F4B-11 | **Adjuntos:** detrás de la interfaz `IAlmacenArchivos`. Por ahora, una carpeta local del backend (`almacen/`, configurable e ignorada por Git); en la Fase 10 se conecta a R2 o a un disco de Render sin cambiar pantallas ni base. En la base solo van los metadatos. Nunca se sirven públicamente: se descargan por la API con permiso |
| F4B-12 | **La atención queda lista para la Fase 9:** las notas aclaratorias y las constancias se ligarán a `cli.atencion`; IMP-02 ya devuelve la lista de notas (vacía por ahora) |

## Fase 4B · 2026-12-07

Conexión confirmada con el MCP: `clinica_kw1m`.

### Base de datos (`4fa9946`)

- **V021 a V025** aplicadas con `aplicar_migracion` y verificadas con `query`. Checksums: `84477d00…`, `e482e230…`, `a7558f54…`, `35a3e672…`, `9c476cca…`.
  - Tablas `cli.antecedente`, `cli.signo_vital` (9 filas), `cli.atencion`, `cli.receta`, `cli.receta_linea` y `cli.adjunto`; 33 funciones en `cli`; `seg.fn_usuario_es_administrador`.
  - Triggers `tg_receta_proteger` y `tg_receta_linea_proteger`: la receta solo pasa de vigente a anulada.
  - CLI-01 a CLI-05 habilitadas.
- Antes del commit, cada migración se ensayó con el MCP en un bloque `DO` con `ASSERT` que termina en error a propósito (todo se revirtió). El ensayo encontró un error en el trigger de las líneas (PL/pgSQL no corta un `AND`, y `OLD` de la línea no tiene `estado`); se corrigió con `IF` anidados antes de aplicar.
- La base quedó sin datos clínicos: 0 atenciones, recetas, antecedentes y adjuntos.

### Backend (`1ad6692`)

- `/api/cli/antecedentes`, `/api/cli/atenciones` (con `opciones`: médicos, médico ligado, si es administrador y los rangos de los signos), `/api/cli/recetas` (con búsqueda de artículos sin precios, tope 20), `/api/cli/adjuntos` (subida multipart, anulación y descarga) y `/api/cli/historial`.
- Impresiones como `POST` (registran en la bitácora): `atenciones/{id}/impresion` (IMP-02), `recetas/{id}/impresion` (IMP-01) e `historial/impresion` (IMP-03).
- Almacén de adjuntos detrás de `IAlmacenArchivos` (`AlmacenLocal`, `Almacen:Ruta`, carpeta `almacen/` ignorada por Git). La descarga lleva `nosniff` y `no-store`.

### Frontend (`b129d64`, `0c4c3f8`)

- Módulo `cli` en su propio chunk. CLI-01 a CLI-05 son pestañas del expediente de un paciente (`/cli/<código>?paciente=id`), cada una con su `VER`; sin paciente, se busca (con PAC-01 · `VER`).
- Alerta de **alergias vigentes** siempre visible al abrir el expediente.
- **Atenciones:** signos validados con los rangos que manda la API, IMC calculado, médico fijo si el usuario está ligado; detalle con sus recetas; editar solo si la API dice `puedeEditar`. "Facturar" e "Insumos usados" no se muestran todavía (fases 6 y 7).
- **Recetas:** se crean desde la atención; líneas escritas o tomadas de los artículos; ver, reimprimir y anular con motivo.
- **Adjuntos:** subida con aviso previo de tipo y tamaño, descarga con el token (nunca por URL pública), anulación con motivo.
- **Historial:** rango (por omisión, el último año, que fija la API) e "Imprimir expediente".
- **Impresiones** en una pestaña propia (`/imprimir/receta|atencion|expediente/:id`), fuera del layout: carta o media carta (`@page`), encabezado con el logo del login y los colores del consultorio (variables CSS), sin montos. Receta con la firma del médico o una línea para firmar, nombre y colegiación.
- **Agenda:** en el detalle de la cita, "Atender" (CLI-02 · `CREAR`, cita de hoy o anterior) abre la atención de esa cita y "Expediente" abre el expediente. **PAC-01:** botón "Expediente" por paciente.

### Pruebas

| Conjunto | Resultado |
|---|---|
| Backend | **251 de 251 en verde, 0 omitidas**, incluidas las de concurrencia. Nuevas: `ClinicaBaseTests` (14), `ClinicaHttpTests` (9), `ClinicaConcurrenciaTests` (2: dos atenciones simultáneas desde la misma cita guardan una; dos recetas simultáneas tienen números distintos) y `AlmacenTests` |
| Frontend | 90 de 90 (17 nuevas en `cli.test.js`); `npm run lint` y `npm run build` limpios |
| Base | Sin datos de prueba después de correr todo (verificado con el MCP) |

### Incidente: commit del frontend en `main` (local, corregido)

- La copia de trabajo del frontend seguía en `main` desde el arreglo autorizado de la 4A, y el primer commit de la 4B (`b129d64`) quedó en `main` local. **No se hizo push.**
- Se corrigió enseguida: `dav_cambios` se adelantó a `b129d64` (estaba justo un commit atrás, avance directo) y `main` volvió a `origin/main` (`3d3bd74`). En el disco solo había ignorados `dist/` y `node_modules/`; no se perdió nada.
- Desde ahora reviso la rama de cada repo antes de cada commit.

### Agregado por mí, para revisión

1. El motivo de la consulta es obligatorio (51409); lo demás de la atención es opcional.
2. La presión lleva los dos valores o ninguno (51413).
3. Una receta anulada no se imprime (51428), igual que la regla de las constancias.
4. Un adjunto anulado se puede seguir descargando (la especificación dice que el archivo se conserva).
5. La búsqueda de pacientes del expediente usa PAC-01 · `VER`. Un rol sin ella abre el expediente desde la agenda o desde PAC-01.
6. La búsqueda de artículos para recetas usa CLI-03 · `CREAR` y no muestra precios ni costos.
7. Las impresiones son `POST` (cada impresión queda en la bitácora).
8. Las impresiones no muestran el RTN del paciente.
9. IMP-02 (nota de consulta) lleva el nombre del médico sin imagen de firma; la firma solo va en la receta (F4B-7).
10. La alerta de alergias se ve con CLI-01 · `VER` (la lista sale de los antecedentes).
11. La receta se crea solo desde la atención (como dice la especificación); en CLI-03 se lista, reimprime y anula.

### Notas

- El número de receta sale de una secuencia: las pruebas consumen números (revertidos), así que habrá huecos. Antes de producción (Fase 10) conviene reiniciar la secuencia si se quiere empezar en 1.
- En la base hay datos reales creados por el usuario desde la aplicación (paciente "Jose Cuervo", médica "Ana Ruth", una cita); no se tocaron.
- Las pantallas no se probaron en el navegador contra la API; se probaron las reglas puras, la API (HTTP) y la base.

### Revisión del usuario (2026-12-07)

| # | Punto | Resultado |
|---|---|---|
| 1, 2, 5, 6 | Motivo obligatorio; presión completa; receta solo desde la atención; sin RTN en impresiones | Aprobados |
| 3 | Adjunto anulado descargable | Aprobado. En la lista se ve marcado **Anulado** con su motivo (ya era así) |
| 4 | Buscar pacientes desde el expediente | **Cambiado:** con VER en PAC-01 **o en cualquier pantalla CLI**. Nuevo `GET /api/cli/pacientes` y `/{id}` (solo lectura) con el atributo nuevo `[PermisoEnAlguna]`; la auditoría de endpoints lo reconoce. El expediente usa estos endpoints para la búsqueda y para el encabezado del paciente |
| 7 | Firma en la nota de consulta | **Cambiado:** IMP-02 lleva la firma del médico igual que la receta (imagen si la tiene; si no, línea para firmar), con nombre y colegiación. V026 (`7db782cd…`), ensayada con el MCP, aplicada y verificada |

- **Hook local en los dos repos** que rechaza commits en `main` (`.githooks/pre-commit` con `core.hooksPath`), documentado en los `CLAUDE.md`. Probado en un repositorio temporal: en `main` se rechaza con el mensaje (salida 1) y en otra rama pasa.
- **Fase 10** (`docs/plan.md`): se anotaron la desactivación del hook al fusionar a `main` y la secuencia de recetas.

| Conjunto | Resultado |
|---|---|
| Backend | **253 de 253 en verde, 0 omitidas** (2 nuevas: búsqueda de pacientes por permiso; nota de consulta de un médico sin firma) |
| Frontend | 90 de 90; `npm run lint` y `npm run build` limpios |

### Revisión 2 del usuario (2026-12-07): A a F

| # | Pedido | Hecho |
|---|---|---|
| A | Eliminar historial clínico | Acción nueva CLI-05 · `ELIMINAR` (por omisión solo el administrador; se asigna en SEG-04), validada siempre en la base sin caché. `cli.fn_historial_eliminar`: motivo (51441), nombre completo escrito (51442, comparado con `cfg.fn_texto_clave`), paciente y atenciones bloqueados, borra antecedentes, atenciones, recetas con líneas y adjuntos; la API borra los archivos después de confirmar. Paciente, citas y lo fiscal quedan. Bitácora con motivo y conteos. Excepción documentada en la especificación (§4.5 y §6). Notas para las fases 6, 7 y 9 en `plan.md` |
| B | Imprimir receta desde la atención | En el detalle de la atención (y en el historial), cada receta vigente tiene "Imprimir receta" |
| C | Imprimir atención | IMP-02 ampliada: todas las recetas (anuladas en una línea "Receta n.º X anulada: motivo"), adjuntos vigentes (nombre, tipo, fecha) y firma. Casilla "Solo la nota". En el historial, cada atención se ve y se imprime. IMP-03 muestra las recetas anuladas en una línea |
| D | Ver adjuntos | "Ver" abre el archivo en otra pestaña con la sesión (`GET /api/cli/adjuntos/{id}/ver`, inline), CLI-04 · `VER`, bitácora `VER` |
| E, F | Hook y secuencia de recetas | Hechos en la revisión anterior |

- **V027** (`7adb00cb…`): el `/* autorizado */` se usó solo en la sentencia que quita y vuelve a crear `ck_pantalla_accion_accion`, como se autorizó. Ensayada con el MCP, aplicada y verificada (119 acciones, 37 funciones `cli`).
- **Bitácora sin contenido clínico** (opción b): desde V027 antecedentes, atenciones, recetas y adjuntos guardan solo ids, estado y motivo. Verificado con el MCP: **6 entradas anteriores tienen contenido clínico** (antecedente `CREAR` ×2, atención `CREAR` ×1, receta `CREAR` ×1 con sus líneas, adjunto `CREAR` ×1 y `DESCARGAR` ×1 con el nombre del archivo). Las de `IMPRIMIR` no lo tienen. La bitácora es inmutable (51001): se conservan.
- Datos reales del usuario (2 antecedentes, 1 atención, 1 receta, 1 adjunto, del 2026-12-07) intactos al terminar; las pruebas no dejaron datos.

### Agregado por mí, para revisión

1. Si un archivo no se puede borrar del almacén, el historial se elimina igual (ya confirmado en la base); la respuesta lo cuenta (`archivosNoBorrados`), la pantalla avisa y el log guarda solo la clave.
2. "Ver" un adjunto anulado también se permite, igual que descargarlo.
3. El nombre para confirmar se compara sin mayúsculas, tildes ni espacios de más (como la búsqueda).

| Conjunto | Resultado |
|---|---|
| Backend | **258 de 258 en verde, 0 omitidas** (nuevas: eliminar historial en base, HTTP y concurrencia; ELIMINAR sin caché; bitácora sin contenido; ver adjunto; IMP-02 completa) |
| Frontend | 94 de 94; `npm run lint` y `npm run build` limpios |


### Datos de prueba del expediente (2026-12-07, pedido del usuario)

- `db/scripts/002__datos_demo_expediente.sql`, confirmado y ejecutado con el MCP. Tres pacientes inventados, con dirección "(Datos de prueba)": María Fernanda López Castillo (2337), Luis Alberto Mejía Rivera (2338) y Sofía Valentina Hernández Paz (2339). Médico: Dra. Ana Ruth (106).
- En total, 10 antecedentes (uno no vigente), 8 atenciones fechadas de junio a noviembre de 2026 y 8 recetas, una de ellas anulada (n.º 107 a 114). No hay adjuntos, porque su archivo tendría que existir en el almacén.
- Se insertaron con SQL directo, para poder fechar en el pasado, y por eso no hay entradas en la bitácora. Antes de producción (Fase 10) hay que decidir si se quitan; borrarlos requiere autorización.
- Observado en la bitácora: el usuario eliminó desde la aplicación el historial de Jose Cuervo (2026-12-07 08:08, motivo "creare otro"). Fue la función nueva funcionando; mis scripts no lo tocaron.

### Adjuntos en Render: Cloudflare R2 (2026-12-07, pedido del usuario)

- **Causa probable del error en Render** (revisada en el código, sin acceso a Render): el `Dockerfile` copia la API a `/app` como `root` y la ejecuta con `USER app`. El almacén local escribe en `/app/almacen` (`ContentRootPath` + `Almacen:Ruta`), y crear esa carpeta da `UnauthorizedAccessException`. El middleware la convierte en un 500 genérico. Aunque tuviera permiso, el disco de Render es efímero y los archivos se perderían en cada despliegue.
- **`AlmacenR2`**: Cloudflare R2 con `AWSSDK.S3` 4.1.4.
  - La configuración sale de las variables `Almacen__R2__*` (declaradas sin valor en `render.yaml`).
  - Sin variables, sigue la carpeta local. Con variables incompletas, la API no arranca.
  - Usa el endpoint `https://<cuenta>.r2.cloudflarestorage.com`, la región `auto` y el estilo de ruta.
  - Las sumas de verificación van solo cuando se requieren, sin `aws-chunked`.
  - Usa `If-None-Match: *` para no sobrescribir y lee el archivo completo (≤ 10 MB) antes de responder.
- **Pruebas**:
  - R2 simulado en memoria (`R2Simulado`), que recibe las peticiones reales del SDK: el mismo contrato que el almacén local; URL, firma en el encabezado y que el secreto no aparece; claves rechazadas sin llamar a R2; elección del almacén y logs sin credenciales.
  - Una prueba HTTP con R2 simulado: subir, descargar, ver, descartar al fallar el registro y borrar al eliminar el historial.
  - Resultado: **267 de 267 en verde, 0 omitidas**.
- **Pendiente**: probar contra el R2 real después de configurar las variables en Render (subir, ver, descargar y anular un adjunto).

### Cierre de la Fase 4 (2026-12-07)

- **Arranque local con R2**: la API **no arrancó**. `Almacen__R2__CuentaId` (en `conexion.local.json`) tiene una URL o un dominio en lugar del Account ID; las otras tres variables están. Desde ahora el mensaje dice qué le pasa a la cuenta sin mostrarla (URL, cantidad de caracteres o caracteres no válidos), y la cuenta se acepta en mayúsculas o con espacios alrededor. Lo corrige el usuario; luego se vuelve a arrancar y en el log debe salir `Adjuntos en Cloudflare R2 (bucket consultorio-adjuntos).` Conviene revisar el mismo valor en Render.
- **Corregido**: la API de las pruebas leía el R2 de `conexion.local.json` (entorno `Development`). Con R2 válido, las pruebas habrían subido y borrado archivos en el bucket real. `ApiFactory` ahora usa siempre su carpeta temporal o el R2 simulado; lo prueba `Las_pruebas_nunca_usan_el_R2_real_de_la_configuracion_local`.
- **Pruebas**:
  - Backend: **269 de 269 en verde, 0 omitidas**, con el `conexion.local.json` actual.
  - Frontend: 94 de 94; `lint` y `build` limpios.
  - El frontend estaba en `main`, ya fusionado por el usuario con `dav_cambios` (`deba19f`); no se cambió de rama.
- **Fase 10** (`plan.md`): se anotaron la limpieza de la bitácora y de los datos de la construcción (con autorización) y el reinicio de la secuencia de recetas.

**Fase 4 terminada.** Siguiente: Fase 5 (inventario), cuando el usuario dé el OK.

### Cloudflare R2 funcionando (2026-12-07)

- El usuario corrigió `Almacen__R2__CuentaId` en `conexion.local.json` y en Render; las cuatro variables tienen los mismos valores en los dos lados.
- La API local, en otra instancia en el puerto 5199, arrancó con `Adjuntos en Cloudflare R2 (bucket consultorio-adjuntos).` Se detuvo al terminar; el puerto quedó libre.
- **Prueba real contra el bucket** (`Integracion/R2RealTests`, solo con `CONSULTORIO_PRUEBAS_R2_REAL=1`; lee Almacen:R2 de `conexion.local.json` sin imprimirlo y no toca la base). Pasó:
  - subió un PDF pequeño con una clave nueva;
  - confirmó que la clave no se sobrescribe;
  - lo leyó y lo comparó byte a byte;
  - lo borró y comprobó que ya no está;
  - el bucket quedó con **0 objetos**.
- No se probó por los endpoints de la API, porque una subida deja una fila en `cli.adjunto` y entradas en la bitácora, que no se borran.
- **Pruebas**: backend 270 en total, 269 en verde y 1 omitida (la de R2 real, que requiere la variable).
- **Pendiente para la Fase 10**: en Render, subir, ver, descargar y anular un adjunto, y comprobar que el archivo sigue ahí después de un redespliegue.

---

## Fase 4C · 2026-12-07 · Varias sucursales (CFG-06)

Diseño aprobado por el usuario con sus 14 respuestas (especificación §4.10 y `plan.md`, commit `4a89a0b`). Mientras haya una sola sucursal activa, la interfaz no muestra nada nuevo.

### Base de datos (`5d824e3`, `e23407d`, `6c6353d`)

- **V028**: `cfg.sucursal` con la sucursal **Principal** (`PRI`, establecimiento `000` porque no hay CAI). Además:
  - `seg.usuario_sucursal`, con los 3 usuarios en PRI;
  - `seg.usuario.sucursal_ultima_id`, `seg.bitacora.sucursal_id` y `cfg.cai.sucursal_id`;
  - las funciones de sucursales, de la sesión y del login por sucursal;
  - la pantalla CFG-06.
- **V029**: un CAI activo por tipo **en cada sucursal** y el establecimiento del CAI igual al de su sucursal (51124). Lleva `DROP INDEX cfg.uq_cai_activo /* autorizado */`, que autorizó el usuario para esa sentencia.
- **V030**: `sucursal_id` en `pac.cita` y `cli.atencion` (obligatorio, los existentes en PRI) y en `cli.adjunto` (opcional). Agrega sobrecargas por sucursal de crear y listar citas y de crear atenciones y adjuntos. El encabezado de las impresiones usa la dirección y el teléfono de la sucursal.
- **V031**: desactivar una sucursal ya no bloquea todas las sucursales. Con el bloqueo general, las pruebas en paralelo entraban en deadlock. Ahora un candado de transacción ordena los cambios de estado entre sí y solo se bloquea la sucursal que cambia.
- Las cuatro se aplicaron con el MCP y se verificaron en el catálogo: índices, `NOT NULL`, sobrecargas y `schema_migrations` hasta la 31. `database.md` está al día: §7 con la sucursal como nivel 2, §9 con la sección de sucursales, §10 con los códigos 51013–51016, 51124 y 51130–51139, y §11 con 47 pantallas y 122 acciones.

### Backend (`87a9e83`)

- **Token y sesión**:
  - el token lleva la sucursal (claim `suc`);
  - en cada petición se valida el par usuario–sucursal;
  - `Db` fija `consultorio.sucursal_id` en el mismo lote de cada sentencia, y con eso la bitácora y las impresiones saben la sucursal.
- **Login**: si el usuario tiene varias sucursales y no eligió una, responde `requiereSucursal` con la lista, sin token. `POST /api/auth/sucursal` cambia de sucursal sin cerrar sesión y queda en la bitácora (`CAMBIAR_SUCURSAL`).
- **CFG-06** en `api/cfg/sucursales`. El CAI usa la sucursal de la sesión (`GET api/cfg/cai/sucursal`). SEG-02 guarda las sucursales de cada usuario. Citas, atenciones y adjuntos se crean en la sucursal de la sesión; la atención de una cita, en la de la cita.

### Frontend (`66fdd34`)

- Login: un selector de sucursal, solo cuando la respuesta lo pide, con la última usada preseleccionada.
- Barra superior: selector de sucursal, solo con varias sucursales. Al cambiar, guarda el token nuevo y recarga.
- CFG-06: pantalla nueva. Las casillas de sucursales de SEG-02 solo aparecen con más de una sucursal activa.
- CAI: el establecimiento sale de la sucursal y no se edita.

### Pruebas

- Backend: **295 en total, 294 en verde, 1 omitida** (R2 real), con concurrencia activada. Nuevas: `SucursalesBaseTests` (15), `SucursalesHttpTests` (8) y `SucursalesConcurrenciaTests` (desactivar contra crear cita, sin paralelismo). Se ajustaron las pruebas existentes a las sobrecargas por sucursal.
- Frontend: **98 de 98**; `lint` y `build` limpios.
- La base quedó limpia: 1 sucursal, 3 asignaciones y ningún CAI.

### Pendientes y notas

- **Costo promedio global** (uno por artículo para toda la empresa; la existencia, por sucursal): el usuario lo confirma con el contador antes de la Fase 5.
- **Factura SAR**: está pendiente con el contador qué datos del establecimiento lleva (especificación §9).
- **CFG-06, "no desactivar una sucursal con una caja abierta"**: queda anotada en `fn_sucursal_cambiar_estado` y se aplica en la Fase 9, cuando exista la caja.
- **Sobrecargas obsoletas**: se dejaron en la base, como decidió el usuario. La lista está en `database.md` §9 y se quitan en la Fase 10 con autorización.
- **Las APIs que corren hoy tienen código viejo**: la local (proceso en ejecución) y la de Render (despliega desde `main`). Sin `sucursal_id` ya no pueden crear citas, atenciones, adjuntos ni CAI. Hay que reiniciar la API local con el código nuevo, y en Render fusionar a `main` cuando el usuario lo pida. Al reiniciar, los tokens anteriores (sin `suc`) dan 401: basta con volver a entrar.

---

## Fase 5A · 2026-12-07 · Existencias, ajustes, kárdex y alertas (INV-01, INV-03, INV-04, INV-05)

El usuario aprobó dividir la Fase 5 en 5A y 5B. También decidió **no hacer traspasos entre sucursales**: INV-06 sale del plan y de la especificación, y los traspasos quedan para una versión futura (§8). Mientras tanto, la mercadería que pasa de una sucursal a otra se registra con dos ajustes (motivo "Movimiento entre sucursales").

### Decisiones del usuario para la 5A

1. Motivo del ajuste: una lista fija (Inventario inicial, Conteo físico, Merma o vencimiento, Movimiento entre sucursales, Otro) más una observación libre.
2. Inventario inicial: solo suma, solo para artículos sin movimientos en esa sucursal, y al costo promedio que tenga el artículo.
3. La fecha del ajuste es la de hoy y no se edita. El número va en una sola serie, sin huecos.
4. Solo entran al inventario los artículos activos con control de inventario.
5. La existencia mínima es la misma en todas las sucursales.

### Decisiones provisionales para la 5B (pendientes de confirmar con el contador; están en la especificación §9, punto 12)

6. La fecha de la compra es la de la factura del proveedor: pasada o de hoy, nunca futura, y en un mes abierto. El egreso toma esa misma fecha.
7. El costo de la línea incluye el ISV pagado, es decir, lo que realmente se pagó.
8. El proveedor y el número de factura son obligatorios. El par no se repite en otra compra vigente.
9. Al anular una compra, el costo promedio **no** se revierte.
10. Si la existencia total de la empresa está en 0 o negativa, el costo nuevo es el de la compra. Las muestras con costo 0 sí entran al promedio.

### Documentación (`8cdfe96`)

- Especificación §4.6: sin INV-06, con las reglas de los ajustes. Además, §4.10 sin traspasos, §8 con los traspasos como versión futura y §9 con el punto 12.
- `plan.md`: la Fase 5 queda dividida en 5A y 5B.
- Orden de bloqueos en CLAUDE.md y en la especificación: el nivel "compra o consumo" pasa a "compra, consumo o ajuste".

### Base de datos (`d2718cb`, `2663877`)

- **V032**:
  - `inv.existencia` por (artículo, sucursal).
  - `inv.movimiento`, inmutable.
  - Correlativo de ajustes.
  - `inv.ajuste` + `inv.ajuste_linea`, inmutables.
  - Funciones de bloqueo y de aplicación de movimientos, que reutilizarán las fases 5B, 6 y 7.
  - Ajustes, existencias, alertas, kárdex e impresiones.
  - `cat.fn_articulo_tiene_movimientos` ya consulta los movimientos reales.
  - Pantallas INV-01, 03, 04 y 05 habilitadas.
- Primer intento rechazado por el candado del MCP: tenía un `UPDATE` sin `WHERE` sobre el correlativo (tabla de una fila). No se usó `/* autorizado */`. La tabla recibió una clave real (`serie = 1`) y el `UPDATE` filtra por ella. La migración no se había aplicado (todo o nada), así que se corrigió el archivo y se volvió a confirmar.
- Aplicada con el MCP y verificada en el catálogo: 5 tablas, 18 funciones, 6 triggers, las pantallas, `tiene_movimientos` y `schema_migrations` en la versión 32.

### Backend (`f100d23`)

- Endpoints, todos en la sucursal de la sesión:
  - `GET /api/inv/opciones`, `/existencias`, `/alertas` y `/articulos`;
  - `GET /api/inv/ajustes`, `GET /api/inv/ajustes/{id}`, `POST /api/inv/ajustes` y `POST /api/inv/ajustes/{id}/impresion`;
  - `GET /api/inv/kardex` (por omisión, el mes en curso) y `POST /api/inv/kardex/impresion`.
- **Pruebas que ya no suponen una sola sucursal activa.** Durante la sesión apareció en la base la sucursal **"SEC · secundaria"** (id 150, establecimiento 123). La creó `admin` desde CFG-06 a las 12:06, con su entrada en la bitácora y 2 usuarios asignados. **No se tocó.** Con dos sucursales activas, el login del administrador pide elegir sucursal y crear un usuario sin indicarlas da 51013. Por eso fallaban 10 pruebas HTTP y 2 de usuarios. Cambios:
  - `Http.TokenAsync` entra en la Principal si el login pide elegir;
  - las pruebas que crean o editan usuarios por la API indican `sucursalIds`;
  - la prueba del menú usa CFG-05 (deshabilitada hasta la Fase 9) en lugar de INV-01.

### Frontend (`827c501`)

- INV-01 Existencias: filtros por texto, categoría y estado, con un acceso al kárdex de cada artículo.
- INV-05 Alertas: la misma tabla, solo con los artículos bajo mínimo o agotados.
- INV-03 Ajustes:
  - lista con filtros, detalle y nuevo ajuste;
  - en el formulario se busca el artículo, se ve su existencia y lo que quedará, y se valida como en la base;
  - impresión del ajuste.
- INV-04 Kárdex: búsqueda del artículo, rango de fechas, saldo inicial y movimientos; impresión.
- Impresiones en `/imprimir/inv/:tipo/:id`, con el encabezado de las impresiones clínicas. La sucursal sale solo si el usuario trabaja con varias.

### Pruebas

- Backend: **310 en total, 309 en verde y 1 omitida** (R2 real), con las de concurrencia activadas. Nuevas:
  - `InventarioBaseTests` (10);
  - `InventarioHttpTests` (3);
  - `InventarioConcurrenciaTests` (2, en una colección sin paralelismo, porque el correlativo de ajustes es global).
- Frontend: **108 de 108** (10 nuevas en `inv.test.js`); `lint` y `build` limpios.
- La base quedó limpia: sin movimientos, existencias ni ajustes, y el correlativo en 1.
- **Sin probar en el navegador:** la API local en ejecución tiene código viejo (Fase 4C pendiente de reinicio).

### Criterios que tomé, para revisión

- **"Bajo mínimo"** = existencia mayor que 0 y **menor** que la mínima. Con existencia igual a la mínima, el estado es normal. "Agotado" = existencia en 0 o menos. Si se prefiere "menor o igual", es un cambio de una línea.
- **"Ningún ajuste deja la existencia en negativo"** se aplica a las líneas que **restan**. Una línea que suma sobre una existencia ya negativa (por ventas sin existencia de la Fase 6) se permite aunque no llegue a 0.
- **Tope técnico** de 500 artículos por ajuste (51507). La especificación no fija ninguno.
- La **fecha del movimiento** es la hora de registro, y el kárdex ordena por ella. En la 5B la compra tendrá su propia fecha (la de la factura), que se mostrará en el documento.
- Los artículos con existencia que luego se desactivan siguen apareciendo en INV-01 (con la marca "Inactivo") hasta que su existencia llegue a 0. En alertas no aparecen.
- **Fase 10:** los triggers de inmutabilidad también impiden borrar los datos de inventario de la construcción; la limpieza (con autorización) tendrá que desactivarlos en su transacción. Anotado en `database.md`.

**Siguiente:** Fase 5B (INV-02 Compras), en otra sesión, cuando el usuario dé el OK.

---

## Fase 5B · 2026-12-07 · Compras (INV-02)

Con las decisiones provisionales 6 a 10 (especificación §9, punto 12, pendientes de confirmar con el contador).

### Decisiones del usuario al iniciar la 5B

11. En cada línea se captura el **total pagado** (2 decimales, ISV incluido); el costo unitario es total / cantidad (6 decimales). Así la suma cuadra con la factura y con el egreso.
12. Un artículo **no se repite** en la misma compra (como en los ajustes).
13. La compra **no lleva número propio**: se identifica por proveedor + factura.
14. Tope técnico de **500 líneas** por compra, como los ajustes.

### Base de datos (`6b57d94`)

- **V033**:
  - `egr.egreso` con la **estructura base**: origen `MANUAL`/`COMPRA`/`CONSUMO` y un solo egreso por compra o consumo (`uq_egreso_origen`). La Fase 7 le agrega el gasto manual.
  - `inv.compra` + `inv.compra_linea`. Las líneas son inmutables; el encabezado solo pasa de `VIGENTE` a `ANULADA` (51528).
  - `uq_compra_factura`: proveedor + factura (sin distinguir mayúsculas) único entre las compras vigentes.
  - `inv.fn_costo_promedio_calcular`, una función pura con el costo ponderado.
  - `inv.fn_compra_registrar` e `inv.fn_compra_anular`, con listado, detalle y bitácora (`INV-02` · `CREAR`/`ANULAR`).
  - El kárdex nombra la compra ("Compra · Proveedor · Fact. N").
  - INV-02 habilitada.
- Antes de confirmarla, la probé en seco con el MCP: la migración y un escenario completo dentro de una sola transacción, que terminaba con una excepción a propósito para revertir todo. Después se aplicó con `aplicar_migracion` y se verificó en el catálogo: 3 tablas, los 2 índices únicos, 9 funciones, 3 triggers, INV-02 habilitada y `schema_migrations` en la versión 33.
- **Bloqueos:** la compra toma el artículo `FOR NO KEY UPDATE`, porque cambia el costo global. Toda operación que mueve existencias toma antes el artículo `FOR SHARE`, así que mientras dura la compra ninguna sucursal cambia esa existencia y la suma total es estable. Lo dejé como requisito para las fases 6 y 7 en `plan.md` y `database.md` §7.

### Backend (`fc73a4b`)

- `GET /api/inv/compras` (filtros: fechas, proveedor, factura y estado, con tope), `GET /api/inv/compras/{id}`, `POST /api/inv/compras`, `POST /api/inv/compras/{id}/anular` (`ANULAR`, sin caché) y `GET /api/inv/compras/proveedores` (los activos). Todo en la sucursal de la sesión.
- `GET /api/inv/articulos` también admite INV-02 · `VER`.
- Mensajes de negocio para `uq_compra_factura` y `uq_egreso_origen`.

### Frontend (`e9354c5`)

- INV-02 Compras:
  - lista con filtros y estado;
  - detalle con el total pagado, el costo unitario, el costo promedio antes → después, la existencia que dejó cada línea y el egreso;
  - anulación con motivo, que reutiliza el modal de anular de CLI.
- Nueva compra:
  - proveedor, factura y fecha (hasta hoy, la del servidor);
  - búsqueda de artículos con su existencia y su costo promedio;
  - en cada línea, la cantidad y el total pagado, con el costo unitario calculado y el total de la compra;
  - avisa cuando el total es 0 (sin egreso).

### Pruebas

- Backend: **333 en total, 332 en verde y 1 omitida** (R2 real), con concurrencia activada; dos corridas completas seguidas en verde. Nuevas:
  - `ComprasBaseTests` (17): cálculo del costo con 7 casos; costo global con la existencia de otra sucursal; existencia en 0 o negativa; muestras en 0 sin egreso; validaciones; factura repetida y el índice; anulación sin revertir el costo; existencia insuficiente, todo o nada; mes cerrado y sucursal inactiva; inmutabilidad; listado.
  - `ComprasHttpTests` (3).
  - `ComprasConcurrenciaTests` (3):
    - la compra espera al ajuste de otra sucursal y calcula con la existencia total nueva;
    - dos compras y un ajuste simultáneos terminan con la existencia y el costo correctos, sin deadlock;
    - dos compras con el mismo proveedor y factura: solo una entra.
- Frontend: **116 de 116** (8 nuevas en `inv.test.js`); `lint` y `build` limpios.
- La base quedó limpia: sin compras, egresos, movimientos ni existencias, y el correlativo de ajustes en 1.

### Estabilidad de las pruebas (`3da88cd`), para revisión

- Con la suite completa, y **aun sin las pruebas nuevas de compras**, fallaban siempre `CFG_06_crea_edita_y_desactiva_con_sus_permisos` y `No_se_desactiva_la_ultima_sucursal_activa`: deadlock o más de 30 s de espera. Desactivan sucursales y toman el candado global de `cfg.fn_sucursal_cambiar_estado`, mientras otras pruebas tienen esas sucursales `FOR SHARE`. Las pasé, sin cambiar lo que prueban, a `SucursalesEstadoTests` y `SucursalesEstadoHttpTests`, en la colección sin paralelismo de sucursales.
- Con las 23 pruebas nuevas en paralelo, otras pruebas con bloqueos globales pasaban del tope de 30 s por sentencia (TRUNCATE de la bitácora, editar el impuesto Exento, rangos de CAI). No eran deadlocks, sino esperas a las transacciones de otras pruebas. La conexión **de pruebas** sube ese tope a 120 s. La API no cambia.
- Como la API local en ejecución tenía tomado `bin/`, compilé y corrí las pruebas con `--artifacts-path backend/obj/artefactos-5b`. Está ignorado por Git y se puede borrar.

### Criterios que tomé, para revisión

- **Factura del proveedor:** texto libre de hasta 30 caracteres. Para detectar repetidas se compara sin espacios a los lados y sin distinguir mayúsculas. El mismo número con otro proveedor sí se permite.
- **Existencia total de la empresa:** suma todas las sucursales, también las inactivas.
- **Proveedor inactivo:** no se le registran compras. Una compra ya registrada se anula aunque el proveedor esté inactivo, y también si el artículo se desactivó después.
- **Meses:** al registrar y al anular se exige abierto el mes de la factura y también el de hoy, porque los movimientos llevan la hora de registro.
- **`ANULA_COMPRA`** va al costo de la línea. El egreso anulado guarda el mismo motivo que la compra.
- **Tope del total de una línea:** 99 999 999.99. La especificación no fija ninguno.
- **Sin observación ni impresión**: INV-02 no tiene `IMPRIMIR` y la especificación no las pide.
- El costo promedio nuevo **no se muestra antes de guardar**, porque depende de la existencia de todas las sucursales. Sí se ven el costo actual y el costo unitario de cada línea, y en el detalle, el antes → después.

### Pendientes y notas

- **Contador:** las decisiones 6 a 10 siguen siendo provisionales (especificación §9, punto 12).
- **Fase 7:**
  - "proveedor + documento no repiten otro gasto ni una compra vigente" tiene que revisar `inv.compra`, porque las compras en 0 no tienen egreso;
  - `egr.egreso` necesitará sus protecciones de "nada se borra".
- **Fases 6 y 7:** tomar los artículos `FOR SHARE` antes de bloquear existencias.
- **Sin probar en el navegador:** la API local corría con código viejo y ya no está en ejecución. Hay que levantarla con el código nuevo para ver INV-02.

**Siguiente:** Fase 6 (facturación), en otra sesión, cuando el usuario dé el OK.

---

## Fase 6A · 2026-12-07 · Emisión (FAC-01) y hoja matricial (FAC-02)

La Fase 6 se dividió en 6A (emisión y hoja) y 6B (consulta, reimpresión y anulación), con el OK del usuario.

### Decisiones del usuario para la 6A

1. Las líneas no cobradas generan **un egreso por documento**: origen `DOCUMENTO`, categoría "Consumo de insumos", con la fecha del documento.
2. **El total 0 se rechaza.**
3. `ADVERTIR`/`BLOQUEAR` aplica también a las líneas no cobradas.
4. **ISV redondeado una vez por tasa**, sobre la suma gravada. Es provisional: quedó en la especificación §9, punto 13, pendiente con el contador.
5. Recibo con `RECIBO_CALCULA_ISV = NO`: todo exento.
6. **Hoja provisional:**
   - encabezado con el nombre y el RTN del consultorio, y su **logo de factura** de CFG-01 (no el del login), solo si `MOSTRAR_LOGO_FACTURA = SI`;
   - dirección y teléfono de la sucursal;
   - en el pie, la leyenda de factura o de recibo;
   - sin campos del adquirente exonerado.
7. Original o copia en la emisión. La reimpresión (6B) siempre dice "COPIA" y queda en la bitácora.
8. Total en letras: "UN MIL DOSCIENTOS TREINTA Y CUATRO LEMPIRAS CON 50/100".
9. Médico opcional. Desde una atención, el paciente y el médico salen de ella.
10. Topes: 100 líneas; cantidad de 1 a 9999; una fila por forma de pago, con monto mayor que 0; el descuento no pasa del subtotal de la línea.
11. Bitácora: FAC-01 `CREAR` (factura) o `RECIBO` (recibo), con la marca de sin existencia.
12. `CAJA_OBLIGATORIA = SI` se rechaza (51605) hasta la Fase 9.

Además: el usuario desactiva la sucursal SEC; no se registró ningún CAI de prueba en la base.

### Base de datos (`43ae3af`, `d121cd2`, `35c14dd`)

- **V034:** `ck_egreso_origen` admite `DOCUMENTO`. El usuario autorizó el `DROP CONSTRAINT /* autorizado */` solo para esa sentencia.
- **V035:**
  - `fac.documento`, `fac.documento_linea` y `fac.documento_pago`, inmutables (51629). Solo se permiten `VIGENTE` → `ANULADO` (para la 6B) y quitar el vínculo a una atención borrada (`ON DELETE SET NULL`).
  - `fac.fn_documento_emitir`: correlativo dentro de la transacción; CAI activo de la sucursal `FOR UPDATE` y `facturas_emitidas + 1`; existencia con `ADVERTIR`/`BLOQUEAR`; `VENTA`/`CONSUMO`; egreso `DOCUMENTO`; bitácora.
  - Hoja (`fac.fn_documento_hoja`), hoja de la emisión (solo el emisor, hoy, en su sucursal), resumen y búsqueda de ítems.
  - FAC-01 habilitada. Códigos 51601–51630.
- **V036:** corrige los tipos del registro de línea en `fac.fn_documento_emitir`. V035 fallaba con 42804 al mezclar `varchar` y `text` en un mismo registro (servicios y artículos); no lo detecté antes de confirmarla. La corrección la verificaron una prueba de humo con el MCP (un `DO` que se revierte) y las pruebas de integración con servicios y artículos.
- Las tres se aplicaron con `aplicar_migracion` y se verificaron en el catálogo:
  - 3 tablas, 9 funciones `fac` y 6 triggers;
  - los índices únicos del correlativo;
  - FAC-01 habilitada y `ck_egreso_origen` con `DOCUMENTO`;
  - `schema_migrations` en la versión 36.

### Backend (`5a499d9`)

- `GET /api/fac/opciones`:
  - CAI con su estado y alertas (`EstadoCai`) y los próximos números;
  - parámetros, formas de pago, médicos e impuestos;
  - permisos `RECIBO` y `SIN_STOCK`.
- `GET /api/fac/items`, `GET /api/fac/pacientes` y `GET /api/fac/atenciones/{id}` (sin contenido clínico): FAC-01 · `VER`.
- `POST /api/fac/documentos` (FAC-01 · `CREAR`). Sin existencia, con `ADVERTIR`, responde 409 `SIN_STOCK`.
- `GET /api/fac/documentos/{id}/hoja` (FAC-01 · `CREAR`): agrega el total en letras (`NumeroALetras`).
- Mensajes de negocio para los índices únicos del correlativo.

### Frontend (`ffaafa8`)

- **FAC-01:**
  - factura SAR o recibo interno, según el CAI y el permiso;
  - aviso del CAI por vencer, agotado o inexistente;
  - paciente opcional (búsqueda), nombre y RTN del cliente, y médico;
  - búsqueda de servicios y artículos; un artículo se agrega cobrado o no cobrado;
  - descuento por línea y varias formas de pago, con "Completar";
  - vista previa de los totales con el mismo modelo que la base;
  - aviso previo de existencia;
  - si la API pide confirmar (409), un modal y el reenvío con `confirmarSinStock`.
- **Al emitir:** la hoja se abre en otra pestaña, con botones "Imprimir original", "Imprimir copia" y "Nuevo documento".
- **FAC-02** (`/imprimir/fac/:id`):
  - carta, texto de 80 columnas en Courier, sin colores;
  - ORIGINAL o COPIA (`?copia=1`);
  - CAI, rango, fecha límite y total en letras;
  - el logo de factura solo si la API lo manda.
- **CLI-02:** botón "Facturar" (con FAC-01 · `CREAR`) que abre FAC-01 con la atención.
- `tema.css`: `--color-matricial-tinta` y `--color-matricial-papel`, por la regla de "sin colores fijos".

### Pruebas

- **Backend: 385 en total, 384 en verde y 1 omitida** (R2 real), con concurrencia activada. Nuevas:
  - `FacturacionBaseTests`:
    - correlativos por CAI y sucursal; `facturas_emitidas` y 51119;
    - recibo con su serie; un fallo no deja hueco;
    - cálculo contra el modelo de referencia (6 casos);
    - validaciones;
    - existencia con `ADVERTIR`/`BLOQUEAR`, y por sucursal;
    - no cobradas con su egreso;
    - permisos `RECIBO`/`SIN_STOCK`; caja obligatoria;
    - mes cerrado y sucursal inactiva;
    - hora de Honduras y bitácora;
    - atención y eliminación del historial (la factura se conserva sin el vínculo);
    - inmutabilidad y hoja.
  - `NumeroALetrasTests`.
  - `FacturacionHttpTests` (3).
  - `FacturacionConcurrenciaTests` (3):
    - una factura espera la emisión en curso con el mismo CAI y toma el número siguiente;
    - si la emisión en curso se revierte, la siguiente toma su número (factura y recibo);
    - la emisión espera la compra en curso del artículo y usa el costo nuevo.
- **Frontend: 137 de 137** (21 nuevas en `fac.test.js`: los mismos 6 casos de cálculo, validaciones, cuerpo de la petición, existencia y la hoja de 80 columnas). `lint` y `build` limpios.
- **Base limpia** al terminar: 0 documentos, 0 CAI, recibo en 1, 2 sucursales, 0 egresos, movimientos y existencias.

### Criterios que tomé, para revisión

- **Hoja:**
  - las líneas no cobradas se imprimen con importe 0 y "(sin cargo)";
  - el recibo imprime solo el total, sin desglose del ISV.
- **El modelo de referencia del cálculo** vive en las pruebas (backend `CalculoReferencia` y `fac.test.js`). La base es la que calcula.
- **Hoja desde la emisión:** solo para quien emitió, el mismo día y en su sucursal (51630). Después se reimprime desde FAC-03 (6B).
- **Existencia:** se suman las cobradas y las no cobradas de cada artículo. El mismo artículo puede ir una vez cobrado y otra no cobrado; repetirlo con la misma marca da 51611.
- **Validaciones:** el total y los pagos se validan antes que la existencia, para que el 409 no llegue antes que un error que igual impediría emitir.
- **La factura toma su tipo de documento `FOR SHARE`**, para que registrar un CAI nuevo espere a las emisiones en curso. El recibo lo toma `FOR UPDATE`, por su correlativo.
- **Sucursal sin dirección o teléfono:** la hoja usa los del consultorio.

### Pendientes y notas

- **Contador:** especificación §9, puntos 3, 4, 9, 10 y 13 (redondeo del ISV, total 0, hoja, egreso de las no cobradas).
- **Fase 6B:**
  - `fac.fn_documento_anular`;
  - FAC-03 con tope y reimpresión "COPIA" con bitácora;
  - FAC-04;
  - CLI-05 con facturas y pagos.
- **Fase 9:** caja (`caja_sesion_id` ya existe, sin FK) y `CAJA_OBLIGATORIA`.
- **Sin probar en el navegador.** Para ver FAC-01 hay que levantar la API con el código nuevo y registrar un CAI real en CFG-02 (no registré ninguno de prueba).

**Siguiente:** Fase 6B, en otra sesión, cuando el usuario dé el OK.

---

## Fase 6B · 2026-12-08 · Consulta y reimpresión (FAC-03), anulación (FAC-04) y formato carta

Conexión confirmada con el MCP: `clinica_kw1m`, en la versión 36 al empezar.

### Decisiones del usuario

1. **Inventario al anular:** `DEV_ANULACION` para las líneas cobradas y las no cobradas, al costo guardado en la línea, sin recalcular el costo promedio.
2. **Mes cerrado:** la anulación exige abiertos el mes del documento y el de hoy. Un recibo de un mes cerrado no se anula hasta reabrir el mes.
3. **Reimprimir un anulado:** se permite, como COPIA con la marca ANULADO y el motivo.
4. **Filtros de FAC-03:** "Paciente o cliente" como texto (sin tildes), filtro extra de tipo, y por omisión el mes en curso.
5. **CLI-05:**
   - cada documento es un evento con número, total, estado y los pagos en el detalle;
   - solo con FAC-03 · `VER`;
   - de todas las sucursales;
   - sin acciones.
6. **FAC-04:** el efectivo cobrado se muestra como dato; la devolución desde la caja llega con la Fase 9.
7. **Firma vieja de `cli.fn_historial_listar`:** queda como obsoleta, para la Fase 10.
8. **Concurrencia de la anulación:** se cubre con el diseño y con la prueba de "ya anulado". No hay prueba con dos conexiones: `fac.documento` no se puede borrar, así que el documento confirmado quedaría para siempre en la base.
9. **Agregado: formato carta de la factura y del recibo.**
   - Carta o media carta, con el estilo de la receta.
   - Lleva todos los datos fiscales de la hoja matricial.
   - Logo: el de factura y, si no hay, el del login.
   - Parámetro `FORMATO_FACTURA` (`MATRICIAL` por omisión) para la emisión. En la reimpresión el usuario elige el formato, y las dos quedan en la bitácora como COPIA.
   - Queda en los pendientes con el contador (especificación §9, punto 14).

### Base de datos (`4b9c85c`); backend (`5c6ade9`); frontend (`53b243a`)

- **V037** (`5737ea32…`):
  - parámetro `FORMATO_FACTURA`;
  - `fac.fn_documento_hoja_formato`; `fn_documento_hoja` y `fn_documento_hoja_emision` reemplazadas;
  - `fac.fn_documento_listar`, `fac.fn_documento_impedimento_anular`, `fac.fn_documento_detalle`, `fac.fn_documento_reimprimir` y `fac.fn_documento_anular`;
  - firma nueva de `cli.fn_historial_listar`;
  - FAC-03 y FAC-04 habilitadas;
  - códigos 51631–51636.
- **Ensayo antes del commit**, con el MCP: la migración y un escenario completo en una sola transacción que terminaba en error a propósito (`ENSAYO_OK`), así que se revirtió todo. El escenario cubrió:
  - emitir un recibo con una línea no cobrada;
  - anular desde otra sucursal (51632), sin motivo (51633), la anulación real y otra vez (51634);
  - existencia, `DEV_ANULACION`, egreso y bitácora;
  - reimpresión en carta con la marca de anulado; otra sucursal (51631) y formato inválido (51636);
  - listado, detalle e historial con y sin permiso.
- **Aplicación:** con `aplicar_migracion`. Verificada en el catálogo: las 8 funciones `fac`, las dos firmas del historial, FAC-03 y FAC-04 habilitadas, `FORMATO_FACTURA = MATRICIAL` y `schema_migrations` en la versión 37.

### Backend

- `DocumentosController` (`api/fac/documentos`):
  - listado y detalle, con el VER de FAC-03 o de FAC-04;
  - `reimpresion`, con FAC-03 · `IMPRIMIR`; agrega el total en letras;
  - `anular`, con FAC-04 · `ANULAR`, sin caché; devuelve el detalle.
- La hoja de la emisión sale en el formato de `FORMATO_FACTURA`.
- CLI-05: `HistorialService` pasa `p_documentos` según FAC-03 · `VER` del rol. `HistorialItemDto` lleva `monto` y `sucursal`.

### Frontend

- **FAC-03:**
  - filtros y aviso de tope;
  - tabla con `Tabla`;
  - detalle con los botones "Copia matricial", "Copia carta" y "Anular" (este último lleva a FAC-04).
- **FAC-04:**
  - se busca el documento por número;
  - se ve el detalle y, si no se puede anular, el motivo que da la base;
  - aviso de lo que hará la anulación y del efectivo cobrado;
  - motivo, con el modal de anular de CLI.
- **Hoja carta (`HojaCarta.jsx`):**
  - selector de papel carta o media carta;
  - colores por variables del tema;
  - totales destacados;
  - marca ANULADO.
- **Hoja matricial:** también marca ANULADO con el motivo, sin pasar de 80 columnas.
- **Rutas:**
  - `/imprimir/fac/:id`: la de la emisión, en el formato del parámetro;
  - `/imprimir/fac/:id/copia?formato=`: la reimpresión. La hoja se pide una sola vez, así queda una sola entrada en la bitácora.
- **CLI-05:** facturas y recibos con total y pagos. La sucursal se muestra solo si el usuario trabaja con varias.
- **CFG-04:** muestra `FORMATO_FACTURA` sin cambios en la pantalla, porque los parámetros de tipo `OPCION` ya se dibujan de forma genérica.

### Pruebas

- **Backend: 397 en total, 396 en verde y 1 omitida** (R2 real), con concurrencia activada; dos corridas completas. Nuevas:
  - `FacturacionAnulacionBaseTests` (9):
    - anulación completa, con el costo de la línea, CAI y costo promedio intactos, y la bitácora;
    - motivo, otra sucursal, inexistente, sucursal inactiva, ya anulado e inmutabilidad del anulado;
    - factura del mes pasado (51635), recibo del mes pasado, mes del documento cerrado y mes en curso cerrado;
    - artículo desactivado y documento sin egreso;
    - listado con sus filtros y tope;
    - detalle;
    - reimpresión: matricial y carta, logo de respaldo, bitácora y marca de anulado;
    - `FORMATO_FACTURA` en la emisión;
    - historial con y sin permiso, e IMP-03 sin montos.
  - `FacturacionConsultaHttpTests` (3): FAC-03 por HTTP, FAC-04 con `ANULAR` sin caché, y CLI-05 con y sin FAC-03 · `VER`.
  - Se ajustó `ConfiguracionHttpTests`: el conteo de parámetros pasa de 10 a 11.
- **Frontend: 146 de 146.** Nuevas: 6 en `fac.test.js`, 1 en `cli.test.js` y `HojaCarta.test.js` (2), que dibuja la hoja carta y comprueba que lleva todos los datos fiscales. `lint` y `build` limpios.
- **Base limpia** al terminar. Solo quedan el documento y el egreso reales que ya había; ningún anulado, `DEV_ANULACION`, cierre ni sucursal de prueba, y `FORMATO_FACTURA = MATRICIAL`.

### Criterios que tomé, para revisión

- **Recibo en carta:** como en la matricial y en la especificación §4.7, solo lleva el total, sin desglose del ISV.
- **Logo:**
  - en la carta sale siempre: el de factura o, si no hay, el del login. `MOSTRAR_LOGO_FACTURA` sigue aplicando solo a la matricial;
  - en la carta, el logo no se pasa a gris, a diferencia de la matricial.
- **Emisión:** "Imprimir original" e "Imprimir copia" de FAC-01 usan el formato del parámetro.
- **Papel:** carta o media carta se elige en la pestaña de impresión (por omisión, carta). La bitácora guarda el formato, no el papel.
- **El mes de la factura SAR** se compara con la fecha de hoy en Honduras.
- **FAC-04 busca con el listado de FAC-03:** el listado acepta el VER de cualquiera de las dos pantallas.

### Pendientes y notas

- **Contador:** especificación §9, puntos 13 y 14.
- **Fase 8:** REP-04 y REP-05 con la anulada en cero.
- **Fase 9:**
  - la devolución del efectivo se agrega dentro de `fac.fn_documento_anular`, que ya devuelve `efectivo` y `cajaSesionId`;
  - `CAJA_OBLIGATORIA`.
- **Fase 10:** quitar la firma vieja de `cli.fn_historial_listar`.
- **Sin probar en el navegador.**
- **Sucursal SEC:** sigue activa en la base. En la 6A quedó anotado que el usuario la desactivaría; no la toqué.

**Siguiente:** Fase 7 (egresos), en otra sesión, cuando el usuario dé el OK.

## Fase 7 · 2026-12-08 · Gastos (EGR-01), consumo interno (EGR-02) y revisión de listados con tope

Conexión confirmada con el MCP: `clinica_kw1m`, en la versión 37 al empezar.

### Decisiones del usuario

1. **Proveedor y número de documento** del gasto: opcionales. El número exige proveedor. La regla de no repetir aplica solo cuando vienen los dos.
2. **Comprobante:** opcional al crear; se agrega o reemplaza después.
3. **Consumo:** se identifica por su id ("Consumo N.º 15"); puede haber huecos.
4. **Observación del consumo:** opcional, hasta 500 caracteres.
5. **CLI-05 con insumos:** con EGR-02 · `VER`, de todas las sucursales, con artículos, cantidades y valor al costo, sin acciones. IMP-03 sigue sin montos.
6. **Compra contra gasto:** la compra también se rechaza si un gasto manual vigente tiene el mismo proveedor y número.
7. **Listados con tope:** una prueba HTTP por listado y el aviso "Mostrando N de M" donde faltaba.

### Base de datos (`0d8826a`)

- **V038** (`36fdca59…`): gasto manual (registrar, editar, anular), `egr.egreso_comprobante` con historial, protecciones "nada se borra" de `egr.egreso`, candado del par común con la compra (`inv.fn_compra_registrar` reemplazada), `egr.fn_egreso_listar` con los cuatro orígenes; EGR-01 habilitada; códigos 51701–51718.
- **V039** (`0484fc25…`): `egr.consumo` y `egr.consumo_linea`, registrar y anular con kárdex (`CONSUMO`, `DEV_ANULACION`) y egreso `CONSUMO`; `inv.fn_movimiento_documento` reemplazada; firma nueva de `cli.fn_historial_listar` con `p_insumos` (la de 5 parámetros queda obsoleta); EGR-02 habilitada; códigos 51720–51730.
- Aplicadas con `aplicar_migracion` y verificadas en el catálogo: tablas, funciones, triggers, índices, las dos pantallas habilitadas y `schema_migrations` en la versión 39.

### Backend

- `GastosController` (`api/egr/gastos`) y `ConsumosController` (`api/egr/consumos`), con `GastosService`, `ConsumosService` y `EgresosRepository`. Rutas en `database.md` §9 (`egr`).
- El comprobante se valida por su contenido en la API, se guarda en la carpeta `comprobantes/` del almacén y, si la base lo rechaza, se borra. `ClaveAlmacen` admite solo `adjuntos/` y `comprobantes/`.
- El middleware traduce `uq_egreso_documento` y `uq_egreso_comprobante_vigente`.
- CLI-05: `HistorialService` pasa `p_insumos` según EGR-02 · `VER`.

### Frontend

- **EGR-01:** filtros (fechas, origen, categoría, proveedor, estado, texto), aviso de tope, tabla con `Tabla`; detalle con el historial de comprobantes (Ver y Descargar), subir o reemplazar comprobante, editar (fecha y monto bloqueados fuera del mes en curso) y anular.
- **EGR-02:** listado, detalle, registro con búsqueda de artículos y de paciente, atención opcional, valor al costo y anulación. `?atencion=` abre el formulario con la atención ya elegida.
- **CLI-02:** botón "Insumos usados" (con EGR-02 · `VER` y `CREAR`).
- **CLI-05:** evento "Insumos" con el valor al costo.
- **Avisos de tope agregados:** CFG-02 (CAI) y la lista de proveedores de INV-02. Los demás listados ya lo tenían.

### Pruebas

- **Backend: 455 en total, 454 en verde y 1 omitida** (R2 real), con concurrencia activada. Nuevas:
  - `EgresosBaseTests` (16): registro con comprobante y bitácora; validaciones del gasto; el par no se repite entre gastos ni con compras, en los dos sentidos; fecha y monto solo en el mes en curso y la descripción siempre; solo manuales de la sucursal y un anulado no cambia; comprobante reemplazado conservado y su apertura en la bitácora; protecciones "nada se borra"; listado con los cuatro orígenes. Consumo: existencia al costo promedio y egreso; valor 0 sin egreso; validaciones y sin existencia; con atención el paciente sale de ella, CLI-05 lo muestra con y sin permiso, y al eliminar el historial el consumo pierde el vínculo; anulación con `DEV_ANULACION`; mes cerrado; inmutable; listado con filtros.
  - `EgresosHttpTests` (7): ciclo completo del gasto con comprobante; validación del archivo sin dejar archivos si el registro falla; errores sin detalles de la base; permisos de cada acción; consumo desde una atención; consumo rechazado y permisos; CLI-05 sin EGR-02 · `VER` no muestra insumos.
  - `EgresosConcurrenciaTests` (5): el gasto espera a la compra con el mismo par y se rechaza, y al revés; dos consumos del mismo artículo no sacan más de lo que hay; el consumo espera a la compra y se valora con el costo nuevo; la compra espera al consumo sin espera circular.
  - `ListadosConTopeHttpTests` (30): una por cada listado con tope, con 201 filas: `truncado`, `totalFilas` y `limite`.
  - `AlmacenTests`: carpeta de comprobantes y rechazo de cualquier otra.
- **Frontend: 159 de 159** (nuevas en `egr.test.js` y `cli.test.js`). `lint` y `build` limpios.
- **Base limpia** al terminar: sin consumos, comprobantes ni datos `[PRUEBA]`/`[CONCURRENCIA]`.

### Criterios que tomé, para revisión

- **Mes cerrado al editar:** la descripción y el comprobante se cambian siempre; categoría, proveedor y número exigen el mes del gasto abierto (§4.2: no se modifican operaciones de un mes cerrado); fecha y monto, solo en el mes en curso.
- **EGR-01 muestra cuatro orígenes:** además de manual, compra y consumo, el egreso `DOCUMENTO` (líneas no cobradas de la 6A), solo de lectura.
- **Ver o descargar un comprobante** queda en la bitácora (`VER`/`DESCARGAR`), como los adjuntos clínicos.
- **Consumo desde una atención:** si solo viene la atención, el paciente sale de ella. El consumo toma la fecha de hoy.
- **Tope del consumo:** 100 artículos, cantidad entera de 1 a 9999 (igual que la factura).
- **Código 51719:** reservado, sin uso.

### Pendientes y notas

- **Egreso 243:** es una compra **real** registrada hoy (2026-12-08 18:48) por el usuario `annyg` en Principal, no un dato de prueba. Lo dejé intacto.
- **Fase 9:** la salida de caja con gasto (no cambia fecha ni monto ni se anula desde EGR-01).
- **Fase 10:** quitar las firmas viejas de `cli.fn_historial_listar` (4 y 5 parámetros), con autorización.
- **Sin probar en el navegador.**

**Siguiente:** Fase 8 (reportes y dashboard), en otra sesión, cuando el usuario dé el OK.

---

## Fase 8A · 2026-12-11 · Reportes REP-01 a REP-06, filtro de sucursal, impresión y Excel

Conexión confirmada con el MCP: `clinica_kw1m`, en la versión 39 al empezar.

### Cambio de plan del usuario (pruebas)

- Al empezar, el usuario pidió no correr las pruebas de concurrencia contra `clinica_kw1m` y proponer una base de pruebas aparte. Las desactivé y propuse el candado. Luego cambió el plan: **no se crea una base de pruebas**. Todos los datos actuales son de prueba (incluida la compra de `annyg`, el egreso 243) y en la Fase 10 se resetea todo. Las pruebas siguen corriendo contra `clinica_kw1m` y las de concurrencia **volvieron a activarse** en `pruebas.local.runsettings`.
- Notas para la Fase 10 (en `plan.md`): decidir dónde corren las pruebas antes de operar con datos reales, con el candado propuesto (`ConnectionStrings:Pruebas`; omitirlas si la base es `clinica_kw1m` o si su nombre no termina en `_pruebas`; un MCP aparte, `postgres-pruebas`), y el reseteo de datos (qué se conserva y qué se borra; la lista exacta la confirma el usuario).

### Decisiones del usuario (8A y 8B)

1. **"Todas":** el administrador o un usuario asignado a todas las sucursales activas; incluye el historial de las inactivas.
2. **REP-01 por forma de pago:** lo cobrado con ISV, en la columna **"Cobrado (ISV incluido)"**.
3. **REP-03:** el egreso `DOCUMENTO` (insumos no cobrados) va con el consumo interno, como dato informativo, sin restarse.
4. **REP-05:** los saltos se calculan sobre la serie completa (todas las sucursales).
5. **REP-04 y REP-05** sin tope.
6. **REP-06** sigue la regla general de sucursal.
7. **Bitácora:** solo la impresión de REP-06. El Excel exige REP-04 · `IMPRIMIR`.
8. **Para la 8B:**
   - REP-07: solo la existencia actual, sin los artículos en cero.
   - REP-09: solo EGR-02.
   - REP-10: "consumidos" suma el consumo interno y las líneas no cobradas.
   - DSH-01 por bloque: ingresos con REP-01 · `VER`, citas con PAC-02 · `VER`, existencias con INV-05 · `VER`, CAI con FAC-01 · `VER` o CFG-02 · `VER`. Los bloques van en Inicio y en su ruta.

### Base de datos (`acd1b4d`)

- **V040** (`9e892ad7…`): esquema `rep` con el filtro de sucursal, el encabezado de la impresión y los reportes REP-01 a REP-06. REP-03 tiene **una sola consulta** (`rep.fn_utilidad_filas`), que usan la pantalla y la foto del cierre (`rep.fn_utilidad_mes_json`, para la Fase 9). También: índices por fecha, códigos 51801–51808 y REP-01 a REP-06 habilitadas. Detalle en `database.md`.
- Aplicada con `aplicar_migracion` y verificada en el catálogo (funciones, índices, pantallas, `schema_migrations` en la versión 40). Consultas de humo sobre los datos actuales:
  - recibos de diciembre: 1,807.50, cuadrados por forma de pago y por servicio;
  - egresos: compra 200.00 y no cobrado 3.50;
  - utilidad: 1,607.50.

### Backend

- `ReportesController` (`api/rep`), `ReportesService` y `ReportesRepository`. Las funciones devuelven el JSON y la API lo pasa tal cual (`JsonElement`). Las impresiones agregan el encabezado de la sucursal del filtro. Rutas en `database.md` §9 (`rep`).
- **Excel de REP-04:** con ClosedXML 0.105.1, en tres hojas (Resumen por CAI, Facturas con las anuladas en cero, Saltos), con formato `#,##0.00` y anchos fijos.

### Frontend

- **Módulo `rep`** (carga diferida):
  - rutas `/rep/REP-01` a `/rep/REP-06` y `services/rep.js`;
  - la misma presentación de cada reporte en pantalla y en la impresión (`Cuerpos.jsx`); tablas con `Tabla` (encabezados fijos) y aviso "Mostrando N de M" en los detalles con tope.
- **Filtro de sucursal:** "La de la sesión" por omisión. Las sucursales del usuario, y "Todas" si las tiene todas, solo cuando `mostrarFiltro`. Con "Todas", las tablas muestran la sucursal de cada fila.
- **Pantallas:**
  - REP-01: agrupado por día, tipo, forma de pago ("Cobrado (ISV incluido)"), médico o servicio; el ISV de los recibos y los anulados aparte.
  - REP-02: los cuatro orígenes con nombres legibles; resumen y detalle.
  - REP-03: meses en columnas, con las filas informativas separadas.
  - REP-04: CAI, saltos, facturas y botón **Excel**.
  - REP-05: tipos, saltos con o sin cambio de correlativo, y recibos.
  - REP-06: búsqueda del paciente, documentos con pagos e insumos.
- **Impresión** (`/imprimir/rep/:codigo`, carta, pestaña propia): encabezado del consultorio (logo y colores) y los filtros aplicados. REP-06 se pide por POST y queda en la bitácora.

### Pruebas

- **Backend: 474 en total, 473 en verde y 1 omitida** (R2 real), con concurrencia activada. Nuevas:
  - `ReportesBaseTests` (11):
    - ingresos sin anulados y el ISV de recibos aparte;
    - forma de pago, servicio y médico cuadran con el resumen (sin las líneas no cobradas);
    - aislamiento por sucursal y "Todas";
    - egresos de los cuatro orígenes, grupos y tope;
    - utilidad con el consumo informativo, y la foto del cierre con la misma consulta;
    - REP-04 con dos CAI, anulada en cero y salto 3–5;
    - REP-05: un salto con y sin cambio de correlativo, y saltos sobre la serie completa;
    - REP-06: totales, pagos, insumos, tope y bitácora; 51301;
    - filtro de sucursal (51801, 51802, opciones);
    - validaciones 51803–51808.
  - `ReportesHttpTests` (6):
    - permisos VER e IMPRIMIR;
    - filtro de sucursal: 403 por otra sucursal y por "Todas" sin tenerlas, y 422 con el rango invertido;
    - el administrador con "Todas";
    - el Excel se abre con ClosedXML: 3 hojas, totales y saltos; sin `IMPRIMIR`, 403;
    - REP-06: la consulta no deja bitácora y la impresión sí, con 404 y 403;
    - tope del detalle de REP-02.
- **Frontend: 174 de 174** (15 nuevas en `rep.test.js`). `lint` y `build` limpios.
- **Base limpia** al terminar: sin datos `[PRUEBA]`/`[CONCURRENCIA]`. Solo quedan los 3 recibos y los 2 egresos que ya existían.

### Criterios que tomé, para revisión

- **Rango por omisión:**
  - REP-01 y REP-02: el mes en curso hasta hoy;
  - REP-03: de enero al mes en curso;
  - REP-04 y REP-05: el mes en curso;
  - REP-06: del 1 de enero a hoy.
  - En todos, las fechas salen de `GET /api/sistema/fecha`.
- **Agrupación por omisión:** REP-01 por día; REP-02 por categoría.
- **REP-06 en pantalla** muestra hasta 200 documentos y 200 consumos (con aviso); la impresión, hasta 5000.
- **Fechas y meses obligatorios** en todos los reportes (51803, 51808); el frontend los valida antes.
- **Encabezado de la impresión:** dirección y teléfono de la sucursal del filtro; con "Todas", los del consultorio.

### Pendientes y notas

- **Caída de la base durante la primera corrida completa:** 17 pruebas fallaron por conexión. El servidor entró en recuperación (`57P03 the database system is in recovery mode`) a mitad de la corrida. El postmaster no se reinició (sigue con su arranque del 2026-12-05), así que fue la caída de un proceso, probablemente por memoria, con muchas conexiones en paralelo. Ningún fallo fue de una aserción. La segunda corrida completa pasó entera. Conviene vigilarlo; para la Fase 10 refuerza la decisión de no correr pruebas contra la base de producción.
- **NU1903** (`Microsoft.Bcl.Cryptography` 10.0.2): llega por `Microsoft.AspNetCore.Authentication.JwtBearer` → `Microsoft.IdentityModel.Tokens`. No viene de ClosedXML y es anterior a esta fase. Se resuelve al actualizar esos paquetes, en la Fase 10 o cuando haya versión corregida.
- **Sin probar en el navegador.**

**Siguiente:** Fase 8B (REP-07 a REP-10 y DSH-01), en otra sesión, cuando el usuario dé el OK.

---

## Fase 8A · Correcciones de la revisión (2026-12-11)

El usuario revisó la 8A y aprobó los valores por omisión. Antes de la 8B pidió dos correcciones.

### 1. NU1903: paquete JWT sin la vulnerabilidad

- **Vulnerabilidad:** CVE-2026-128145 (GHSA-jhxf-6qff-p2jg), gravedad alta (CVSS 7.5): validar JSON o CBOR armado a propósito consume CPU en exceso, y un atacante sin autenticar puede provocar una denegación de servicio.
  - Afecta a `Microsoft.Bcl.Cryptography`, `System.Text.Json`, `System.Formats.Cbor` y al runtime de .NET de 10.0.0 a 10.0.15; está corregida en 10.0.16.
  - Llegaba por `Microsoft.IdentityModel.Tokens` 8.25.0 (la última), que depende de `Microsoft.Bcl.Cryptography` 10.0.2. Ninguna versión de IdentityModel trae todavía la corregida.
- **Versiones que quedaron:**
  - `Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.15 → **10.0.16**.
  - `Microsoft.Bcl.Cryptography` → **10.0.16**, como referencia directa con un comentario: se quita el pin cuando IdentityModel dependa de una versión corregida.
  - Familia `Microsoft.IdentityModel.*` y `System.IdentityModel.Tokens.Jwt` alineada en **8.25.0**: antes, `Protocols` y `OpenIdConnect` iban en 8.19.2. Se agregó `Microsoft.IdentityModel.Protocols.OpenIdConnect` 8.25.0.
  - En las pruebas, `Microsoft.AspNetCore.Mvc.Testing` → **10.0.16**.
  - `dotnet list package --vulnerable --include-transitive`: ningún paquete vulnerable. El build ya no muestra NU1903.
- **El runtime también cuenta:**
  - En Render, la imagen `mcr.microsoft.com/dotnet/aspnet:10.0` toma el último parche (10.0.16 o posterior) en cada build.
  - En la máquina de desarrollo está instalado el runtime 10.0.12 (SDK 10.0.401), que es vulnerable. Conviene instalar el SDK o runtime 10.0.16; no lo instalé.

### 2. Las pruebas no tumban la base

- **Paralelismo:** como mucho 4 pruebas a la vez (`[assembly: Xunit.v3.Parallelization(MaxThreads = 4)]` en `Infraestructura/ParalelismoPruebas.cs`). Antes era una por procesador. Las colecciones que ya desactivaban el paralelismo siguen igual.
- **Pool de la conexión de pruebas** (`ConexionPrueba`):
  - `Max Pool Size` = 20: con 4 pruebas en paralelo y hasta 4 conexiones por prueba de concurrencia, el pico es 16;
  - `Timeout` = 60 s para esperar un lugar en el pool;
  - `Connection Idle Lifetime` = 30 s;
  - `Application Name` = `Consultorio.Tests`, para verlas en `pg_stat_activity`.
- La API que levantan las pruebas sin `DbPrueba` usa la misma cadena, con el mismo tope (`ApiFactory`). Antes tomaba la de `conexion.local.json`, con el pool por omisión de 100.
- No cambia lo que se prueba.
- **Fase 10** (en `plan.md`): revisar el plan de PostgreSQL de Render (memoria y conexiones) antes de producción. Hoy: `shared_buffers` 64 MB, `effective_cache_size` 192 MB y `max_connections` 100.

### Pruebas

- **Backend: 474 en total, 473 en verde y 1 omitida** (R2 real), con concurrencia activada, en 6 min 4 s (antes, unos 4 min). Durante la corrida, `pg_stat_activity` mostró siempre 4 conexiones de `Consultorio.Tests`; al terminar, ninguna. La base quedó limpia.
- **Frontend:** sin cambios.

---

## Fase 8B · 2026-12-11 · Reportes REP-07 a REP-10 y dashboard DSH-01

Conexión confirmada con el MCP: `clinica_kw1m`, en la versión 40 al empezar.

### Decisiones del usuario al iniciar la 8B

Aprobó las cuatro recomendaciones y agregó una:
1. **Inicio** muestra cada bloque solo con su permiso, sin exigir DSH-01 · `VER`. DSH-01 · `VER` es para la ruta `/dsh/DSH-01` y su entrada del menú.
2. **REP-10:** ranking de 10, 20 (por omisión) o 50 artículos.
3. **REP-07** incluye los artículos inactivos con existencia distinta de cero (como INV-01). Los que no controlan inventario no salen.
4. **DSH-01, citas del día:** las de toda la sucursal. **Agregado del usuario:** si el usuario está ligado a un médico, el bloque trae la casilla "Solo mis citas", marcada por omisión; al desmarcarla ve todas las de la sucursal.

Quedaron en la especificación (§4.9) y en `plan.md`.

### Base de datos (`2a71aed`)

- **V041** (`7d5ec311…`):
  - `rep.fn_existencias_valorizadas` (REP-07), `rep.fn_movimientos_inventario` (REP-08), `rep.fn_consumo_interno` (REP-09), `rep.fn_articulos_mas_movidos` (REP-10) y `rep.fn_dashboard` (DSH-01);
  - índices `ix_movimiento_fecha` e `ix_consumo_fecha`;
  - códigos 51809–51811;
  - habilita REP-07 a REP-10 y DSH-01.
- Aplicada con `aplicar_migracion` y verificada en el catálogo: funciones, índices, pantallas y `schema_migrations` en la versión 41.
- Consultas de humo sobre los datos actuales:
  - REP-07: 2 artículos con valor 200.00 y 4 existencias negativas aparte;
  - REP-08: 6 movimientos;
  - REP-10: 3 artículos vendidos y la jeringa no cobrada como consumida (3.50);
  - DSH-01: ingresos del mes 1,807.50, sin CAI activo y 77 artículos agotados.

### Backend (`fbc392e`)

- En `ReportesController` (`api/rep`):
  - `existencias/opciones`, `existencias` y su impresión;
  - `articulos`, `movimientos` y su impresión;
  - `consumo` y su impresión;
  - `mas-movidos` y su impresión.
- `opciones` acepta también REP-07 a REP-10.
- `DashboardController` (`GET api/dsh?soloMisCitas`) con `DashboardService`:
  - entra quien tenga DSH-01 · `VER` o el permiso de algún bloque;
  - cada bloque sin permiso llega en `null`;
  - el CAI se calcula con `EstadoCai`, la misma regla de CFG-02 y FAC-01.
- Rutas en `database.md` §9 (`rep`, Fase 8B).

### Frontend (`ca0ed35`)

- **REP-07 a REP-10** en el módulo `rep` (`CuerposInventario.jsx`): filtros, la misma presentación en pantalla y en la impresión, tablas con `Tabla` y avisos "Mostrando N de M".
  - REP-07: categoría y texto; totales por categoría; las negativas en otra tabla, en rojo y sin valor.
  - REP-08: rango, tipo y búsqueda de artículo (activos o no); resumen por tipo y detalle cronológico.
  - REP-09: por artículo o por paciente.
  - REP-10: los dos rankings, con el desglose de consumo interno y no cobrados.
- **DSH-01** (módulo `dsh`): bloques de ingresos (hoy y el mes), CAI (estado y alertas), citas de hoy (casilla "Solo mis citas" si el usuario está ligado a un médico) y existencias bajo mínimo (los 10 primeros). Cada bloque lleva un enlace a su pantalla.
  - Van en Inicio, antes de los accesos rápidos, y en `/dsh/DSH-01`.

### Pruebas

- **Backend: 501 en total, 500 en verde y 1 omitida** (R2 real), con concurrencia activada, en 6 min 25 s. Nuevas:
  - `ReportesInventarioBaseTests` (9):
    - existencias al costo promedio, sin las de cero, con el inactivo y la negativa aparte sin valor; categoría y tope;
    - cada sucursal y "Todas";
    - movimientos con resumen por tipo, filtros y tope;
    - REP-09 solo con EGR-02 vigente, por artículo y por paciente;
    - REP-10: vendidos = cobradas, consumidos = consumo + no cobradas, sin anulados; el ranking corta en el tope;
    - validaciones 51803, 51805, 51809, 51810, 51811;
    - dashboard: ingresos sin anulados ni otra sucursal, citas, bajo mínimo, CAI y bloques en `null`;
    - "Solo mis citas" con y sin médico ligado.
  - `ReportesInventarioHttpTests` (6):
    - VER e IMPRIMIR de cada reporte, con encabezado;
    - sucursal de la sesión y 403 con otra o con "Todas"; ranking 20 por omisión y 422 con 15;
    - 404 y 422 en REP-08 sin detalles de la base;
    - DSH-01 por rol (cada bloque con su permiso, solo DSH-01 sin bloques, y 403 sin ninguno);
    - CAI por vencer con su alerta, y el aviso sin CAI;
    - el médico ve sus citas por omisión y todas al desmarcar.
  - `DashboardCaiTests` (8, unitarias): el bloque del CAI con `EstadoCai`.
  - `ListadosConTopeHttpTests` (+4): REP-07, artículos de REP-08, detalle de REP-08 y de REP-09.
- **Frontend: 182 de 182** (8 nuevas en `rep.test.js` y `dsh.test.js`). `lint` y `build` limpios.
- **Base limpia** al terminar: sin datos `[PRUEBA]`/`[CONCURRENCIA]` ni conexiones de las pruebas.

### Criterios que tomé, para revisión

- **Rango por omisión** de REP-08, REP-09 y REP-10: el mes en curso hasta hoy (como REP-01 y REP-02). REP-07 no tiene fechas: es la existencia de hoy.
- **Valor:** REP-07, existencia × costo promedio actual (global). REP-08, REP-09 y REP-10, el costo guardado en cada movimiento o línea.
- **Orden:**
  - REP-08 cronológico (con tope, se ven los primeros);
  - REP-09 por artículo de mayor a menor valor, y por paciente por nombre;
  - REP-10 por cantidad y, en empate, por ingresos o valor.
- **REP-09 informa los consumos anulados aparte**, sin sumarlos, como REP-01 con los documentos.
- **DSH-01:**
  - los ingresos son sin ISV y sin anulados, de hoy y del mes hasta hoy;
  - las citas incluyen las tres situaciones (programada, atendida y cancelada), con tope de 100;
  - las existencias son las de INV-05 (bajo mínimo y agotados, solo activos);
  - sin CAI activo, el bloque avisa que no se pueden emitir facturas SAR;
  - no se refresca solo.
- **Sin bitácora** en las impresiones de la 8B (solo REP-06 la tiene).
- **El bloque del CAI** enlaza a CFG-02 si el rol lo ve; si no, a FAC-01.

### Pendientes y notas

- **La API local estaba corriendo** (proceso 23136) y bloqueaba `bin/`. No la detuve: compilé y probé con `--artifacts-path backend/obj/art8b` (carpeta ignorada). Para ver la 8B en local hay que reiniciar la API.
- **77 artículos agotados** en Principal: son del catálogo, sin existencia cargada. *Resuelto en la revisión (V042): ya no salen como agotados en INV-05 ni en el dashboard.*
- **Sin probar en el navegador.**

**Siguiente:** Fase 9 (cierre de mes, notas aclaratorias, constancias y caja), en otra sesión, cuando el usuario dé el OK.

---

## Fase 8B · Revisión del usuario (2026-12-12)

El usuario revisó la 8B y aprobó los criterios. Pidió un ajuste.

### Agotados solo con movimientos en la sucursal

- **Regla:** en INV-05 y en el bloque de existencias de DSH-01, un artículo cuenta como agotado solo si alguna vez tuvo movimientos en esa sucursal. Los que nunca tuvieron existencia ahí no aparecen como agotados. "Bajo mínimo" sigue igual.
- **V042** (`8b1c39a7…`, commit `10d5527`): `inv.fn_existencia_listar` con la misma firma. Solo cambia el filtro `ALERTA`, que ahora exige un movimiento del artículo en la sucursal para el agotado (`ix_movimiento_articulo_sucursal` cubre la consulta). La usan INV-05 y `rep.fn_dashboard`, así que los dos cambian a la vez.
  - El estado de cada fila y los demás filtros no cambian: en INV-01, el filtro "Agotado" sigue mostrando también los que nunca se movieron.
- Aplicada con `aplicar_migracion` y verificada: `schema_migrations` en la versión 42. En Principal, las alertas bajan de 77 agotados a 4 (los que se vendieron sin existencia y quedaron en −1); INV-01 con "Agotado" sigue en 77.
- **Frontend** (`1deaf35`): solo los comentarios de INV-05 y de `dsh.js`; la regla está en la base.

### Pruebas

- **Backend: 502 en total, 501 en verde y 1 omitida** (R2 real), con concurrencia activada, en 6 min 28 s.
  - Ajustada `La_existencia_es_por_sucursal_con_su_estado_y_las_alertas_solo_de_activos`: el artículo que solo se movió en otra sucursal ya no sale como agotado.
  - Nueva `En_las_alertas_un_agotado_cuenta_solo_si_tuvo_movimientos_en_la_sucursal`: el que entró y salió es agotado; el que nunca se movió no; el de la otra sucursal solo allá; INV-01 no cambia.
  - Dashboard: una sucursal nueva no tiene agotados; tras vender la única unidad de un artículo, ese sí cuenta, y va primero.
  - Tope de las alertas: ahora con 201 artículos bajo mínimo (existencia 1 de 5), porque los que nunca se movieron ya no salen.
- **Frontend: 182 de 182.** `lint` y `build` limpios.
- **Base limpia** al terminar.

---

## Fase 9A · Notas aclaratorias, constancias e incapacidades (IMP-04) (2026-12-12)

La Fase 9 se divide en tres partes, aprobadas por el usuario: **9A** clínica, **9B** caja (FAC-05) y **9C** cierre de mes (CFG-05).

### Decisiones del usuario

- **Quién emite:**
  - incapacidad: solo el médico que hizo la atención, ligado y activo;
  - constancia común: cualquier médico ligado y activo, a su nombre;
  - nota aclaratoria: solo el médico de la atención o el administrador.
- **Permisos:** emitir con CLI-02 · `CREAR`, anular con `ANULAR`, imprimir con `IMPRIMIR`. La nota, con CLI-02 · `EDITAR` (especificación).
- **Contenido:**
  - constancia: texto libre obligatorio, con plantillas del frontend editables antes de guardar ("Asistencia a consulta", "Buena salud", "Para centro educativo", "En blanco"); la base guarda solo el texto final;
  - incapacidad: días (1–90), fecha de inicio y texto opcional; el botón "Copiar diagnóstico" pega el de la atención solo si el médico lo pulsa.
- **Fechas:** la incapacidad, solo para atenciones de los últimos 7 días; inicio por omisión la fecha de la atención, no antes ni más de 7 días después; fin = inicio + días − 1. La constancia común no tiene límite de fecha.
- **IMP-03:** notas bajo cada atención; constancias una línea cada una, las anuladas con su motivo.
- **Una sola serie de números** para constancias e incapacidades.

### Base de datos

- **V043** (`9439d84d…`, commit `83e4ddb`): ensayada con el MCP y revertida, luego confirmada, aplicada con `aplicar_migracion` y verificada (2 tablas, la secuencia, 11 funciones, 2 triggers y 6 índices). Detalle en `database.md` (§9 `cli`, Fase 9A) y códigos 51450–51467 en §10.
- `cli.fn_atencion_acciones` dice qué puede hacer el usuario sobre una atención (nota, constancia, incapacidad, rango del inicio); el frontend solo muestra botones con eso, la base vuelve a validar todo.
- Reemplazadas: `fn_atencion_impresion` (notas con autor), `fn_expediente_imprimir` (constancias), `fn_historial_listar` (eventos `NOTA` y `CONSTANCIA`) y `fn_historial_eliminar` (borra y cuenta notas y constancias: requisito de la 4B).
- Bitácora sin texto clínico: solo ids, número, tipo, estado y motivo.

### Backend

- `GET api/cli/atenciones/{id}/acciones` (CLI-02 · `VER`).
- `api/cli/notas`: `GET ?atencionId` (`VER`), `POST` (`EDITAR`).
- `api/cli/constancias`: `GET ?pacienteId|atencionId` y `GET {id}` (`VER`; sin paciente ni atención, 400), `POST` (`CREAR`), `POST {id}/anular` (`ANULAR`), `POST {id}/impresion` (`IMPRIMIR`). La sucursal de la constancia es la de la sesión.

### Frontend

- Detalle de la atención (CLI-02): notas y constancias con su estado; botones "Nota aclaratoria", "Constancia" e "Incapacidad" según las acciones; anular con motivo; imprimir las vigentes.
- Formularios: plantillas de constancia, "Copiar diagnóstico", fecha de fin calculada a la vista.
- CLI-05: eventos de nota (con "Ver atención") y de constancia (imprimir si está vigente); el aviso de eliminar historial menciona notas y constancias.
- Impresiones: IMP-04 nueva (`/imprimir/constancia/:id`), con firma y sello; IMP-02 con notas (fecha y autor); IMP-03 con la sección "Constancias e incapacidades".

### Pruebas

- **Backend: 518 en total, 517 en verde y 1 omitida** (R2 real), con concurrencia activada, en 6 min 48 s.
  - `NotasConstanciasBaseTests` (11): reglas de notas (hoy no, solo su médico o el administrador, no se editan ni borran), de constancias e incapacidades (quién emite, 7 días, días 1–90, rango del inicio, fin calculado, serie única, anulación por emisor o administrador, anulada no se imprime), impresiones, historial y eliminación del historial.
  - `NotasConstanciasHttpTests` (3): permisos y códigos HTTP.
  - `ClinicaConcurrenciaTests` (+2): dos constancias simultáneas reciben números distintos sin esperarse; una nota creada mientras se elimina el historial espera y no queda huérfana.
- **Frontend: 189 de 189.** `lint` y `build` limpios.
- **Base limpia** al terminar: sin notas, constancias, atenciones ni usuarios de prueba.

### Para la revisión

- La nota aclaratoria no exige que el médico esté activo (sí que sea el médico de la atención) ni médico ligado para el administrador; queda con el `medico_id` del autor si lo tiene.
- La redacción de las plantillas de constancia es una propuesta: se puede cambiar en `src/modulos/cli/cli.js` sin tocar la base.
- El encabezado de IMP-04 (`cli.fn_encabezado_impresion`, como las demás impresiones) toma dirección y teléfono de la sucursal de la sesión que imprime, no de la que emitió; la constancia guarda la sucursal que la emitió.
- **Sin probar en el navegador.**

**Siguiente:** Fase 9B (caja, FAC-05), en otra sesión, cuando el usuario dé el OK.

---

## Fase 9A · Revisión del usuario (2026-12-12)

El usuario aprobó los puntos 1 (nota sin exigir médico activo) y 2 (redacción de las plantillas). Pidió un cambio en el punto 3.

### Encabezado con la sucursal que emitió el documento

- **Regla:** las impresiones clínicas muestran la dirección y el teléfono de la sucursal donde se emitió el documento, no la de quien imprime:
  - IMP-04 (constancia e incapacidad): la sucursal guardada en la constancia;
  - IMP-01 (receta) e IMP-02 (atención): la sucursal de la atención;
  - IMP-03 (expediente): la de quien imprime, porque abarca varias atenciones.
  - Facturas y reportes no cambian.
- **V044** (`ae7636f8…`, commit `10be68a`): nueva `cli.fn_encabezado_impresion(p_sucursal_id)`; la versión sin parámetro la llama con la sucursal de la sesión, así que las demás impresiones no cambian. `fn_receta_imprimir`, `fn_atencion_imprimir` y `fn_constancia_imprimir` pasan la sucursal que emitió, con la misma firma. Aplicada con `aplicar_migracion` y verificada: `schema_migrations` en la versión 44.
- **Frontend:** sin cambios; pinta el encabezado que recibe.

### Pruebas

- **Backend: 519 en total, 518 en verde y 1 omitida** (R2 real), con concurrencia activada, en 6 min 59 s.
  - Nueva `Las_impresiones_clinicas_llevan_la_sucursal_donde_se_emitio_el_documento`: atención en una sucursal, constancia emitida desde otra e impresión desde una tercera. IMP-01 e IMP-02 salen con la de la atención, IMP-04 con la de la constancia, IMP-03 con la de la sesión, y una sucursal sin dirección toma la del consultorio.
- **Base limpia** al terminar.

**Siguiente:** Fase 9B (caja, FAC-05), cuando el usuario dé el OK.

---

## Fase 9B · Caja (FAC-05) (2026-12-12)

### Decisiones del usuario

- **Permisos FAC-05:**
  - `CREAR`: abrir la caja y registrar salidas;
  - `EDITAR`: cerrarla;
  - `ANULAR`: anular salidas;
  - `IMPRIMIR`: cuadre y corte parcial;
  - `VER`: consultar.
- **Historial:** cada usuario ve sus cajas; el administrador, todas las de la sucursal.
- **Salidas:**
  - solo el dueño, en su caja abierta; el administrador no registra salidas en una caja ajena;
  - concepto obligatorio, hasta 500 caracteres;
  - con gasto: categoría que no sea de sistema; proveedor y número opcionales;
  - el comprobante se adjunta después en EGR-01.
- **Anular una salida:** el dueño o el administrador, con la caja abierta y con motivo.
- **Cierre:**
  - efectivo esperado = fondo + cobros en efectivo vigentes − salidas vigentes;
  - en las demás formas, la suma de sus cobros vigentes;
  - lo contado va por el efectivo siempre y por cada forma con movimientos;
  - con diferencia, la observación es obligatoria. El tratamiento de la diferencia queda pendiente con el contador.
- **Devolución al anular un documento:**
  - de una caja cerrada o sin caja, si quien anula tiene su caja abierta en esta sucursal: salida `DEVOLUCION` automática; si la caja no alcanza, se rechaza;
  - si quien anula no tiene caja abierta: con `CAJA_OBLIGATORIA = SI` se rechaza; con `NO` se anula sin salida y el mensaje lo dice;
  - si el documento es de una caja todavía abierta: su esperado baja; si quedaría en negativo, se rechaza.
- **Documentos sin caja:** se advierten en el cuadre.
- **Caja abierta en otra sucursal:** con `NO` se emite sin caja; con `SI` se rechaza. El cambio de sucursal no se bloquea.
- **Cuadre impreso:** cada documento (número, cliente, total, estado) y cada salida, con los totales al final.

### Base de datos

- **V045** (`8430c6fd…`, commit `b367677`): tablas `fac.caja_sesion`, `fac.caja_salida` y `fac.caja_cierre_detalle`, protegidas con triggers (51660). Aplicada con `aplicar_migracion` y verificada: 3 tablas, 14 funciones `fn_caja*`, 6 triggers, 7 índices, 3 restricciones y FAC-05 habilitada.
  - Funciones de abrir, salida, anular salida, cerrar, actual, detalle, historial e impresión.
  - `fac.fn_documento_devolucion`: dice qué pasa con el efectivo al anular.
  - Reemplazadas: `fn_documento_emitir` (toma la caja) y `fn_documento_anular` (devolución).
  - EGR-01: `egr.egreso.caja_salida_id`. Un gasto de caja no cambia fecha ni monto (51731) ni se anula en EGR-01 (51732).
  - CFG-06: no se desactiva una sucursal con una caja abierta (51140).
  - Detalle en `database.md` (§9 `fac`, Fase 9B), orden de bloqueos en §7 y códigos en §10.
- **V046** (`d88291b0…`, commit `32aaf3e`): corrige `fac.fn_caja_detalle`. Detalle en "Para la revisión".

### Backend

- `api/fac/caja`, con un permiso por acción:
  - `VER`: `GET opciones`, `GET actual`, `GET` (historial) y `GET {id}`;
  - `CREAR`: `POST` (abrir) y `POST salidas`;
  - `ANULAR`: `POST salidas/{id}/anular`;
  - `EDITAR`: `POST {id}/cerrar`;
  - `IMPRIMIR`: `POST {id}/impresion`.
- `GET /api/fac/opciones` agrega `cajaActual`.
- `GET /api/fac/documentos/{id}` agrega `devolucion`.
- La anulación agrega `resultadoCaja`, y su mensaje dice qué pasó con el efectivo.

### Frontend

- **FAC-05:**
  - abrir con fondo;
  - resumen del efectivo (fondo, cobrado, salidas, esperado);
  - formas de pago, documentos y salidas de la caja;
  - registrar salida con gasto opcional, anular salida, cerrar con lo contado por forma (la diferencia se ve al escribir) y observación;
  - historial filtrado por fechas y estado;
  - aviso de los documentos emitidos sin caja en otra sucursal.
- **Impresión** (`/imprimir/fac/caja/:id`): cuadre, o corte parcial marcado "CORTE PARCIAL — NO ES CIERRE".
- **FAC-01:** avisa si no hay caja o si está en otra sucursal, y bloquea la emisión con `CAJA_OBLIGATORIA = SI`.
- **FAC-04:** antes de anular muestra qué pasará con el efectivo, y lo bloquea si la base da un impedimento. Después, el mensaje del resultado.
- **EGR-01:** el gasto de una salida de caja explica que no cambia fecha ni monto, y no ofrece anularlo.
- `cli/Anular.jsx` pasa a `alAnulado` lo que devolvió la anulación (las demás pantallas lo ignoran).

### Pruebas

- **Backend: 541 en total, 540 en verde y 1 omitida** (R2 real), con concurrencia activada, en 7 min 15 s.
  - `CajaBaseTests` (17):
    - abrir, esperado y salidas (dueño, esperado no negativo, gasto ligado y sus reglas en EGR-01);
    - anular salida y cierre (lo contado, observación, el administrador cierra una caja ajena, cuadre congelado);
    - emisión con `CAJA_OBLIGATORIA` y documentos sin caja en otra sucursal;
    - devolución: 51657, 51658, 51659, `SIN_CAJA`, `SIN_EFECTIVO`, y 51661 para la devolución;
    - visibilidad, impresión, protecciones y 51140.
  - `CajaHttpTests` (3): flujo completo, permiso por acción (403, 404, 422) y el mensaje de FAC-04.
  - `CajaConcurrenciaTests` (2):
    - dos aperturas simultáneas del mismo usuario se esperan y queda una sola caja;
    - desactivar la sucursal y abrir una caja en ella se esperan entre sí.
  - `FacturacionConsultaHttpTests`: el mensaje de anular ahora dice que el efectivo no salió de ninguna caja.
- **Frontend: 202 de 202** (`caja.test.js` nueva, con 12). `lint` y `build` limpios.
- **Base limpia** al terminar, verificada con el MCP: sin cajas, salidas, cierres ni usuarios o sucursales de prueba. `schema_migrations` en la versión 46.

### Para la revisión

1. **Corrección de `sinCaja` (V046):**
   - V045 listaba los documentos sin caja de la misma sucursal, como se acordó, pero esa lista siempre salía vacía: mientras la caja está abierta, todo lo que el dueño emite en esa sucursal entra en ella.
   - V046 lista los del dueño emitidos sin caja en **cualquier sucursal** mientras la caja estuvo abierta, con el nombre de la sucursal. Eso es lo que la caja no cuenta.
2. **Agregado propio (51661):** una salida `DEVOLUCION` no se anula. El efectivo ya se entregó al cliente y el documento sigue anulado. ¿De acuerdo?
3. **EGR-01** reconoce el gasto de caja por su referencia ("Salida de caja N.º X"). No hizo falta cambiar las columnas de `egr.fn_egreso_listar`.
4. **Pruebas de concurrencia más fuertes, pendientes de una decisión:**
   - Las filas de caja no se pueden borrar (51660), así que una prueba no puede confirmar cajas y limpiarlas después. Solo hay pruebas que esperan y revierten.
   - Quedan sin prueba de concurrencia: dos salidas simultáneas, emisión contra cierre y anulación contra salida.
   - El orden de bloqueos sí está aplicado en esas funciones.
   - Una opción: autorizar que la limpieza de esas pruebas desactive el trigger de protección dentro de su transacción (`/* autorizado */`).
5. **Sin probar en el navegador.**

**Siguiente:** Fase 9C (cierre de mes, CFG-05), cuando el usuario dé el OK.

---

## Fase 9B · Revisión del usuario (2026-12-12)

- **Aprobados:** la corrección de `sinCaja` (V046) y que la salida de devolución no se anule (51661).
- **Autorizado:** que la limpieza de las pruebas de concurrencia de caja desactive la protección, con condiciones:
  - solo por una variable de la propia transacción, nunca de forma global;
  - solo para borrar filas de sucursales marcadas [CONCURRENCIA];
  - con las tres pruebas que faltaban;
  - con una nota en la Fase 10 para revisar el mecanismo antes de producción.

### Base de datos

- **V047** (`1f357b1b…`, commit `4690210`): reemplaza `fac.fn_caja_proteger`.
  - La única excepción es `DELETE` con `fac.limpiando_pruebas_concurrencia = 'si'`, puesta con `set_config(…, true)` en la propia transacción, y solo de cajas, salidas y cuadres de sucursales cuyo nombre empieza con "[CONCURRENCIA] ".
  - `UPDATE`, `TRUNCATE` y las demás sucursales siguen rechazados con 51660. Ninguna función de la aplicación pone esa variable.
  - Aplicada con `aplicar_migracion` y verificada: versión 47, los 6 triggers siguen usando la función y la variable no existe fuera de una transacción.
- `plan.md`, Fase 10: revisar este mecanismo antes de producción (quitarlo o dejarlo solo para la base de pruebas, y comprobar que no haya sucursales con la marca).

### Pruebas

- **`CajaConcurrenciaTests`** confirma cajas y salidas con SQL directo y la marca, y las borra al final con la excepción. Tres pruebas nuevas, cinco en total:
  - **Dos salidas a la vez:** una salida de 70 se confirma sobre una caja de 100. La otra salida de 70 la esperó y falla con 51645, porque ve que solo quedan 30. Una de 30 sí cabe.
  - **Emitir mientras se cierra:**
    - con un cierre en curso, la emisión espera; ya cerrada la caja, el documento queda sin caja (con `CAJA_OBLIGATORIA = SI`, 51605);
    - con una emisión en curso, el cierre real espera y cierra cuando la emisión se revierte.
  - **Anular mientras se registra una salida:** el documento es de una caja cerrada y su devolución de 80 sale de la caja de quien anula, que tiene 100.
    - Si la salida de 30 en curso se revierte, la anulación devuelve los 80.
    - Si se confirma, falla con 51658: solo quedan 70.
- **`CajaBaseTests`** (+1): la excepción no aplica sin la variable ni en una sucursal sin la marca, y con las dos solo deja borrar, no modificar.
- **Corrección de una carrera:** `SucursalesBaseTests` comprueba que todo usuario tenga sucursal, y vio a un usuario de `CajaConcurrenciaTests` confirmado sin ella. Ahora `CajaConcurrenciaTests` y `ClinicaConcurrenciaTests`, que tenía el mismo riesgo desde antes, confirman al usuario y su sucursal en la misma sentencia, y los borran juntos.
- **Backend: 545 en total, 544 en verde y 1 omitida** (R2 real), con concurrencia activada, en 7 min 8 s.
- **Base limpia**, verificada con el MCP: sin cajas, salidas ni datos [CONCURRENCIA], y ningún usuario sin sucursal.
- El frontend no cambió.

**Siguiente:** Fase 9C (cierre de mes, CFG-05), cuando el usuario dé el OK.

---

## Fase 9C · Cierre de mes (CFG-05) (2026-12-12)

### Decisiones del usuario

1. **Primer mes:** el más antiguo con operaciones (documentos, cajas, salidas de caja, movimientos de inventario, ajustes, compras, egresos o consumos); sin operaciones, el mes anterior. Después, siempre el siguiente al último cerrado.
2. Los meses anteriores al primer cierre quedan cerrados.
3. **REP-03** se calcula en vivo y avisa que el mes está cerrado y que la foto oficial está en CFG-05.
4. Una caja abierta no impide cerrar. La vista previa y la confirmación **advierten** (sin bloquear) las cajas abiertas (usuario, sucursal y fecha de apertura) y las existencias negativas (artículo, sucursal y cantidad).
5. **Limpieza de las pruebas de concurrencia:** autorizada como en la caja: variable de la propia transacción, solo meses del año 2000, colección sin paralelismo y nota en la Fase 10.
6. **Ayuda visual:** INV-02 (fecha de la factura y anular compras), EGR-02 (anular consumos), EGR-01 (fechas de gastos) y FAC-05 (anular salidas). **No en INV-03:** los ajustes no se anulan (§4.6). FAC-04 ya lo cubre el impedimento de la base.
7. La confirmación muestra el mes, sus totales y los avisos; no se escribe nada.

### Base de datos

- **V048** (`47f71002…`, commit `464d43a`): `cfg.cierre_mes_historial`, protección de `cfg.cierre_mes` y del historial (51145, con la excepción de limpieza del año 2000), funciones del mes (primera operación, siguiente, último cerrado), avisos, estado, cerrar, reabrir, historial y foto. Reemplaza `cfg.fn_periodo_verificar_abierto` (los meses anteriores al primer cierre dan 51123) y habilita CFG-05. Detalle en `database.md`.
- **V049** (`8edae6ea…`, commit `2a72cec`): `egr.fn_mes_cerrado` (la ayuda "mes cerrado" de EGR-01) sigue la misma regla.
- Las dos se aplicaron con `aplicar_migracion` y se verificaron con el MCP:
  - V048: los 4 triggers, CFG-05 habilitada y `cfg.fn_cierre_estado()` (hoy el siguiente es 12/2026 y todavía no se puede cerrar);
  - V049: sin filas de cierre devuelve `false`, y el comentario está puesto.
- Códigos nuevos: 51141 a 51147.

### Backend

- `GET /api/cfg/cierre-mes` (estado), `GET …/historial`, `GET …/historial/{id}` (foto): CFG-05 · `VER`.
- `POST …/cerrar` (`{anio, mes}`): `EDITAR`. Devuelve la foto guardada, con el mensaje "Mes MM/YYYY cerrado.".
- `POST …/reabrir` (`{anio, mes, motivo}`): `ANULAR`. Devuelve el estado nuevo.
- `GET /api/sistema/fecha` devuelve `ultimoMesCerrado` (`yyyy-MM` o null) desde la base.

### Frontend (`2ecab03`)

- **CFG-05** (`cfg/CierreMes.jsx`):
  - estado (último cerrado y siguiente; el motivo si todavía no se puede cerrar);
  - vista previa de REP-03 del mes, consolidada y por sucursal, con los avisos;
  - "Cerrar MM/YYYY" con una confirmación que muestra el mes, sus totales y los avisos;
  - "Reabrir MM/YYYY" con motivo;
  - historial en `<Tabla>` con "Ver foto".
- **REP-03:** aviso cuando el rango empieza en un mes cerrado.
- **Ayuda visual** con `mesCerrado(fecha, ultimoMesCerrado)` (`cfg/cierre.js`):
  - INV-02: la fecha de la factura en un mes cerrado no pasa la validación, y una compra de un mes cerrado no ofrece "Anular" y muestra el aviso;
  - EGR-01: la fecha del gasto en un mes cerrado no pasa la validación;
  - EGR-02: un consumo de un mes cerrado no ofrece "Anular" y muestra el aviso;
  - FAC-05: una salida de un mes cerrado muestra "Mes cerrado" en lugar de "Anular".
- `cli/Anular` acepta otra etiqueta, otro botón y otro ícono (lo usa la reapertura).

### Pruebas

- **`CierreMesBaseTests`** (7, todo se revierte):
  - cierra en orden desde el mes más antiguo con operaciones (51141, 51147);
  - los meses anteriores al primer cierre quedan cerrados, también en `egr.fn_mes_cerrado`;
  - el mes en curso no se cierra (51142);
  - la foto es REP-03 del mes; al reabrir no cambia; al volver a cerrar hay versión 2 y foto nueva; el historial va del más reciente al más antiguo; 51146;
  - solo se reabre el último mes cerrado, y con motivo (51144, 51143);
  - en un mes cerrado:
    - registrar un gasto da 51123, también antes del primer cierre;
    - la descripción del gasto se puede cambiar; la categoría y anular dan 51123;
    - una compra del mes da 51123;
  - avisos de cajas abiertas y existencias negativas, sin bloquear; la salida de caja de ese mes ya no se anula (51123);
  - protección (51145), y la excepción no aplica fuera del año 2000.
- **`CierreMesHttpTests`** (2):
  - el flujo completo, con 400 y 422;
  - `ultimoMesCerrado` en `/api/sistema/fecha`, historial, foto, y 404 para una reapertura;
  - permisos por acción (403).
- **`CierreMesConcurrenciaTests`** (3, en el año 2000):
  - un gasto espera al cierre en curso y, al confirmarse el cierre, falla con 51123;
  - el cierre real espera al gasto en curso y luego cierra (versión 2);
  - cerrar espera a una reapertura en curso y luego falla con 51141.
- **Cambios en pruebas existentes:**
  - `SistemaTests` compara `ultimoMesCerrado` con la base y corre en la colección sin paralelismo;
  - `SeguridadBaseTests` (menú): desde la 9C ya no hay pantallas deshabilitadas, así que la prueba deshabilita CFG-05 dentro de su transacción.
- `CajaBaseTests` (limpieza): la prueba que comprueba que ninguna función pone la variable de limpieza excluye también `cfg.fn_cierre_mes_proteger`, que tiene la suya.
- **Backend: 557 en total, 556 en verde y 1 omitida** (R2 real), con concurrencia activada. La suite completa dio un solo fallo, el de esa prueba de caja; después de corregirla, se volvieron a correr las 54 pruebas de las clases afectadas, todas en verde.
- **Base limpia**, verificada con el MCP: sin filas de cierre ni de historial, y sin datos [CONCURRENCIA].
- Frontend: lint, 211 pruebas unitarias (vitest) y build en verde.

### Para la revisión

1. **Límite conocido:** el primer cierre solo toma el candado de su propio mes. Una operación en curso con fecha anterior a ese mes podría confirmarse mientras se cierra. Ocurre una sola vez (en el primer cierre) y solo con operaciones fechadas en meses pasados.
2. **V049** no estaba en el plan. Sin ella, EGR-01 mostraba como abierto un gasto de un mes anterior al primer cierre, aunque la base lo rechaza.
3. **Ayuda visual** en INV-02 y EGR-01: la fecha en un mes cerrado se marca como error del formulario y no se envía.
4. **Sin probar en el navegador.**

**Siguiente:** Fase 10 (puesta en producción), cuando el usuario dé el OK.

---

## Fase 9D · Ajustes de pantallas (2026-12-12)

Pedida por el usuario antes de la Fase 10: filtro de estado, desactivar pacientes (cambio a la especificación, §4.4) y menú lateral.

### Decisiones del usuario

1. "Nueva atención" queda deshabilitada con aviso para un paciente inactivo, y la base la rechaza.
2. Los datos de un paciente inactivo se pueden corregir.
3. Motivo obligatorio al desactivar y al reactivar.
4. Solo impiden desactivar las citas PROGRAMADA con fecha y hora posteriores a ahora (hora de Honduras).

Reemplaza la decisión F4A-5 ("los pacientes no se desactivan").

### Base de datos

- **V050** (`04d1c681…`, commit `1ab6c58`): estado del paciente, búsqueda con estado, cambio de estado y los 4 triggers que rechazan citas, atenciones, documentos y consumos de un paciente inactivo. Aplicada con `aplicar_migracion` y verificada con el MCP. Detalle en `database.md`.
- Códigos nuevos: 51322 a 51325.

### Backend (`bf50cec`)

- `PUT /api/pac/pacientes/{id}/estado` (`{activo, motivo}`): PAC-01 · `EDITAR`.
- `GET /api/pac/pacientes?activo=` y `GET /api/seg/roles?activo=`. Los demás listados ya filtraban.
- Búsquedas para registrar (citas, facturas y consumos): solo activos. Búsquedas para consultar (expediente, reportes y el filtro de EGR-02 con `?todos=true`): también inactivos, con su estado.

### Frontend (`4a238a3`)

- `FiltroEstado` en MNT-01 a MNT-08, SEG-02, SEG-03, CFG-06 y PAC-01, con Activos por omisión. MNT-05 (impuestos) no lo lleva: sus registros no tienen estado.
- PAC-01: columna Estado y "Desactivar" / "Reactivar" con motivo.
- Expediente: aviso de paciente inactivo y "Nueva atención" deshabilitada. Etiqueta "Inactivo" en las búsquedas del expediente, de REP-06 y del filtro de EGR-02.
- Menú lateral: encabezado del grupo abierto en negrita; sus opciones con sangría sobre `--color-menu-grupo` (color-mix del primario con negro); la opción activa, más clara y con la barra del color secundario. Contraído, solo el grupo de la pantalla actual lleva el fondo.
- **Texto del grupo abierto:** con un primario de tono medio, el texto del menú bajaba hasta 3.2:1 sobre el fondo oscurecido. `tema/colores.js` calcula aparte el texto del grupo y el de la opción activa: al menos 4.5:1 con cualquier primario. Por eso, con algunos colores (por ejemplo `#2A9D8F`), el menú tiene texto negro y el grupo abierto, blanco.

### Pruebas

- **`PacientesEstadoBaseTests`** (3, se revierten): motivo y bitácora; citas a futuro; un inactivo no recibe citas, atenciones, documentos ni consumos, pero se consulta y se edita.
- **`PacientesEstadoHttpTests`** (3): el cambio de estado con su permiso, las búsquedas con y sin inactivos, y el filtro de SEG-03.
- **`PacientesEstadoConcurrenciaTests`** (2): una cita en curso contra la desactivación, en los dos sentidos.
- **Backend: 565 en total, 564 en verde y 1 omitida** (R2 real), con concurrencia activada. Base limpia, verificada con el MCP.
- Frontend: lint, 219 pruebas unitarias (vitest) y build en verde. Las del menú recorren todo el cubo de colores (5832) y comprueban que las partes del cálculo coincidan con `tema.css`.
- El menú se dibujó en Chrome con 7 colores primarios, expandido y contraído, con el componente y los estilos reales.

### Para la revisión

1. **Menú con primario negro puro:** no hay un tono más oscuro; el grupo se distingue por la guía lateral y la sangría. Aceptado por el usuario.
2. **"Facturar" e "Insumos usados"** de una atención anterior: **resuelto en la revisión del usuario (2026-12-12)**. Para un paciente inactivo salen deshabilitados con el mismo aviso que "Nueva atención" (`deshabilitadoSiInactivo`, con su prueba; frontend: lint, 220 pruebas y build en verde).
3. **Recetas (revisión del usuario, 2026-12-12):** "Nueva receta" también sale deshabilitada con el mismo aviso (en la lista y en el detalle de la atención), y **V051** (`05e542f6…`, commit `b6a4ecb`) hace que la base rechace crear recetas para un paciente inactivo (51324). Ver, reimprimir y anular recetas existentes sigue permitido. Aplicada y verificada con el MCP. Pruebas nuevas: una de base y una de concurrencia. **Backend: 567 en total, 566 en verde y 1 omitida** (R2 real), con concurrencia activada; frontend: lint, 220 pruebas y build en verde.
4. **Incapacidades y antecedentes (decisión del usuario, 2026-12-12):** para un paciente inactivo, las incapacidades y los antecedentes **nuevos** se bloquean, con el mismo aviso en la pantalla ("Incapacidad" en el detalle de la atención y "Nuevo antecedente" en CLI-01) y rechazo en la base (51324): **V052** (`90d80d67…`, commit `9a9814e`), aplicada y verificada con el MCP. Las notas aclaratorias y las constancias comunes se siguen permitiendo, igual que editar un antecedente o marcarlo como no vigente. Una prueba nueva de base. **Backend: 568 en total, 567 en verde y 1 omitida** (R2 real), con concurrencia activada; frontend: lint, 220 pruebas y build en verde.
5. **Las pantallas no se probaron en el navegador** (filtros, desactivar y reactivar, avisos): solo el menú, fuera de la aplicación.

**Siguiente:** Fase 10 (puesta en producción), cuando el usuario dé el OK.

## Manual de uso (2026-12-12)

Pedido del usuario antes de la Fase 10. Sin cambios en la base, la API ni el frontend.

- **Fuente:** `docs/manual/00-indice.md` a `14-glosario.md`, un archivo por módulo. Cubre las 47 pantallas.
- **Entrega:** `docs/manual/Manual_Consultorio.docx`. Se regenera con **`npm run manual`** (`scripts/manual/generar.mjs`, con `docx` y `marked` como dependencias locales de desarrollo). El `.docx` no se edita a mano: se cambia el Markdown y se vuelve a generar.
- Si el equipo tiene Word, el script lo usa para poner los números de página del índice. Si no, Word pide actualizar los campos al abrir el documento.
- Las imágenes están pendientes: cada lugar lleva su marca `[Captura: …]`.
- El anexo "Permisos sugeridos por puesto" (capítulo 12) es una **sugerencia para que el administrador la revise**. No se cambió ningún permiso en la base.
- Si cambia una pantalla, una regla o un mensaje, hay que actualizar su capítulo.

---

## Fase 10B · Preparación técnica (2026-12-12)

El usuario aprobó la división en partes A a E (`plan.md`). La parte A (planes, repos privados y respaldos) la hace el usuario. No se borró ningún dato.

### Decisiones del usuario

1. Los 6 artículos que corrigió `annyg` (DICLO75, DEXA4, GASA, VENDA4, JER3 y GUANTE) se conservan.
2. `dvelasquez`: es de prueba; se desactiva (hecho el 2026-12-12).
3. El médico 106 se borra en el reseteo.
4. Se conserva el costo promedio de los artículos.
5. Base de pruebas: `consultorio_pruebas` en la misma instancia de Render, cuando la base esté en plan de pago. Hasta entonces no se corren pruebas con base.
6. La bitácora queda con una sola entrada, la del reseteo.

### Correcciones a la lista de verificación

- Los **signos vitales** (`cli.signo_vital`, 9 filas) son un catálogo del sistema: **no** se borran.
- El rol **Médico tiene 10 permisos, no 118**: se contaron las filas sin mirar `permitido`. Los 10 son de configuración y bitácora; no tiene ninguno clínico.

### Base de datos (`1064462`)

- **V053** (`717be740…`): las excepciones de limpieza de V047 y V048 exigen `cfg.fn_es_base_de_pruebas()`; `seg.fn_login_registrar_exito` con sucursal ya no llama a la firma obsoleta.
- **V054** (`57af9ec0…`): rol `consultorio_api`, sin ingreso ni contraseña.
- Aplicadas con `aplicar_migracion` y verificadas en el catálogo: versión 54, `fn_es_base_de_pruebas()` falso en `clinica_kw1m`, y los 83 permisos de escritura del rol coinciden exactamente con lo que escriben las funciones (0 de más, 0 de menos).

### Backend

- **IP real del cliente** (`IpCliente`): toda la bitácora de Render tenía IP internas (10.x), así que el límite de ingresos se compartía entre clientes. Ahora la toma de `CF-Connecting-IP`, solo si está configurado `Proxy:EncabezadoIp` (lo pone el Dockerfile). `X-Forwarded-For` no sirve: su primer valor lo puede mandar el cliente.
- **CORS:** `localhost` solo en `appsettings.Development.json`.
- **Conexión:** sin Kerberos (quita el aviso de `libgssapi`) y pool de 20 (`BaseDatos:MaximoConexiones`) cuando viene de `DATABASE_URL`.
- **`render.yaml`:** sin `plan` (Render conserva el del Dashboard) y con `healthCheckPath: /health`.
- **Candado de las pruebas** (`CandadoPruebas`): solo `ConnectionStrings:Pruebas`, y solo una base terminada en `_pruebas`. La API de las pruebas ya no puede tomar la conexión real de `conexion.local.json`.
- Las pruebas dejan de usar las firmas obsoletas.

### MCP

- `mcp/destino.mjs` y servidor `postgres-pruebas` en los dos repos. Hay que recargar VS Code. Hasta que exista la base, sus herramientas responden que falta `DATABASE_URL_PRUEBAS`.

### Frontend

- Menú lateral con los nombres completos (`d03c1d5`) y `postgres-pruebas` en `.mcp.json`.

### Pruebas

- **Backend: 596 en total, 132 en verde, 0 fallos y 464 omitidas** (todas las que usan la base o R2 real). **Quedan sin ejecutar** `RolApiBaseTests` y las pruebas de V053 hasta que exista `consultorio_pruebas`.
- MCP: 14 de 14. Frontend: lint, 220 de 220 y build en verde.

### Para la revisión

1. **Riesgo de la misma instancia:** en la 8A una corrida completa hizo que el servidor entrara en recuperación. Si se repite con la clínica operando, también se corta producción. Mitigación: 4 en paralelo, rol con tope de conexiones y correrlas fuera de horario.
2. **Sin probar en Render:** que `CF-Connecting-IP` llegue a la API y que desaparezca el aviso de `libgssapi`. Las comprobaciones están en `produccion.md` §5.
3. **El ingreso con V053** no se ha probado con un usuario real: basta entrar una vez a la aplicación.
4. **PostgreSQL registra los parámetros** de las consultas de más de 2 s; solo lo puede cambiar soporte de Render (`produccion.md` §6).

### Después de publicar (2026-12-12)

- La parte B está publicada. Comprobado en Render: `/health` responde 200 y CORS acepta el sitio y ya no `localhost`.
- **V055** (`60e68f69…`, commit `8ca648d`): quita las 12 firmas obsoletas, sin `CASCADE` y con autorización. Aplicada y verificada: versión 55 y una sola firma en cada una de las 11 funciones, con `EXECUTE` para `consultorio_api`.
- **Funciones probadas con el MCP en un bloque revertido** (no quedó ningún dato): registro del ingreso con su bitácora y su IP, sesión, cita, atención, adjunto, historial, CAI (crear, corregir y listar), tipos de documento y dashboard.
- **Carpetas `backend/obj` y `obj` borradas** por ruta exacta, con autorización. Solo tenían artefactos de compilación.
- Pruebas: backend compila sin advertencias, 132 en verde, 0 fallos y 464 omitidas (sin base de pruebas); MCP 14 de 14.
- **Sigue sin comprobarse el ingreso real en Render:** la bitácora no tiene ningún `LOGIN` posterior a V053 (el último es de las 14:33, desde `::1`). Hay que cerrar sesión y volver a entrar; ahí se ve también si la IP ya es la pública.
- **`dvelasquez` desactivado** (es de prueba, decisión del usuario) con `seg.fn_usuario_cambiar_estado`, por el MCP. En la bitácora queda SEG-02 `DESACTIVAR` sin autor, porque no se hizo desde la aplicación.

---

## Mejora del dashboard · 2026-12-12 · Indicadores y gráficas (DSH-01 e Inicio)

Pedida por el usuario antes de seguir con la Fase 10. Las reglas quedaron en `especificacion.md` §4.9.

### Base de datos

- **V056** (`0f9d0fd8…`, commit `a0cad86`), aplicada directamente en `clinica_kw1m` con autorización del usuario, porque `consultorio_pruebas` aún no existe. La consulta de REP-03 pasa a ser por día (`rep.fn_utilidad_dias`); `rep.fn_utilidad_filas` la suma por mes. Detalle en `database.md`.
- **Comprobado con el MCP:**
  - **Antes y después, con los datos reales:** REP-03 (cada sucursal y todas) y la foto de los 36 meses de 2024 a 2026 dan exactamente lo mismo.
  - **Ensayo revertido** con 400 documentos y 300 egresos: versión vieja contra nueva, 27 comparaciones sin diferencias; 195 puntos de las series contra REP-01 y REP-03 sin diferencias. Los documentos del ensayo eran recibos: no hay un CAI con que crear facturas.
  - **Corte por hora**, también revertido: ayer después de la hora no cuenta; los gastos de ayer van completos.
  - Aún no hay ningún mes cerrado, así que no había fotos guardadas que comparar: se comparó la función que las genera.

### Backend y frontend

- `api/dsh/opciones`, `indicadores` y `graficas/{pacientes, ingresos, utilidad}`, cada uno con su permiso. El bloque de ingresos se quitó de `GET api/dsh`.
- `Tablero` (en Inicio y DSH-01) = `Panel` (indicadores y gráficas) + `Bloques`. **Recharts 3.11.3** como dependencia local, en su propio chunk (127 kB comprimido), que solo se descarga al ver las gráficas.
- Colores nuevos en `tema.css`: `--color-grafica-principal` (el primario del consultorio), `--color-grafica-gastos` y `--color-grafica-linea`, elegidos para distinguirse también con daltonismo.
- Revisado con capturas y una API simulada en 1200, 1366 y 2560 px.

### Pruebas

- **Backend: 609 en total, 136 en verde, 0 fallos y 473 omitidas** (sin base de pruebas). **`DashboardGraficasBaseTests` y la prueba HTTP nueva quedan sin ejecutar** hasta que exista `consultorio_pruebas`.
- Frontend: lint, 228 de 228 y build en verde.

### Para la revisión

1. **Utilidad de hoy:** mezcla los ingresos hasta la hora con los gastos de ayer completo. La nota lo dice en la tarjeta.
2. **Orden de publicación:** primero el backend. La base ya está lista y la versión publicada sigue funcionando con ella.
3. Falta verlo con un usuario real en Render.

---

## Fase 10, parte C · 2026-12-12 · Preparación del ensayo (sin aplicar)

- **Sin cambios en permisos, datos ni Render.** Solo lectura con el MCP y documentación: `ensayo.md` (matriz y guion) y `produccion.md` §1 (rotación).
- **Orden de la rotación corregido:** primero la API pasa a `consultorio_api` y después se rota la credencial principal. La actual administra ese rol; con la nueva hay que comprobarlo antes de borrar la anterior.
- **`/health` no consulta la base ni R2:** una variable mal escrita pasa la comprobación de Render. Cada credencial se prueba antes de ponerla.
- **En el recorrido solo se usan artículos que el reseteo borra** (ACET500, IBU400, VITC): una compra de prueba cambiaría el costo promedio de los que se conservan.
- **Cierre de mes:** hoy no hay ningún mes que se pueda cerrar; el guion registra un gasto de prueba en noviembre para poder cerrarlo y reabrirlo.

### Permisos y `/health` (2026-12-12, con el OK del usuario)

- **Decisiones del usuario:** hoy no hay recepción (en el futuro habrá y cobrará); `annyg` es la única usuaria y hace todo; el usuario administra; `dvelasquez` sigue desactivado; guion y orden de la rotación aprobados. El establecimiento SAR real lo dará cuando tenga el CAI, antes de la parte E.
- **Matriz aplicada** con el MCP en una transacción, con `seg.fn_rol_crear`, `fn_permisos_guardar` y `fn_usuario_editar`: rol nuevo **Médico responsable** (74 permisos, asignado a `annyg`, que deja de ser Administrador), Médico 27, Recepción 17 y Cajero 12. Verificada; tabla en `ensayo.md` §1. Son datos, no una migración.
- **`/health`** (`Infrastructure/Salud.cs`) responde 503 hasta que la base y R2 contestan bien una vez. Después no vuelve a consultarlos, para que una falla pasajera de R2 no saque de servicio al sistema. Comprobado en local con la base y el R2 reales: 200.
- **Pruebas:** 620 en total, 147 en verde, 0 fallos y 473 omitidas (sin base de pruebas).

### Cambio posterior (2026-12-12, decisión del usuario)

- **`annyg` vuelve a ser Administrador** y queda ligada a la médico Anny Nuñez (2896, colegiación 8335), con `seg.fn_usuario_editar` y `seg.fn_usuario_medico_ligar` por el MCP. Sus atenciones quedan siempre a su nombre y puede emitir constancias e incapacidades.
- `admin` se conserva como segundo administrador. **Médico responsable** queda sin usuarios, por si se necesita.
- Guion ajustado: `annyg` hace casi todo; lo que un puesto no puede se prueba con un solo usuario temporal (`ensayo`), sin médico ligado.

### Pendiente

1. Publicar lo pendiente (incluye el `/health` nuevo) **antes** de la rotación.
2. Firma y sello de los médicos, y establecimiento SAR real de PRI.
