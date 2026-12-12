# Plan de construcción por fases

> Plan derivado de `docs/especificacion.md` (fuente de verdad de *qué* hace el
> sistema). Este documento dice *en qué orden* y *con qué piezas* se construye.
> Los nombres de tablas, funciones y endpoints son **propuestas**: se
> confirman al inicio de cada fase y su forma real queda en `docs/database.md`.
>
> Creado en la Fase 0 (2026-12-06).

## 0. Situación de partida (revisión de la Fase 0)

### Backend (`consultorio-api`, rama `dav_cambios`)

| Elemento | Estado encontrado |
|---|---|
| Solución | `backend/Consultorio.sln` con un solo proyecto `Consultorio.Api` (`net10.0`). SDK instalado: 10.0.401 |
| Paquetes | `Dapper` 2.1.100, `Npgsql` 10.0.4, `BCrypt.Net-Next` 4.2.0, `Microsoft.IdentityModel.JsonWebTokens` 8.25.0 |
| Código | Login (`AuthController`, `AuthService`, `TokenService`, `UsuarioRepository`, `BitacoraRepository`), `ApiResponse`, `ErrorHandlingMiddleware`, `ReglaNegocioException`, `SqlExecutor`, carga de `.env` local |
| Pruebas | **No hay proyecto de pruebas** |
| Scripts de base | `database/` (sin versionado): `migrations/001_seg_tablas.sql`, 4 funciones `seg.usp_*`, 2 seeds; aplicados con `npm run db:aplicar` (`database/aplicar.mjs`, Node + `pg`), que reejecuta todo cada vez y **no lleva tabla de control** |
| Convenciones del código existente | Adaptado de SQL Server: identificadores PascalCase sin comillas (PostgreSQL los guarda en minúsculas: `seg.usuario.contrasenahash`), prefijo `usp_`, `cfg.fn_Ahora`. **No cumplen** la convención `snake_case` ni `V001__*.sql` |
| Render | `render.yaml` (Blueprint): Web Service Docker `consultorio-api`, región Virginia, **plan `free`**, `autoDeploy`, filtro `backend/**`; variables `DATABASE_URL` (secreta) y `Jwt__Clave` (generada). `backend/Dockerfile` multi-etapa (sdk:10.0 → aspnet:10.0), usuario sin privilegios, puerto `PORT`, `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` |
| Configuración | `appsettings.json` sin secretos (JWT 8 h, 5 intentos / 15 min, CORS `localhost:5173` y `consultorio-pb5j.onrender.com`). No hay health check |
| MCP | `.mcp.json` (versionado, sin credenciales) → `mcp/postgres.mjs` → `@modelcontextprotocol/server-postgres`, que lee `DATABASE_URL` del `.env`. **El MCP es de solo lectura** (cada consulta corre en una transacción `READ ONLY`) |
| Git | `.env`, `.claude/settings.local.json` ignorados. `test.txt` vacío versionado. `CLAUDE.md` modificado y `docs/especificacion.md` sin commit |

### Frontend (`consultorio`, rama `dav_cambios`)

| Elemento | Estado encontrado |
|---|---|
| Stack | React 19.3, Vite 8.4, `@vitejs/plugin-react` 6.3. Sin `node_modules` instalados |
| Código | `src/App.jsx` con un login de prueba ("Hola Mundo") que guarda el token en `localStorage`; sin React Router, sin carpetas por módulo, sin `services/` |
| Calidad | **No hay ESLint** (`npm run lint` no existe) ni pruebas |
| Variables | `VITE_API_URL` en `.env.development` y `.env.production` (versionados; solo URL pública) |
| Render | No hay configuración versionada del Static Site (rewrite SPA, build command) |
| Git | `.gitignore` tiene `.env ` con un espacio al final (no ignora `.env`). `test.txt` vacío versionado |

### Base de datos (`clinica_kw1m`, consultada por MCP en solo lectura)

| Elemento | Estado encontrado |
|---|---|
| Servidor | PostgreSQL 18.7 (Debian), UTF8, collation `en_US.UTF8`, zona del servidor `UTC`, 8 MB |
| Usuario de conexión | Dueño de la base, no superusuario; puede crear esquemas, bases y roles |
| Esquemas | `public` (vacío), `cfg`, `seg` |
| Objetos | `seg.rol` (4 filas), `seg.usuario` (1 fila: admin), `seg.bitacora` (13 filas de pruebas de login); funciones `cfg.fn_ahora()`, `seg.usp_bitacora_registrar`, `seg.usp_usuario_obtenerparalogin`, `seg.usp_usuario_registraracceso`, `seg.usp_usuario_registrarintentofallido` |
| Control de migraciones | **No existe** |
| Extensiones | Solo `plpgsql`. Disponibles y *trusted* (instalables por el dueño): `unaccent`, `pg_trgm`, `citext` |

## 1. Principios comunes a todas las fases

- **Antes de escribir código** se muestra en pocas líneas qué se construye y se preguntan las ambigüedades (especificación 12.1).
- **Base primero, siempre con el MCP** (regla fija de `CLAUDE.md`): migración `db/migrations/V0NN__*.sql` → commit → aplicar con el MCP → registrar en `public.schema_migrations` con el MCP → verificar con el MCP que los objetos existen → actualizar `docs/database.md`. No hay migrador.
- **Backend:** controller delgado → service → repository (Dapper). `[Permiso("PANTALLA","ACCION")]` en cada endpoint. Bitácora en acciones sensibles.
- **Frontend:** carpeta por módulo, chunk con `React.lazy`, ruta `/<módulo>/<código>`, llamadas solo desde `services/*.js`.
- **Listados con tope** `{ items, totalFilas, limite, truncado }` desde el primer listado (Fase 2), no en una fase aparte.
- **Cada regla de negocio tiene su prueba.** Las reglas transaccionales (correlativos, inventario, caja, cierre) llevan pruebas de concurrencia.
- **Fechas con datos:** toda operación que inserta, edita o anula algo fechado llama, dentro de su transacción, a la verificación de período abierto (`cfg.fn_periodo_verificar_abierto`, creada en la Fase 3; ver §3 y `docs/database.md`).
- **Cierre de fase:** `dotnet test`, `npm run lint`, `npm run build` en verde; `docs/progreso.md` y `docs/database.md` al día; commits por repo en `dav_cambios`; sin push; detenerse.

### Dependencias entre fases que conviene tener presentes

| Pieza | Se crea en | Se completa en |
|---|---|---|
| `cfg.fn_ahora()`, `TimeProvider`, `GET /api/sistema/fecha` | 1 | 9 (agrega "último mes cerrado") |
| Contrato de listados con tope | 2 (primer listado) | 7 (revisión de todos los listados) |
| `cfg.cierre_mes` + verificación de período abierto | 3 | 9 (pantalla CFG-05, cerrar y reabrir) |
| CLI-02 botones "Facturar" / "Insumos usados" | 4 (ocultos) | 6 y 7 |
| CLI-05 historial | 4 (clínico) | 6 (facturas, pagos), 7 (insumos), 9 (notas, constancias) |
| FAC-04 anulación | 6 (inventario y egresos) | 9 (devolución de efectivo en caja) |
| Documentos sin caja (`CAJA_OBLIGATORIA = NO`) | 6 | 9 (sesión de caja y cuadre) |
| Sucursal de la sesión (`cfg.sucursal`, `fn_sucursal_verificar_activa`) | 4C | 5 a 9 (cada operación por sucursal) |
| CFG-06: no desactivar con caja abierta | 4C (regla anotada) | 9 (cuando exista la caja) |

