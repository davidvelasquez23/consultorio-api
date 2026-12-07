# Base de datos: convenciones y esquema

> Base `clinica_kw1m` (PostgreSQL 18 en Render). Este documento se mantiene
> al día en cada fase: convenciones (§1–§8), esquema real (§9) y catálogo de
> códigos de error (§10).
>
> Creado en la Fase 0 (2026-12-06). Al día con la Fase 1 (migraciones V001 a V005).

## 1. Esquemas

| Esquema | Contenido | Pantallas | Códigos de error |
|---|---|---|---|
| `seg` | Usuarios, roles, pantallas, permisos, bitácora | SEG-01 a SEG-06 | 510xx |
| `cfg` | Consultorio, CAI, tipos de documento, parámetros, cierre de mes, hora de Honduras, helpers comunes | CFG-01 a CFG-05 | 511xx |
| `cat` | Catálogos: médicos, servicios, artículos, categorías, impuestos, formas de pago, categorías de gasto, proveedores | MNT-01 a MNT-08 | 512xx |
| `pac` | Pacientes y citas | PAC-01, PAC-02 | 513xx |
| `cli` | Antecedentes, atenciones, recetas, adjuntos, notas aclaratorias, constancias | CLI-01 a CLI-05, IMP-01 a IMP-04 | 514xx |
| `inv` | Existencias, movimientos, compras, ajustes | INV-01 a INV-05 | 515xx |
| `fac` | Documentos (factura SAR y recibo), líneas, pagos, caja | FAC-01 a FAC-05 | 516xx |
| `egr` | Egresos (manual, compra, consumo), consumo interno | EGR-01, EGR-02 | 517xx |
| `rep` | Funciones de consulta de reportes y dashboard (sin tablas propias) | REP-01 a REP-10, DSH-01 | 518xx |
| `public` | Solo `schema_migrations` y extensiones | — | — |

## 2. Nombres

- Todo en **`snake_case`**, en español, sin tildes ni comillas: `seg.usuario`, `contrasena_hash`, `fecha_creacion`.
- Tablas en **singular**: `fac.documento`, `fac.documento_linea`.
- Clave primaria: `<tabla>_id` (`usuario_id`), `integer` o `bigint` `GENERATED ALWAYS AS IDENTITY`. Las tablas de alto volumen (bitácora, movimientos, líneas) usan `bigint`.
- Clave foránea: mismo nombre que la PK referida (`rol_id`); si hay dos al mismo destino, con sufijo de rol (`usuario_creacion_id`).
- Restricciones e índices: `pk_<tabla>`, `fk_<tabla>_<columna>`, `uq_<tabla>_<columnas>`, `ck_<tabla>_<regla>`, `ix_<tabla>_<columnas>`.
- Funciones: `<esquema>.fn_<entidad>_<verbo>` (`fac.fn_documento_emitir`, `cfg.fn_periodo_verificar_abierto`). Parámetros con prefijo `p_`, variables con `v_`.
- Estados y tipos como `varchar` con `CHECK` (`'PROGRAMADA'`, `'ATENDIDA'`, `'CANCELADA'`), en mayúsculas, iguales a los de la especificación (`VENTA`, `DEV_ANULACION`, `ADVERTIR`…).
- Columnas de auditoría en las tablas editables: `fecha_creacion`, `usuario_creacion_id`, `fecha_modificacion`, `usuario_modificacion_id`.
- Anulaciones: `estado`, `fecha_anulacion`, `usuario_anulacion_id`, `motivo_anulacion`.

## 3. Tipos de datos