---

## Fase 1 · Base del proyecto, migraciones, hora de Honduras, errores, login (SEG-01) y JWT

**Objetivo:** esqueleto definitivo de ambos repos y de la base, con un login de punta a punta.

### Base de datos
- `V001__control_y_esquemas.sql`: `public.schema_migrations`; esquemas `seg cfg cat pac cli inv fac egr rep`; extensiones `unaccent` y `pg_trgm`; `cfg.fn_ahora()`; helper de errores `cfg.fn_error(codigo, mensaje, tipo)` (ver `docs/database.md` §6).
- `V002__seg_login.sql`: `seg.rol`, `seg.usuario`, `seg.bitacora` en `snake_case`; funciones `seg.fn_login_obtener_usuario`, `seg.fn_login_registrar_exito`, `seg.fn_login_registrar_fallo` (contador, bloqueo de 15 min), `seg.fn_bitacora_registrar`.
- `V003__cfg_consultorio_minimo.sql`: `cfg.consultorio` (nombre, logo de login, `color_primario` y `color_secundario` con sus valores predeterminados `#1F5F8B` y `#2A9D8F`, validados `#RRGGBB`; el resto de campos llega en la Fase 3) para que SEG-01 muestre nombre, logo y colores.
- Seeds: roles iniciales (Administrador de sistema, Médico, Recepción, Cajero); administrador inicial con contraseña temporal entregada solo en la conversación (nunca en Git) y `debe_cambiar_contrasena = true` (D6).
- **Antes de `V001`:** script `db/scripts/001__limpieza_objetos_previos.sql` con `DROP` de `seg.rol`, `seg.usuario`, `seg.bitacora`, `cfg.fn_ahora()` y las funciones `seg.usp_*` (D1, autorizado). Se ejecuta con el MCP solo después de un OK explícito en la sesión de la Fase 1.
- Todo se aplica, registra y verifica con el MCP.

### Backend
- Estructura `backend/Consultorio.Api` + `backend/Consultorio.Tests` (xUnit v3 + `WebApplicationFactory`).
- Conexión: en Render, de las variables del servicio; en local, de `conexion.local.json` (raíz del backend, ignorado por Git), solo para la API y las pruebas. Se retira `EnvLocal` (que hoy carga `.env`).
- Pruebas que tocan la base: siempre con rollback. Si no existe `conexion.local.json`, se omiten y las demás corren.
- Pruebas de concurrencia (dos o más conexiones): crean y confirman sus propios datos con una marca única y los borran en un `finally`; lo confirmado no pasa por funciones que escriben bitácora. Solo corren con `CONSULTORIO_PRUEBAS_CONCURRENCIA=1` (variable o `pruebas.local.runsettings`, ignorado por Git). Detalle en `CLAUDE.md`.
- Middleware de errores: traduce SQLSTATE `510xx–518xx` a la respuesta uniforme; 409 para confirmaciones, 423 para bloqueo; genérico para todo lo demás (sin detalles de la base). Log sin datos clínicos.
- `TimeProvider` con zona IANA `America/Tegucigalpa`.
- JWT con `VersionSesion`; en cada petición se verifica usuario y rol activos y la versión de sesión.
- Límite de peticiones por IP en el login (`RateLimiter` de ASP.NET).
- `ForwardedHeaders`, CORS desde configuración, `GET /health` (health check de Render).
- Endpoints: `POST /api/auth/login`, `GET /api/auth/yo`, `GET /api/sistema/fecha` (hoy de Honduras; último mes cerrado = `null` hasta la Fase 9), `GET /api/sistema/consultorio-publico` (nombre, logo y colores para la pantalla de login, sin token).

### Frontend
- **Colores por variables CSS:** todos los colores salen de variables (`--color-primario`, `--color-secundario`, `--color-texto-primario`, `--color-texto-secundario` y las neutras). Ningún componente usa colores fijos. Al cargar, antes de mostrar el login, el frontend pide `consultorio-publico`, aplica los colores y calcula el texto (blanco o negro, el de mayor contraste). La pantalla para editarlos llega en la Fase 3 con CFG-01.
- ESLint (config plana), React Router, estructura por módulos (`seg cfg mnt pac cli inv fac egr rep dsh`), cliente `api()` en `services/api.js` (token, manejo de 401/409/423), layout con menú lateral (vacío salvo lo del rol hasta la Fase 2).
- SEG-01 Login: nombre y logo desde la base, mensaje genérico, aviso de cuenta bloqueada.
- Sesión en `sessionStorage` (se copia a las pestañas de impresión).
- Configuración del Static Site: rewrite `/* → /index.html`.
- Corregir `.gitignore` y retirar `test.txt` en ambos repos.

### Reglas cubiertas y pruebas
| Regla | Prueba |
|---|---|
| Mensaje genérico ante usuario o contraseña incorrectos | HTTP: usuario inexistente y contraseña errónea devuelven el mismo mensaje y código |
| 5 intentos fallidos bloquean 15 min (423); login exitoso reinicia el contador | Integración: 5 fallos → 423; tras el bloqueo vuelve a entrar; éxito pone el contador en 0 |
| Contraseñas con BCrypt | Unitaria del hasher |
| Token con `VersionSesion`; usuario y rol activos en cada petición | HTTP: token con versión vieja → 401; usuario o rol desactivado → 401 |
| Debe cambiar contraseña en el primer ingreso | HTTP: el login informa `debeCambiarContrasena` (la pantalla SEG-05 llega en la Fase 2) |
| Colores del consultorio: valores predeterminados en la base y públicos para el login | Integración: `cfg.consultorio` rechaza un color que no sea `#RRGGBB`; HTTP: `consultorio-publico` sin token devuelve nombre y colores. Frontend: unitaria del cálculo del texto (blanco sobre oscuro, negro sobre claro) |
| Hora de Honduras única | Integración: `cfg.fn_ahora()` = hora UTC − 6; `GET /api/sistema/fecha` coincide con la base |
| Errores de negocio traducidos sin exponer la base | Unitaria del middleware: SQLSTATE 51xxx → mensaje; otro error → mensaje genérico, sin `PostgresException` en la respuesta |
| Migraciones registradas una sola vez | Verificación con el MCP: cada `V0NN` aplicada tiene su fila en `schema_migrations` con el checksum del archivo en Git, y sus objetos existen en el catálogo |

---

## Fase 2 · Seguridad (SEG-02 a SEG-06), permisos y menú dinámico

### Base de datos
- `seg.pantalla` (código, módulo, nombre, ruta, orden) y `seg.pantalla_accion` (acciones aplicables por pantalla: `VER CREAR EDITAR ANULAR IMPRIMIR`, y `RECIBO`, `SIN_STOCK` en FAC-01). Seed con **todas** las pantallas de la especificación.
- `seg.rol_permiso` (rol × pantalla × acción).
- Funciones: usuarios (crear, editar, activar/desactivar con las reglas de último administrador y de autodesactivación, resetear contraseña temporal, ligar a médico — la FK a `cat.medico` se agrega en la Fase 3), roles (activar/desactivar sin usuarios activos), permisos (guardar matriz), cambio de contraseña (incrementa `version_sesion`).
- Bitácora: índice para la consulta paginada por fecha, usuario, pantalla y acción.