| Uso | Tipo |
|---|---|
| Fecha y hora de negocio y de auditoría | `timestamp(0)` **en hora local de Honduras**, siempre generada con `cfg.fn_ahora()` (decisión D8). Única excepción: `schema_migrations.fecha` en `timestamptz` |
| Fecha de negocio sin hora (cita, período) | `date` |
| Dinero | `numeric(14,2)` |
| Cantidades de inventario (existencias, compras, ajustes, consumos, líneas de artículos) | `integer` — **enteros, sin decimales** (decidido en la Fase 0) |
| Costo promedio | `numeric(18,6)` para no acumular redondeo; se presenta con 2 decimales |
| Porcentajes de impuesto | `numeric(5,2)` |
| Textos cortos / largos | `varchar(n)` / `text` |
| Imágenes (logos, firma, sello) | `bytea` + `tipo_mime` (PNG o JPEG, ≤ 512 KB) |
| Detalle de bitácora y fotografía del cierre | `jsonb` |
| Booleanos | `boolean` (`activo`, `es_sistema`, `es_efectivo`) |

Búsqueda sin tildes: extensiones `unaccent` y `pg_trgm` (ambas *trusted*, instalables por el dueño de la base) con una función `IMMUTABLE` envoltorio para indexar.

## 4. Migraciones

- Carpeta `db/migrations/` del repo backend. Nombre `V<NNN>__<descripcion_snake_case>.sql` (`V001__control_y_esquemas.sql`). Número correlativo de tres dígitos, sin huecos.
- **Una migración aplicada nunca se modifica.** Una corrección es una migración nueva.
- Funciones y vistas con `CREATE OR REPLACE` dentro de la migración que las cambia (el archivo completo de la función, para que el historial de Git muestre la versión vigente).
- Nada destructivo automático. `DROP` de esquemas o tablas con datos, `TRUNCATE` y `DELETE` masivo requieren autorización explícita.
- La base siempre se puede reconstruir desde cero aplicando `V001..VNNN` en orden.
- Datos semilla (roles, pantallas, impuestos, formas de pago, categorías de sistema, parámetros) en migraciones, idempotentes (`ON CONFLICT DO NOTHING`).
- Datos de prueba que lleguen a quedar en la base se marcan (por ejemplo, prefijo `[PRUEBA]` en un campo de texto o un registro en bitácora) para limpiarlos en la Fase 10.
- Scripts que no son migraciones (limpiezas autorizadas) van en `db/scripts/NNN__descripcion.sql`; no se registran en `schema_migrations`, pero su ejecución queda anotada en `docs/progreso.md`.

### Flujo (regla fija: todo con el MCP, sin migrador)

1. Escribir `db/migrations/V<NNN>__<descripcion>.sql`, **sin** `BEGIN`/`COMMIT`/`ROLLBACK`.
2. Commit.
3. Herramienta MCP `aplicar_migracion` con el nombre del archivo. En **una sola transacción**:
   - toma un advisory lock;
   - comprueba que esa versión no está aplicada y que la anterior sí;
   - ejecuta el contenido **tal como está en HEAD**;
   - inserta la fila en `public.schema_migrations`.
   
   Si algo falla, no queda nada aplicado. Rechaza archivos sin commit o con cambios pendientes.
4. Verificar con la herramienta `query` en el catálogo (`information_schema`, `pg_proc`, `pg_indexes`…) que los objetos existen.
5. Actualizar §9 y §10 de este documento.

El **checksum** es el SHA-256 de los bytes del archivo **en HEAD** (lo que devuelve `git show HEAD:<ruta>`), así no cambia con la conversión de fin de línea de Windows. Lo calcula la herramienta.

Todo pasa por el **candado** del MCP: `DROP`, `ALTER … DROP`, `TRUNCATE`, y `DELETE`/`UPDATE` sin `WHERE` solo se ejecutan si el archivo o la sentencia llevan `/* autorizado */`, que se agrega únicamente con autorización explícita del usuario.

### Tabla de control

```sql
CREATE TABLE public.schema_migrations (
    version      integer      PRIMARY KEY,          -- 1 para V001
    nombre       varchar(200) NOT NULL,             -- nombre del archivo, p. ej. 'V001__control_y_esquemas.sql'
    checksum     char(64)     NOT NULL,             -- SHA-256 del archivo en Git
    fecha        timestamptz  NOT NULL DEFAULT now()
);
```