### Backend
- Atributo `[Permiso]` + filtro de autorización; caché de permisos de 5 minutos; `ANULAR` siempre sin caché.
- Contrato y helper de listados con tope (`ListadoConTope<T>`), con su primera aplicación en SEG-02.
- Endpoints: `/api/seg/usuarios`, `/api/seg/roles`, `/api/seg/permisos`, `/api/seg/menu`, `POST /api/auth/cambiar-contrasena` (devuelve token nuevo), `/api/seg/bitacora` (paginada).

### Frontend
- Menú dinámico desde `/api/seg/menu`; rutas protegidas por permiso.
- SEG-02 Usuarios, SEG-03 Roles, SEG-04 Permisos (matriz solo con acciones aplicables), SEG-05 Cambio de contraseña (forzado en primer ingreso y tras reseteo), SEG-06 Bitácora (paginada, con detalle antes/después).

### Reglas cubiertas y pruebas
| Regla | Prueba |
|---|---|
| Política de contraseña (8+, mayúscula, minúscula, número, distinta de la actual) | Unitaria + HTTP |
| Cambio de contraseña devuelve token nuevo y cierra las demás sesiones | HTTP: token anterior → 401 |
| Contraseña temporal fuerza cambio | HTTP |
| No desactivar al último administrador, ni a sí mismo, ni un rol con usuarios activos | Integración (rollback) por cada caso |
| Permisos validados en cada endpoint | Prueba que recorre todos los endpoints y verifica que tienen `[Permiso]` (o `[AllowAnonymous]` explícito) |
| Caché de 5 min; `ANULAR` sin caché | Unitaria con `TimeProvider` falso |
| Menú solo con pantallas permitidas | HTTP por rol |
| Bitácora de acciones sensibles con IP y antes/después | Integración |

---

## Fase 3 · Configuración (CFG-01 a CFG-04) y mantenimientos (MNT-01 a MNT-08)

### Base de datos
- `cfg.consultorio` completo (logos de login y factura en `bytea`, PNG/JPEG ≤ 512 KB; los colores ya existen desde la Fase 1), `cfg.cai`, `cfg.tipo_documento` (factura SAR y recibo interno, prefijo y correlativo), `cfg.tipo_documento_cambio` (historial de cambios del correlativo para REP-05), `cfg.parametro` (`FACTURAR_SIN_STOCK`, alertas del CAI, `MOSTRAR_LOGO_FACTURA`, `AGENDA_HORA_INICIO`, `AGENDA_HORA_FIN`, `CITA_DURACION_MINUTOS`, `RECIBO_CALCULA_ISV`, `CAJA_OBLIGATORIA`).
- `cfg.cierre_mes` (estructura) y `cfg.fn_periodo_verificar_abierto(fecha)` con su bloqueo compartido, para que desde la Fase 4 todas las operaciones fechadas lo usen. La pantalla CFG-05 llega en la Fase 9.
- `cat.medico` (firma y sello en `bytea`), `cat.servicio`, `cat.articulo`, `cat.categoria_articulo`, `cat.impuesto` (seed: Exento, ISV 15 %, ISV 18 %), `cat.forma_pago` (con `es_efectivo`), `cat.categoria_gasto` (con `es_sistema`; seed: compras de insumos, consumo de insumos), `cat.proveedor`.
- FK `seg.usuario.medico_id → cat.medico`.

### Backend
- Endpoints `/api/cfg/consultorio`, `/api/cfg/cai`, `/api/cfg/tipos-documento`, `/api/cfg/parametros`, `/api/cat/<catálogo>` con listados con tope.
- Validación de imágenes (tipo real por firma de bytes, no por extensión).

### Frontend
- CFG-01 a CFG-04, MNT-01 a MNT-08.
- CFG-01 incluye los colores empresariales: selector de color, campo `#RRGGBB`, vista previa (menú, botón, encabezado) con el texto calculado, botón "Restaurar colores predeterminados". Se aplican al recargar la página.

### Reglas cubiertas y pruebas
| Regla | Prueba |
|---|---|
| Formato SAR `000-001-01-00000001`; recibo `RI-000001` independiente del rango SAR | Unitaria de formato + integración |
| CAI nuevo inactiva al anterior; rangos no se cruzan; solo se corrige el CAI activo sin facturas | Integración |
| El correlativo del recibo solo sube y cada cambio queda en bitácora | Integración |
| Imágenes PNG/JPEG ≤ 512 KB | HTTP |
| Colores en `#RRGGBB`; restaurar vuelve a `#1F5F8B` / `#2A9D8F`; el cambio queda en bitácora; requiere CFG-01 · `EDITAR` | HTTP + integración |
| Servicios nunca controlan inventario | Integración |
| Artículo: costo y control de inventario editables solo sin movimientos; existencia nunca se edita aquí | Integración (con movimientos simulados en la Fase 5) |
| Categoría de artículo no se desactiva con artículos activos | Integración |
| Impuestos no se crean; nombre y porcentaje se editan con bitácora y afectan solo documentos nuevos | Integración (el efecto en documentos se prueba en la Fase 6) |
| Al menos una forma de pago activa; "Efectivo" marcada | Integración |
| Categorías de sistema no usables en gastos manuales | Integración (efecto en la Fase 7) |
| No se activa servicio o artículo con impuesto o categoría inactivos | Integración |
| Desactivar usa `EDITAR` | HTTP |
| Verificación de período abierto | Integración: período abierto pasa; período cerrado (fila insertada en rollback) rechaza con su código |

---

## Fase 4 · Pacientes, agenda y expediente (PAC-01, PAC-02, CLI-01 a CLI-05, IMP-01 a IMP-03)

### Base de datos
- `pac.paciente` (tipo y número de identificación únicos por tipo, RTN opcional; columna o índice para búsqueda sin tildes con `unaccent` + `pg_trgm`), `pac.cita` (programada, atendida, cancelada con motivo).
- `cli.antecedente` (alergias, crónicas, cirugías, medicamentos), `cli.atencion` (motivo, signos vitales, examen, diagnóstico texto libre, tratamiento), `cli.receta` + `cli.receta_linea` (número por secuencia; anulación con motivo), `cli.adjunto` (metadatos, clave de almacenamiento, estado).
- Funciones de agenda que validan cruces (mismo médico, mismo paciente) y horario.

### Backend
- Endpoints `/api/pac/pacientes`, `/api/pac/citas`, `/api/cli/...`.
- Servicio de almacenamiento de adjuntos detrás de una interfaz (`IAlmacenArchivos`) según la decisión D3; descarga solo con permiso, nunca por URL pública.
- Impresiones: endpoints de datos para IMP-01, IMP-02, IMP-03, con registro en bitácora y sin montos.

### Frontend
- PAC-01, PAC-02 (día/semana, por médico), CLI-01 a CLI-05 (alergias visibles al abrir el expediente), impresiones IMP-01 a IMP-03 en otra pestaña (carta o media carta, `@page`), con el encabezado en los colores del consultorio.

### Reglas cubiertas y pruebas
| Regla | Prueba |
|---|---|
| Identidad/pasaporte únicos por tipo | Integración |
| Búsqueda rápida sin tildes | Integración ("Jose" encuentra "José") |
| Cita sin cruces de médico ni de paciente y dentro del horario | Integración + concurrencia (dos citas simultáneas en el mismo horario: solo una se guarda) |
| Cancelación con motivo | HTTP |
| Atención editable solo el mismo día; médico fijo si el usuario está ligado | Integración con `TimeProvider`/fecha controlada |
| Receta no se edita; se anula con motivo | Integración |
| Adjuntos PDF/JPG/PNG ≤ 10 MB; anulación con motivo conserva el archivo | HTTP |
| Impresiones clínicas en bitácora y sin montos | HTTP |