`V001` crea esta tabla. La herramienta registra la propia `V001` al terminar, dentro de la misma transacción. Ninguna migración inserta su fila por su cuenta.

## 5. Hora de Honduras

- **Una sola función** en la base:

  ```sql
  CREATE FUNCTION cfg.fn_ahora() RETURNS timestamp(0)
  LANGUAGE sql STABLE
  AS $$ SELECT (now() AT TIME ZONE 'America/Tegucigalpa')::timestamp(0) $$;
  ```

  El servidor está en `UTC`; nunca se usa `now()`, `current_date` ni `localtimestamp` directamente en reglas de negocio. "Hoy" es `cfg.fn_ahora()::date`.
- Dentro de una transacción, `now()` es fijo; por eso todas las fechas de una misma operación coinciden.
- Backend: `TimeProvider` con la zona IANA `America/Tegucigalpa` (Render corre en Linux). Las fechas de negocio que se guardan las pone la base, no la API.
- Frontend: "hoy" y el último mes cerrado salen de `GET /api/sistema/fecha`.
- Honduras no tiene horario de verano (UTC−6 todo el año); aun así se usa el nombre IANA, no un desfase fijo.

## 6. Errores de negocio (510xx–518xx)

### En la base

Las funciones lanzan el error con un **SQLSTATE propio de cinco dígitos** igual al código de negocio. La clase `51` no la usa PostgreSQL, así que no choca con errores del motor.

```sql
RAISE EXCEPTION USING
    ERRCODE = '51601',
    MESSAGE = 'No hay existencia suficiente de Acetaminofén 500 mg.',
    HINT    = 'CONFIRMAR:SIN_STOCK';    -- opcional: tipo de respuesta
```

Se usará un helper `cfg.fn_error(p_codigo, p_mensaje, p_tipo default null)` para que todas las funciones lancen igual.

- `MESSAGE`: texto para el usuario, en español, sin datos internos.
- `HINT` (opcional) indica el tipo de respuesta HTTP:

| `HINT` | HTTP | Uso |
|---|---|---|
| *(vacío)* | 422 | Regla de negocio incumplida |
| `NO_ENCONTRADO` | 404 | El registro no existe o no es visible |
| `CONFIRMAR:<ACCION>` | 409 | Se resuelve confirmando (por ejemplo `SIN_STOCK`) |
| `BLOQUEADO` | 423 | Cuenta bloqueada por intentos fallidos |
| `NO_AUTORIZADO` | 403 | Regla de permiso que solo la base puede decidir (por ejemplo, anular una constancia ajena) |

Algunas funciones reutilizan códigos de otro esquema cuando aplican su misma regla (por ejemplo, la salida de caja con gasto usa los `517xx` de egresos). Cada código está una sola vez en el catálogo de §10.

### En la API

El middleware de errores:
1. Si la excepción es `PostgresException` con `SqlState` que cumple `^51[0-8]\d\d$` → respuesta uniforme con `success = false`, `message = MessageText`, `data = { codigo, confirmacion? }`, y el HTTP según `HINT`.
2. Si es una violación de unicidad (`23505`) de una restricción conocida → mensaje de negocio asociado al nombre de la restricción (diccionario en la API); si no es conocida, 409 genérico.
3. Cualquier otro error → se registra en el log (sin datos clínicos ni parámetros) y se responde 500 con un mensaje genérico. Nunca se exponen excepciones, SQL, nombres de objetos ni cadenas de conexión.

Ejemplo de respuesta 409:

```json
{ "success": false,
  "data": { "codigo": "51601", "confirmacion": "SIN_STOCK" },
  "message": "No hay existencia suficiente de Acetaminofén 500 mg.",
  "errors": [] }
```

La pantalla pide la confirmación y reenvía la petición con la confirmación indicada; la base vuelve a validar el permiso `SIN_STOCK`.

## 7. Orden global de bloqueos

Toda operación toma sus bloqueos **siempre en este orden** (y dentro de un mismo nivel, por id ascendente), para evitar deadlocks:

| # | Nivel | Mecanismo propuesto |
|---|---|---|
| 1 | Cierre de mes | `pg_advisory_xact_lock_shared(<clave CIERRE>, yyyymm)` en cada operación fechada; `pg_advisory_xact_lock` (exclusivo) al cerrar o reabrir. Así el cierre espera a las operaciones en curso y las posteriores ven el mes cerrado |
| 2 | Sesión de caja | `SELECT … FROM fac.caja_sesion … FOR UPDATE` |
| 3 | Tipo de documento | `FOR UPDATE` sobre `cfg.tipo_documento` (correlativo del recibo) |
| 4 | CAI | `FOR UPDATE` sobre `cfg.cai` (correlativo SAR) |
| 5 | Documento | `FOR UPDATE` sobre `fac.documento` (anulación) |
| 6 | Salida de caja | `FOR UPDATE` sobre `fac.caja_salida` |
| 7 | Compra o consumo | `FOR UPDATE` sobre `inv.compra` / `egr.consumo` |
| 8 | Artículos | `FOR UPDATE` sobre `inv.existencia`, ordenados por `articulo_id` |
| 9 | Egreso | `FOR UPDATE` sobre `egr.egreso` |

- La verificación de período abierto (`cfg.fn_periodo_verificar_abierto(fecha)`) toma el nivel 1 y comprueba el estado **dentro de la misma transacción** que modifica los datos.
- Los correlativos se asignan con `UPDATE … RETURNING` sobre la fila bloqueada, no con secuencias (las secuencias dejan huecos). Las recetas y constancias sí usan secuencias porque pueden tener huecos (especificación §7).
- Las pruebas de concurrencia de cada fase verifican este orden.

## 8. Reglas generales de datos

- **Nada se borra:** sin `DELETE` en la aplicación; los registros cambian de estado. Los movimientos de inventario, el historial del cierre y la bitácora son inmutables.
- Consultas siempre parametrizadas (Dapper). Nada de SQL concatenado.
- Las operaciones críticas (correlativos, inventario, costo promedio, caja, bloqueo de meses cerrados) viven en funciones PL/pgSQL que la API llama dentro de una transacción.
- La API se conecta en producción con un rol de permisos mínimos (Fase 10); las migraciones se aplican por el MCP con el rol dueño.
- "Administrador" en las reglas de negocio = usuario cuyo rol tiene `es_sistema = true` (decidido en la Fase 0).

## 9. Esquema real

### Limpieza previa (Fase 1, 2026-12-06)

`db/scripts/001__limpieza_objetos_previos.sql` (D1, autorizado) borró los objetos creados antes de las migraciones: `seg.rol`, `seg.usuario`, `seg.bitacora` (con sus secuencias e índices), `cfg.fn_ahora()` y las cuatro funciones `seg.usp_*`. Ejecutado con `ejecutar_script`; verificado que `seg`, `cfg` y `public` quedaron vacíos.

### Migraciones aplicadas

| Versión | Archivo | Fase | Checksum (SHA-256, inicio) |
|---|---|---|---|
| 1 | `V001__control_y_esquemas.sql` | 1 | `d0c0e154…` |
| 2 | `V002__seg_login.sql` | 1 | `4666bd81…` |
| 3 | `V003__cfg_consultorio_minimo.sql` | 1 | `2401a71d…` |
| 4 | `V004__seg_seed_inicial.sql` | 1 | `e4b79123…` |
| 5 | `V005__seg_bitacora_proteger_truncate.sql` | 1 | `41b16567…` |

### `public`

- `schema_migrations (version PK, nombre, checksum char(64), fecha timestamptz)`.
- Extensiones: `plpgsql`, `unaccent`, `pg_trgm`.

### `cfg`

| Objeto | Descripción |
|---|---|
| `cfg.fn_ahora() → timestamp(0)` | Hora local de Honduras. Única fuente de "ahora" |
| `cfg.fn_error(p_codigo, p_mensaje, p_tipo default null)` | Lanza un error de negocio 510xx–518xx; `p_tipo` va en `HINT` (§6). Rechaza códigos fuera de rango y tipos desconocidos |
| `cfg.consultorio` | Una sola fila (`uq_consultorio_unico` sobre `(true)`). Fase 1: `nombre`, `logo_login` + `logo_login_tipo_mime` (PNG/JPEG ≤ 512 KB), `color_primario` (`#1F5F8B`), `color_secundario` (`#2A9D8F`), auditoría. Colores `CHECK ~ '^#[0-9A-F]{6}$'` (mayúsculas). Fila inicial con nombre "Consultorio médico", que se cambia en CFG-01 (Fase 3) |
| `cfg.fn_consultorio_obtener_publico()` | Nombre, logo de login y colores, para el login sin token |

### `seg`

| Objeto | Descripción |
|---|---|
| `seg.rol` | `nombre` único sin distinguir mayúsculas, `es_sistema`, `activo`, auditoría. Seed: Administrador (`es_sistema`), Médico, Recepción, Cajero |
| `seg.usuario` | `nombre_usuario` único sin distinguir mayúsculas (`^[A-Za-z0-9._-]{3,50}$`), `contrasena_hash` (BCrypt), `rol_id`, `activo`, `debe_cambiar_contrasena`, `version_sesion`, `intentos_fallidos`, `bloqueado_hasta`, `fecha_ultimo_acceso`, auditoría. Seed: `admin` con contraseña temporal (solo el hash) y `debe_cambiar_contrasena = true` |
| `seg.bitacora` | `bigint`; `fecha` = `cfg.fn_ahora()`; `usuario_id`, `pantalla_codigo`, `accion`, `entidad`, `entidad_id`, `detalle jsonb`, `direccion_ip`. Triggers `tg_bitacora_proteger` (`UPDATE` y `DELETE`, por fila) y `tg_bitacora_proteger_truncate` (`TRUNCATE`, por sentencia, V005) → 51001 |
| `seg.fn_bitacora_registrar(...) → bigint` | Inserta en la bitácora |
| `seg.fn_login_obtener_usuario(p_nombre_usuario)` | Datos para el login, con el hash y `esta_bloqueado` |
| `seg.fn_login_registrar_fallo(p_usuario_id, p_direccion_ip)` | Suma un intento (`FOR UPDATE`); al 5.º bloquea 15 minutos. Si ya está bloqueado no suma; un bloqueo vencido reinicia la cuenta. Bitácora `LOGIN_FALLIDO` y `LOGIN_BLOQUEADO` |
| `seg.fn_login_registrar_exito(p_usuario_id, p_direccion_ip)` | Reinicia el contador y registra el acceso; si la cuenta quedó bloqueada mientras tanto → 51002. Bitácora `LOGIN` |
| `seg.fn_sesion_validar(p_usuario_id, p_version_sesion) → boolean` | Usuario y rol activos y versión de sesión vigente. La API la llama en cada petición con token |
| `seg.fn_usuario_obtener_actual(p_usuario_id)` | Datos del usuario de la sesión, con `es_administrador` |

**Nota:** V002 se aplicó sin el trigger contra `TRUNCATE` porque el candado del MCP confundía `BEFORE TRUNCATE` con una sentencia. Se corrigió el candado y V005 agregó el trigger.

## 10. Catálogo de códigos de error

Cada código: esquema, regla, `HINT` y función que lo lanza. Los errores del login que decide la API (credenciales, inactivo) no tienen código: son `ReglaNegocioException`.

| Código | HINT | Mensaje | Lanzado por |
|---|---|---|---|
| 51001 | — (422) | La bitácora no se modifica ni se borra. | `seg.fn_bitacora_proteger` (trigger de `seg.bitacora`) |
| 51002 | `BLOQUEADO` (423) | La cuenta está bloqueada por intentos fallidos. Intente de nuevo después de las HH:MI. | `seg.fn_login_registrar_exito` |
| 51003 | `NO_ENCONTRADO` (404) | El usuario no existe. | `seg.fn_login_registrar_fallo`, `seg.fn_login_registrar_exito` |