### Hecho en la Fase 4A y requisitos para la 4B
- **Hecho (4A):** PAC-01 y PAC-02 (V017 a V020): `pac.paciente`, `pac.cita` con restricciones de exclusión, parámetro `AGENDA_DIAS`. Detalle en `docs/database.md` y `docs/progreso.md`.
- **Una atención no requiere cita** (F4A-10): CLI-02 atiende pacientes sin cita.
- Cuando la atención se crea desde una cita programada, la marca `ATENDIDA` en la misma transacción. Hoy eso lo hace `pac.fn_cita_atender` a mano (F4A-8); la 4B la reutiliza o la reemplaza.
- **Hecho (4B):** CLI-01 a CLI-05 e IMP-01 a IMP-03 (V021 a V025). `cli.fn_atencion_crear` reutiliza `pac.fn_cita_bloquear_programada` y `pac.fn_cita_atender` en su transacción. Decisiones F4B-1 a F4B-12 en `docs/progreso.md`.

---

## Fase 4C · Varias sucursales (CFG-06), operando con una

Diseño aprobado el 2026-12-07 (especificación §4.10). Mientras haya una sola sucursal activa, la interfaz no muestra nada nuevo; solo CFG-06 para quien tenga su permiso.

### Base de datos
- **V028 · Sucursales y sesión:**
  - `cfg.sucursal`: `codigo` corto único en mayúsculas, `nombre` único (con `cfg.fn_texto_clave`), `direccion`, `telefono`, `establecimiento char(3)` único, `activo`, auditoría. Seed "Principal", `PRI`, con el establecimiento del CAI activo o `000` si no hay.
  - Funciones de listar, crear, editar y cambiar estado: no se desactiva la última activa; el establecimiento no cambia con CAI registrados. La regla "no con una caja abierta" se completa en la Fase 9, cuando exista la caja.
  - `cfg.fn_sucursal_verificar_activa(p_sucursal_id)`: `FOR SHARE` de la sucursal y error si está inactiva. Es el nivel 2 del orden de bloqueos (cierre de mes → **sucursal** → sesión de caja → …), y la toman las operaciones por sucursal.
  - `seg.usuario_sucursal (usuario_id, sucursal_id, activo)`, con los usuarios actuales en Principal; `seg.usuario.sucursal_ultima_id`. El rol de sistema tiene todas de forma implícita.
  - `seg.bitacora.sucursal_id`: columna nueva; las filas existentes no se tocan. `seg.fn_bitacora_registrar` la toma de `current_setting('consultorio.sucursal_id', true)`, que la API fija en cada transacción.
  - `seg.fn_sesion_obtener` valida la sucursal del token: asignada y activa.
  - Pantalla CFG-06 con `VER`, `CREAR` y `EDITAR`.
- **V029 · CAI por sucursal:** `cfg.cai.sucursal_id` (los actuales pasan a Principal). Un CAI activo por (sucursal, tipo) y el establecimiento del CAI igual al de la sucursal. Crear, corregir y listar trabajan en la sucursal activa; el próximo número de la factura (CFG-03) también es el de esa sucursal. El recibo sigue con una sola serie.
- **V030 · Agenda y expediente:**
  - `pac.cita.sucursal_id` y `cli.atencion.sucursal_id`, obligatorios; `cli.adjunto.sucursal_id`, informativo. Lo existente pasa a Principal.
  - Crear cita, atención o adjunto toma la sucursal de la sesión; la agenda filtra por ella. El cruce de citas sigue global.
  - La atención que viene de una cita usa la sucursal de la cita.
  - Las impresiones llevan la dirección y el teléfono de la sucursal.

### Backend
- El token lleva `sucursal`; `SesionActual.SucursalId`. Cada consulta fija `consultorio.sucursal_id` en su transacción.
- Login: con una sola sucursal entra directo; con varias, responde con la lista (la última preseleccionada) y el cliente repite el login eligiendo una.
- `POST /api/auth/sucursal` cambia de sucursal: token nuevo, sin subir `version_sesion`, con bitácora.
- `GET /api/auth/yo` devuelve la sucursal activa, las del usuario y `variasSucursales`.
- CFG-06: `/api/cfg/sucursales`. SEG-02: sucursales del usuario.

### Frontend
- Login con selector, solo si el usuario tiene varias. Selector en la barra superior, solo si el usuario tiene varias.
- Casillas de sucursales en SEG-02, solo si hay más de una activa. Pantalla CFG-06.

### Reglas cubiertas y pruebas
| Regla | Prueba |
|---|---|
| Con una sola sucursal todo funciona como antes | Pruebas existentes en verde + HTTP de `yo` (`variasSucursales = false`) |
| Sucursal: código, nombre y establecimiento únicos; no se desactiva la última activa; establecimiento fijo con CAI | Integración |
| Usuario sin la sucursal o sucursal inactiva: no entra; token con sucursal quitada → 401 | HTTP |
| Login con varias sucursales pide elegir; cambiar de sucursal da token nuevo sin cerrar sesión y deja bitácora | HTTP |
| Administrador: todas las sucursales sin asignarlas | Integración |
| CAI por sucursal: uno activo por sucursal y tipo; establecimiento igual al de la sucursal | Integración |
| Cita y atención en la sucursal de la sesión; agenda filtrada; cruce global de médico y paciente | Integración + HTTP |
| Bitácora guarda la sucursal | Integración |
| Desactivar una sucursal mientras se crea una cita en ella | Concurrencia |

---

## Fase 5 · Inventario (INV-01 a INV-05), en dos partes

Decisión del usuario (2026-12-07): **no hay traspasos entre sucursales** (INV-06 se quitó; quedan para una versión futura). La mercadería que se mueve entre sucursales se registra con un ajuste que resta en una y otro que suma en la otra (motivo "Movimiento entre sucursales").

Comunes a las dos partes:
- Cantidades **enteras**. Existencia por (artículo, sucursal) en `inv.existencia`; **costo promedio global** en `cat.articulo.costo_promedio` (pendiente de confirmar con el contador).
- `inv.movimiento` inmutable (`COMPRA`, `ANULA_COMPRA`, `VENTA`, `CONSUMO`, `AJUSTE`, `DEV_ANULACION`), con sucursal, origen (tabla e id), cantidad con signo, costo unitario del momento y existencia resultante.
- Orden de bloqueos: mes abierto (1) → sucursal (2) → correlativo de ajustes o compra (8) → artículos `FOR SHARE` y existencias `FOR UPDATE`, por `articulo_id` (9) → egreso (10).
- Solo entran al inventario los artículos **activos con control de inventario**. La existencia mínima es la misma en todas las sucursales.

### Fase 5A · Movimientos, ajustes, kárdex y alertas (INV-01, INV-03, INV-04, INV-05)

**Base de datos**
- `inv.existencia`, `inv.movimiento`, `inv.ajuste` + `inv.ajuste_linea`, correlativo de ajustes (una sola serie, sin huecos).
- `inv.fn_existencias_bloquear` y `inv.fn_movimiento_aplicar` (las reutilizan las fases 5B, 6 y 7).
- `inv.fn_ajuste_registrar`: fecha de hoy; motivo de una lista fija (Inventario inicial, Conteo físico, Merma o vencimiento, Movimiento entre sucursales, Otro) y observación libre; cada línea suma o resta, valorada al costo promedio; ninguna línea que resta deja la existencia en negativo. **Inventario inicial:** solo suma y solo artículos sin movimientos en esa sucursal.
- Existencias (INV-01), alertas (INV-05), kárdex (INV-04) e impresiones de ajuste y kárdex.
- `cat.fn_articulo_tiene_movimientos` consulta `inv.movimiento` (MNT-03, 51214).

**Backend y frontend**
- `/api/inv/existencias`, `/api/inv/alertas`, `/api/inv/ajustes`, `/api/inv/kardex` (con impresiones).
- INV-01, INV-03 (con impresión), INV-04 (con impresión) e INV-05, siempre de la sucursal de la sesión.

**Reglas y pruebas**
| Regla | Prueba |
|---|---|
| Todo cambio de existencia es un movimiento inmutable con su origen | Integración |
| Con un movimiento, MNT-03 no edita el costo ni el control (51214) y `tieneMovimientos` es `true` | Integración |
| El ajuste no cambia el costo | Integración |
| Ningún ajuste que resta deja la existencia en negativo | Integración |
| Inventario inicial: solo suma y solo sin movimientos en la sucursal | Integración |
| Solo artículos activos con control de inventario | Integración |
| Número sin huecos en una sola serie | Integración |
| Respeta el mes cerrado y la sucursal inactiva | Integración |
| Existencia por sucursal | Integración |
| Concurrencia | Dos ajustes que restan el mismo artículo; artículos en orden cruzado sin deadlock |

### Fase 5B · Compras (INV-02)

Decisiones **provisionales** del usuario, pendientes de confirmar con el contador (especificación §9, punto 12):
- Fecha de la compra = fecha de la factura del proveedor (pasada o de hoy, nunca futura, en un mes abierto); el egreso toma esa fecha.
- El costo de la línea incluye el ISV pagado.
- Proveedor y número de factura obligatorios; el par no se repite en otra compra vigente.
- Al anular una compra, el costo promedio **no** se revierte.
- Si la existencia total de la empresa está en 0 o en negativo, el costo nuevo es el de la compra; las muestras con costo 0 sí entran al promedio.

Decisiones del usuario al iniciar la 5B (2026-12-07): se captura el **total de la línea** (2 decimales; costo unitario = total / cantidad); un artículo no se repite en la compra; **sin número propio**; hasta 500 líneas.

**Base de datos**
- `inv.compra` + `inv.compra_linea`; `egr.egreso` (estructura base, origen `MANUAL`/`COMPRA`/`CONSUMO`) en la categoría de sistema "Compras de insumos". Costo 0: sin egreso.
- `inv.fn_compra_registrar` (recalcula el costo promedio global con la existencia total), `inv.fn_compra_anular` (exige existencia suficiente en la sucursal y anula el egreso).

**Reglas y pruebas**
| Regla | Prueba |
|---|---|
| Costo promedio ponderado global | Unitaria de cálculo + integración |
| Costo 0 permitido y sin egreso | Integración |
| Anular compra exige existencia suficiente y anula su egreso | Integración |
| Proveedor + factura no se repiten en compras vigentes | Integración + concurrencia |
| Respeta el mes cerrado | Integración |
| Concurrencia | Dos compras y un ajuste simultáneos sobre el mismo artículo: existencia y costo finales correctos, sin deadlock |

---

## Fase 6 · Facturación (FAC-01 a FAC-04) y hoja matricial (FAC-02)

Se construye en dos partes (decisión del usuario, 2026-12-07):

### Fase 6A · Emisión (FAC-01) y hoja matricial (FAC-02)
- V034 (`egr.egreso` admite el origen `DOCUMENTO`), V035 (`fac.documento`, líneas y pagos; `fac.fn_documento_emitir`; hoja; búsqueda de ítems; FAC-01 habilitada) y V036 (corrección de tipos en la emisión).
- API `/api/fac` (opciones, ítems, pacientes, atención, emitir, hoja con total en letras); FAC-01 con la confirmación 409; hoja de 80 columnas; "Facturar" en CLI-02.
- Decisiones del usuario: egreso `DOCUMENTO` por documento; total 0 rechazado; `ADVERTIR`/`BLOQUEAR` también en las no cobradas; ISV redondeado por tasa (provisional, especificación §9 punto 13); recibo sin ISV todo exento; hoja provisional; original/copia en la emisión; médico opcional; topes de 100 líneas y cantidad 1–9999; bitácora `CREAR`/`RECIBO`; `CAJA_OBLIGATORIA = SI` rechazada hasta la Fase 9.

### Fase 6B · Consulta y reimpresión (FAC-03) y anulación (FAC-04) · **terminada (2026-12-08)**
- V037: `fac.fn_documento_anular` (SAR solo en el mismo mes; recibo sin límite; mes del documento y de hoy abiertos; `DEV_ANULACION` de cobradas y no cobradas al costo de la línea; anula el egreso `DOCUMENTO`; solo desde la sucursal que emitió; devuelve el efectivo y la sesión de caja para la Fase 9), FAC-03 con tope y filtros (número, fechas, paciente o cliente, estado, tipo), reimpresión siempre "COPIA" con bitácora, CLI-05 con facturas y pagos (con FAC-03 · `VER`).
- **Agregado del usuario:** formato carta (o media carta) de la factura y del recibo, con todos los datos fiscales de la hoja matricial; parámetro `FORMATO_FACTURA` (`MATRICIAL` por defecto) para la emisión; en la reimpresión se elige. Pendiente con el contador (especificación §9, punto 14).
- Concurrencia de la anulación: cubierta por el diseño (documento `FOR UPDATE` y estado releído) y la prueba de "ya anulado"; no hay prueba con dos conexiones porque `fac.documento` no se puede borrar (decisión del usuario).

Lo que sigue describe la Fase 6 completa.

### Base de datos
- `fac.documento` (tipo, CAI, número, fecha de Honduras, paciente opcional, nombre del cliente obligatorio, RTN, médico, atención, totales: exento, gravado 15/18, ISV 15/18, total; estado; sesión de caja nullable), `fac.documento_linea` (servicio o artículo, cantidad, precio sin ISV, descuento en monto, impuesto y porcentaje vigentes al emitir, no cobrado), `fac.documento_pago`.
- Funciones: `fac.fn_documento_emitir` (correlativo SAR o de recibo dentro de la transacción; CAI vigente y con rango; existencia según `FACTURAR_SIN_STOCK`; movimientos `VENTA`/`CONSUMO`; egreso de líneas no cobradas; pagos = total), `fac.fn_documento_anular` (SAR solo en el mismo mes; recibo sin límite; `DEV_ANULACION`; anula consumos y egresos de líneas no cobradas).
- **Requisito de la Fase 5B (costo promedio global):** la emisión y la anulación toman los artículos `FOR SHARE` antes de `inv.fn_existencias_bloquear`; así la compra, que los toma `FOR NO KEY UPDATE`, ve estable la existencia total de la empresa (`database.md` §7).
- **Requisito de la Fase 3A:** `fac.fn_documento_emitir` incrementa `cfg.cai.facturas_emitidas` en la **misma transacción** de emisión, con el CAI ya bloqueado (`FOR UPDATE`) junto con su `numero_siguiente`. Esa columna decide si CFG-02 permite corregir el CAI (51119): sin ella, un CAI con facturas se podría corregir.
- **Requisito de la Fase 4B (eliminar historial clínico, V027):** si `fac.documento` liga una atención, la FK debe permitir que la atención se borre y el documento se conserve sin el vínculo (`ON DELETE SET NULL`, o `cli.fn_historial_eliminar` lo pone en `NULL` antes de borrar). El documento fiscal nunca se borra. Prueba: eliminar el historial de un paciente con factura ligada deja la factura intacta.

- **Requisitos de la Fase 4C (sucursales):** `fac.documento.sucursal_id` de la sesión; se emite con el CAI activo de esa sucursal y descuenta su existencia; **se anula solo desde la sucursal que emitió**; FAC-03 busca en la sucursal activa. El recibo interno tiene una sola serie. Los datos del establecimiento en la hoja matricial quedan pendientes con el contador (especificación §9).

### Backend y frontend
- Endpoints `/api/fac/documentos` (emitir, consultar con tope, anular), `/api/fac/documentos/{id}/impresion`.
- FAC-01 (confirmación 409 por falta de existencia con `SIN_STOCK`; recibo con `RECIBO`; aviso de CAI por vencer o agotarse), FAC-02 hoja matricial de 80 columnas (CAI, rango, fecha límite, total en letras, original/copia, logo según parámetro; sin colores, por la impresora matricial), FAC-03 consulta y reimpresión, FAC-04 anulación.
- Botón "Facturar" de CLI-02 habilitado; CLI-05 suma facturas y pagos.

### Reglas cubiertas y pruebas
| Regla | Prueba |
|---|---|
| Correlativo SAR y de recibo sin duplicados ni saltos | **Concurrencia**: N emisiones paralelas → N números consecutivos; una emisión que falla no deja hueco |
| No se emite con CAI vencido o rango agotado; aviso previo | Integración |
| El recibo nunca consume números SAR | Integración |
| Descuento por línea antes del ISV; ISV por ítem; totales por tasa; pagos = total | Unitaria de cálculo (backend y base coinciden) + integración |
| Precio no editable al facturar; servicio gratis = 100 % de descuento; no se emite total 0 | Integración |
| Sin existencia: `ADVERTIR` → 409 + `SIN_STOCK`; `BLOQUEAR` → rechazo | HTTP |
| Recibo requiere `RECIBO`; `RECIBO_CALCULA_ISV` | HTTP |
| Líneas no cobradas: no suman, descuentan inventario y generan egreso al costo | Integración |
| Documento emitido no se edita; se anula con motivo y permiso | HTTP |
| Emitir una factura incrementa `facturas_emitidas` del CAI en la misma transacción; una emisión que falla no lo incrementa; después, CFG-02 rechaza corregir ese CAI (51119) | Integración |
| Anulación SAR solo en el mismo mes; recibo sin límite; devuelve artículos; sale de ingresos | Integración |
| `CAJA_OBLIGATORIA = NO`: se emite sin caja | Integración |
| Hora de Honduras en la fecha del documento | Integración cerca de medianoche UTC |
| Total en letras | Unitaria |

---

## Fase 7 · Egresos (EGR-01, EGR-02) y revisión de listados con tope · **terminada (2026-12-08)**

- V038 (gasto manual con comprobantes, protecciones de `egr.egreso`, candado del par común con la compra; EGR-01 habilitada) y V039 (consumo interno con kárdex y egreso `CONSUMO`; CLI-05 con insumos; EGR-02 habilitada). Detalle en `database.md` §9 (`egr`).
- Decisiones del usuario: proveedor y número opcionales (el número exige proveedor; el par no se repite, en los dos sentidos con la compra); comprobante opcional al crear; consumo identificado por su id, con observación opcional; CLI-05 con insumos (EGR-02 · `VER`), IMP-03 sin montos; una prueba HTTP por cada listado con tope y el aviso "Mostrando N de M" donde faltaba.

Lo que sigue describe la Fase 7 completa.

### Base de datos
- `egr.egreso` completo (gasto manual con proveedor, documento, comprobante adjunto; reemplazos conservados), `egr.egreso_comprobante` (historial de archivos), `egr.consumo` + `egr.consumo_linea`.
- Funciones: `egr.fn_gasto_registrar/editar/anular`, `egr.fn_consumo_registrar/anular`.
- **Requisito de la Fase 4B (eliminar historial clínico, V027):** igual que las facturas, un consumo (o movimiento de inventario, Fase 5/6) ligado a una atención se conserva y pierde el vínculo. Con su prueba.

- **Requisitos de la Fase 4C (sucursales):** gasto y consumo interno con `sucursal_id` de la sesión; el consumo descuenta la existencia de esa sucursal. "Proveedor + documento no se repiten" sigue siendo global.
- **Requisitos de la Fase 5B (compras, V033):** `egr.egreso` ya existe con la estructura base (origen `MANUAL`/`COMPRA`/`CONSUMO`, `uq_egreso_origen`); la Fase 7 le agrega lo del gasto manual. "Proveedor + documento no repiten otro gasto ni una compra vigente" revisa también `inv.compra` (las compras en 0 no tienen egreso), con un candado común del par. El consumo toma el artículo `FOR SHARE` antes de bloquear existencias (lo exige el costo promedio de las compras; `database.md` §7).

### Backend y frontend
- Endpoints `/api/egr/gastos`, `/api/egr/consumos`.
- EGR-01 (tres orígenes; solo los manuales se crean, editan y anulan), EGR-02. Botón "Insumos usados" de CLI-02 habilitado; CLI-05 suma insumos.
- Revisión de todos los listados existentes: tope, `totalFilas`, aviso "Mostrando N de M; ajusta los filtros".

### Reglas cubiertas y pruebas
| Regla | Prueba |
|---|---|
| Gasto: fecha no futura, monto > 0, categoría no de sistema | Integración |
| Proveedor + documento no repiten otro gasto ni una compra vigente | Integración + concurrencia |
| Fecha y monto editables solo en el mes en curso; descripción y comprobante siempre (incluso en mes cerrado) | Integración |
| Comprobante reemplazado se conserva | Integración |
| Consumo: fecha de hoy, ≤ 100 artículos, sin existencia se rechaza, sin egreso si costo 0, anulación devuelve existencia | Integración |
| Listados con tope en todas las pantallas | HTTP por listado |

---

## Fase 8 · Reportes (REP-01 a REP-10) y dashboard (DSH-01)

**Dividida en dos sesiones:**
- **8A (terminada, 2026-12-11):** REP-01 a REP-06, filtro de sucursal, impresión y Excel de REP-04. Migración V040. Detalle en `progreso.md`.
- **8B (terminada, 2026-12-11):** REP-07 a REP-10 y DSH-01. Migración V041. Detalle en `progreso.md`.

**Nombres reales (8A):** `rep.fn_ingresos`, `rep.fn_egresos`, `rep.fn_utilidad` (sobre `rep.fn_utilidad_filas`, la única consulta de REP-03; la foto del cierre usa `rep.fn_utilidad_mes_json`), `rep.fn_contador_sar`, `rep.fn_recibos` y `rep.fn_historial_financiero` (con `rep.fn_historial_financiero_imprimir` para la bitácora). Filtro de sucursal: `rep.fn_sucursal_resolver` y `rep.fn_opciones`.

**Decisiones del usuario para la 8B (2026-12-11):**
- REP-07: solo la existencia actual, sin los artículos en cero.
- REP-09: solo los consumos de EGR-02.
- REP-10: "consumidos" suma el consumo interno y las líneas no cobradas.
- DSH-01, permisos por bloque: ingresos con REP-01 · `VER`, citas con PAC-02 · `VER`, existencias con INV-05 · `VER` y CAI con FAC-01 · `VER` o CFG-02 · `VER`. Los bloques van en Inicio y en su ruta.
- (Revisión de la 8B, 2026-12-12) En INV-05 y en el bloque de existencias de DSH-01, un agotado cuenta solo si el artículo tuvo movimientos en esa sucursal (V042).
- (Al iniciar la 8B) Inicio muestra los bloques sin exigir DSH-01 · `VER`; REP-10 con ranking de 10, 20 (por omisión) o 50; REP-07 incluye los inactivos con existencia distinta de cero; las citas del día son las de la sucursal y, si el usuario está ligado a un médico, la casilla "Solo mis citas" viene marcada por omisión.

**Nombres reales (8B):** `rep.fn_existencias_valorizadas`, `rep.fn_movimientos_inventario`, `rep.fn_consumo_interno`, `rep.fn_articulos_mas_movidos` y `rep.fn_dashboard`; API `GET /api/dsh` y `DashboardService`.

### Base de datos
- Funciones de consulta en `rep` (`rep.fn_ingresos`, `rep.fn_egresos`, `rep.fn_utilidad_mes` — reutilizada por la fotografía del cierre —, `rep.fn_contador_sar`, `rep.fn_recibos`, `rep.fn_historial_financiero_paciente`, `rep.fn_existencias_valorizadas`, `rep.fn_movimientos_inventario`, `rep.fn_consumo_interno`, `rep.fn_articulos_mas_movidos`) e índices de apoyo.

- **Requisitos de la Fase 4C (sucursales):** cada reporte con filtro de sucursal (la activa por omisión); "Todas" solo para quien tenga todas las sucursales (el administrador). El filtro se ve solo si hay más de una sucursal activa. REP-04 sale por CAI, así que queda por sucursal. DSH-01 muestra la sucursal activa.

### Backend y frontend
- Endpoints `/api/rep/...` y `/api/dsh` (cada bloque según permisos del rol). Excel de REP-04 (librería según D10).
- Pantallas REP-01 a REP-10 con impresión (encabezado del consultorio en sus colores y filtros aplicados) y DSH-01.

### Reglas cubiertas y pruebas
| Regla | Prueba |
|---|---|
| Ingresos excluyen anulados; sin ISV y con ISV aparte | Integración con datos sembrados en rollback |
| ISV de recibos internos se informa aparte y no suma a ingresos | Integración |
| REP-03: ingresos sin ISV − gastos manuales − compras; consumo informativo | Integración |
| REP-04: por CAI, rango, conteos, totales, anuladas en cero, saltos; Excel | Integración + verificación del archivo |
| REP-05 indica si un salto coincide con un cambio de correlativo | Integración |
| REP-06 impresión en bitácora | HTTP |
| REP-07: existencias negativas aparte y sin valor | Integración |
| DSH-01 según permisos | HTTP por rol |

---

## Fase 9 · Cierre de mes (CFG-05), notas aclaratorias, constancias (IMP-04) y caja (FAC-05)

División acordada con el usuario (2026-12-12): **9A** clínica (notas aclaratorias, constancias e incapacidades, IMP-04), **9B** caja (FAC-05) y **9C** cierre de mes (CFG-05). **9A terminada (2026-12-12, V043 y V044)**; **9B terminada (2026-12-12, V045 a V047)**; **9C terminada (2026-12-12, V048 y V049)**; **9D** ajustes de pantallas (filtro de estado, desactivar pacientes y menú lateral), pedida por el usuario antes de la Fase 10, **terminada (2026-12-12, V050 a V052)**; ver `progreso.md`.

### Base de datos
- `cfg.cierre_mes` (estado, versión), `cfg.cierre_mes_historial` (inmutable; `CIERRE` con foto de REP-03 en `jsonb`, `REAPERTURA` con motivo); `cfg.fn_mes_cerrar`, `cfg.fn_mes_reabrir` (bloqueo exclusivo del período; foto con `rep.fn_utilidad_mes_json`, de la Fase 8A).
- `cli.nota_aclaratoria`, `cli.constancia` (constancia o incapacidad; número por secuencia; anulación con motivo).
- **Requisito de la Fase 4B (eliminar historial clínico, V027):** las notas aclaratorias y constancias son clínicas: `cli.fn_historial_eliminar` debe borrarlas también (y contarlas en la bitácora), y su bitácora guarda solo ids, estado y motivo. Con su prueba.
- **Requisitos de la Fase 4C (sucursales):**
  - Cierre de mes **general**: la foto de REP-03 se guarda consolidada y por sucursal.
  - Caja: `fac.caja_sesion.sucursal_id`; **una caja abierta por usuario en total**; la devolución al anular va a una caja de la misma sucursal.
  - CFG-06 no desactiva una sucursal con una caja abierta (con su prueba).
- `fac.caja_sesion`, `fac.caja_salida`, `fac.caja_cierre_detalle` (contado por forma de pago); funciones de abrir, salida (con gasto opcional, códigos `517xx`), anular salida, cerrar, corte parcial; integración con emisión y anulación de documentos (devolución de efectivo).

### Backend y frontend
- `GET /api/sistema/fecha` devuelve el último mes cerrado.
- CFG-05 (estado, vista previa de REP-03, cerrar, reabrir el último con motivo, historial con su foto), notas aclaratorias e IMP-04 desde CLI-02 (encabezado en los colores del consultorio), FAC-05 (abrir con fondo, salidas, cierre con lo contado, cuadre impreso, "CORTE PARCIAL — NO ES CIERRE").
- El frontend deshabilita acciones en meses cerrados como ayuda visual.

### Reglas cubiertas y pruebas
| Regla | Prueba |
|---|---|
| Meses se cierran en orden, sin saltos; solo se reabre el último, con motivo | Integración |
| Cierre guarda fecha, usuario, versión y foto; reabrir no borra; nuevo cierre = nueva versión | Integración |
| En mes cerrado no se registra, edita ni anula nada fechado (excepción: comprobante y descripción del gasto manual) | Integración por cada operación (EGR-01, EGR-02, INV-02, INV-03, FAC-01, FAC-04, salidas de caja) |
| **Concurrencia del cierre** | Operación en curso + cierre simultáneo: la operación no queda confirmada después del cierre |
| Notas aclaratorias: solo días anteriores, médicos ligados y administrador, no se editan ni anulan | Integración |
| Constancias: médico ligado y activo; incapacidad ≤ 7 días de la atención, 1–90 días; anulación por emisor o administrador; anulada no se imprime | Integración |
| Una caja abierta por usuario; documentos quedan en su sesión; `CAJA_OBLIGATORIA` | Integración + concurrencia |
| Esperado = apertura + efectivo vigente − salidas; una salida no lo deja negativo | Unitaria + integración + concurrencia |
| Salida con gasto: solo FAC-05 · `CREAR`; el gasto no cambia fecha/monto ni se anula desde EGR-01; anular salida solo con caja abierta y anula su gasto | Integración |
| Cierre de caja por dueño o administrador; diferencia exige observación; cuadre guardado no cambia | Integración |
| Devolución al anular: caja cerrada o sin caja → salida en la caja de quien anula; caja abierta → no se ofrece | Integración |

---

## Fase 10 · Puesta en producción en Render

División aprobada por el usuario (2026-12-12). Los procedimientos paso a paso están en `docs/produccion.md`.

| Parte | Contenido | Quién | Termina cuando |
|---|---|---|---|
| **A. Urgente** | Planes de Render, IP permitidas, repos privados y respaldos | Usuario | La base está en plan de pago |
| **B. Técnica** | Código, migraciones y preparación de la base de pruebas | Agente | Publicado |
| **C. Ensayo** | Credenciales, permisos de los roles, médicos, recorrido de punta a punta e impresora matricial | Los dos | El usuario aprueba el recorrido |
| **D. Reseteo** | Respaldo, prueba de restauración, lista, autorización y borrado | Los dos | Conteos verificados |
| **E. Arranque** | Contraseña de `admin`, CAI real, proveedores e inventario inicial | Usuario | Primera factura real correcta |

El recorrido de punta a punta va **antes** del reseteo: después rige "nada se borra" y lo que genere quedaría para siempre.

### A. Urgente (usuario)

- Confirmar el plan de la base y pasarla a uno de pago (los gratis expiran a los 30 días y no tienen respaldos). Pasar la API a un plan que no se duerma.
- Limitar las IP externas de la base; confirmar que la API usa la URL interna y que los repos son privados.
- Respaldos de la base (recuperación a un momento y exportaciones descargadas) y de R2: destino, frecuencia y responsable.

### B. Técnica (agente)

- V053 y V054, IP real del cliente, CORS, aviso de `libgssapi`, tope de conexiones, candado de las pruebas y MCP `postgres-pruebas` (ver `docs/progreso.md`).
- **Hecho con autorización:** V055 quitó las 12 firmas obsoletas (`database.md` §9) y se borraron las carpetas de compilación ignoradas (`backend/obj`, `obj`).
- **Pendiente de la parte A:** crear `consultorio_pruebas` en la misma instancia de Render (decisión del usuario) y correr ahí todas las pruebas. **Hasta que exista no se corren pruebas con base.** La crea cuando confirme el plan de pago. Las corridas completas van siempre fuera del horario de atención.

### C. Ensayo

> Aprobados el 2026-12-12: matriz (ya aplicada) y guion en `ensayo.md`; orden de la rotación en `produccion.md` §1.

- Rotar la credencial de la base (está en el historial de `main`) y el token de R2; pasar la API al rol `consultorio_api`.
- **Hecho:** permisos de los roles (`ensayo.md` §1), con el rol nuevo Médico responsable, que queda sin usuarios. `annyg` es Administrador, ligada a la Dra. Anny Nuñez; `admin` es el segundo administrador.
- **Hecho (agregado por el usuario):** `/health` comprueba la base y R2 al arrancar, para que Render no publique una versión mal configurada. Se publica **antes** de rotar.
- Médicos con firma, sello y usuario ligado (hoy ninguno los tiene).
- Sucursal PRI: el establecimiento es `000`; va el real **antes** de registrar un CAI, porque después no cambia. El usuario lo dará cuando tenga el CAI, antes de la parte E; el ensayo usa `000`, y el reseteo borra el CAI de prueba, así que después se puede cambiar.
- Recorrido completo con cada rol, factura en la impresora matricial real (con un CAI de prueba, que se borra en el reseteo), caja, anulación, cierre y reapertura de mes. En Render: subir, ver, descargar y anular un adjunto, y comprobar que sigue ahí tras un redespliegue.
- Pendientes con el contador: especificación §9.

### D. Reseteo de datos (definitivo, decidido por el usuario el 2026-12-12)

**Se conserva**

- Usuarios, roles, permisos y la asignación a la sucursal PRI.
- Configuración: consultorio, logos, colores, leyendas, parámetros y tipos de documento.
- Sucursal PRI.
- Médicos, con su firma, sello y usuario ligado, **menos el 106**.
- Servicios, impuestos, formas de pago y las 8 categorías de gasto.
- **73 artículos, con su costo promedio:** los 67 que creó `annyg` (según la bitácora) y los 6 que corrigió: DICLO75, DEXA4, GASA, VENDA4, JER3 y GUANTE. También sus 4 categorías.
- El catálogo de signos vitales (`cli.signo_vital`) y los módulos, pantallas y acciones: son parte del sistema, no datos de pacientes.

**Se borra**

- Pacientes, citas, antecedentes, atenciones, recetas, notas, constancias y adjuntos.
- Facturas, recibos, pagos, cajas, salidas y cuadres.
- Existencias, movimientos, compras y ajustes.
- Egresos, consumos y comprobantes.
- Cierres de mes y su historial; historial de cambios de tipos de documento; los CAI.
- Todos los proveedores.
- **6 artículos:** ACET500, AMOX500, COMPB, IBU400, LORA10 y VITC. Con ellos, la categoría "Medicamentos orales", que queda sin uso.
- El **médico 106** ("usuario prueba").
- La **sucursal SEC** (150) y sus asignaciones.
- La bitácora, que queda con **una sola entrada**: la que registra el reseteo.
- Los archivos de R2 y de la carpeta local `almacen/`.

**Se reinicia a 1:** correlativo de recibos, recetas, constancias, ajustes, y los id de las tablas que quedan vacías (compras y consumos se numeran con su id). Los id de lo que se conserva no se tocan.

**`dvelasquez`:** es de prueba y quedó **desactivado** el 2026-12-12 (decisión del usuario). Se conserva inactivo, sin sucursal, porque SEC se borra.

**Orden**

1. Respaldo de la base y de R2, y restauración probada en otra instancia.
2. Script en `db/scripts/`, en una sola transacción: desactiva las protecciones de "nada se borra", borra, reactiva y comprueba los conteos; si alguno no coincide, se cancela todo.
3. Lista exacta, con nombres y conteos del momento.
4. **Autorización explícita del usuario para ese archivo.**
5. API suspendida, ejecución con el MCP y verificación.
6. Vaciar el bucket de R2 (usuario) y `almacen/`.

### E. Arranque

- Contraseña de `admin`, CAI real (CFG-02), proveedores e inventario inicial (INV-03).
- **Primer cierre de mes:** el primero que se puede cerrar es el más antiguo con operaciones; después del reseteo será el primer mes de operación real.

### Reglas que siguen

- **Hook que rechaza commits en `main`** (`.githooks/pre-commit`): se mantiene. Solo lo desactiva el usuario al fusionar (`git config --unset core.hooksPath`, y `git config core.hooksPath .githooks` al volver a `dav_cambios`).
- **Migraciones:** siempre con el MCP, nunca al desplegar.

---

## Diferencias entre la solicitud de la Fase 0 y la especificación

Se siguió el orden del documento (`docs/especificacion.md` §1). Las diferencias con la lista de la solicitud son:

| Tema | Solicitud | Especificación (adoptado) |
|---|---|---|
| Hora de Honduras | Fase 6 | Fase 1 (lo exige también `CLAUDE.md`); la Fase 6 la prueba en la fecha fiscal |
| Listados con tope | Fase 7 | Desde el primer listado (Fase 2); la Fase 7 revisa todos |
| IMP-04 (constancias) | Fase 4 | Fase 9, junto con las constancias |
