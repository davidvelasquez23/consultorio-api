# Base de datos: convenciones y esquema

> Base `clinica_kw1m` (PostgreSQL 18 en Render). Este documento se mantiene
> al día en cada fase: convenciones (§1–§8), esquema real (§9) y catálogo de
> códigos de error (§10).
>
> Creado en la Fase 0 (2026-12-06). Al día con la Fase 9D (migraciones V001 a V052).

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
| 2 | Sucursal (Fase 4C) | `cfg.fn_sucursal_verificar_activa(id)`: `FOR SHARE` sobre `cfg.sucursal` y 51139 si está inactiva. Toda operación de una sucursal la toma. Desactivar (`cfg.fn_sucursal_cambiar_estado`, V031) toma antes `pg_advisory_xact_lock(hashtext('cfg.fn_sucursal_cambiar_estado'))`, que solo ordena los cambios de estado entre sí, y luego **solo la sucursal que cambia** `FOR UPDATE`: espera a las operaciones en curso en ella y las que esperaban fallan con 51139 |
| 3 | Sesión de caja | `fac.caja_sesion` `FOR UPDATE` (salida, anulación de salida, cierre, anulación de documento; varias cajas por id ascendente) o `FOR SHARE` (emisión). Antes de este nivel, abrir caja y anular un documento toman `pg_advisory_xact_lock(hashtext('fac.caja_sesion'), usuario)`: una sola apertura a la vez por usuario y la anulación ve la caja que el usuario acaba de abrir |
| 4 | Tipo de documento | `FOR UPDATE` sobre `cfg.tipo_documento` (correlativo del recibo). La factura toma su tipo `FOR SHARE` (Fase 6A): registrar un CAI nuevo, que lo toma `FOR UPDATE`, espera a las emisiones en curso |
| 5 | CAI | `FOR UPDATE` sobre `cfg.cai` (correlativo SAR) |
| 6 | Documento | `FOR UPDATE` sobre `fac.documento` (anulación) |
| 7 | Salida de caja | `FOR UPDATE` sobre `fac.caja_salida` |
| 8 | Compra, consumo o ajuste | Compra (5B): al registrar, `pg_advisory_xact_lock(hashtext('inv.compra'), hashtext(proveedor_id \|\| ':' \|\| upper(factura)))` (el par proveedor + factura); al anular, `inv.compra` `FOR UPDATE`. Antes de este nivel, la compra toma el proveedor `FOR SHARE`. `egr.consumo` `FOR UPDATE` (Fase 7). El ajuste toma aquí el correlativo `inv.ajuste_correlativo` (una fila, `FOR UPDATE`). **Gasto manual (Fase 7):** el **mismo** candado del par (`egr.fn_documento_par_bloquear`), solo si trae proveedor y número; así una compra y un gasto con el mismo par se esperan y el segundo ve al primero |
| 9 | Artículos | `cat.articulo` `FOR SHARE` y luego `inv.existencia` `FOR UPDATE` de la sucursal (`inv.fn_existencias_bloquear`, que crea en 0 las que faltan), ambos ordenados por `articulo_id`. **La compra toma el artículo `FOR NO KEY UPDATE`** (cambia el costo global): como toda operación que mueve existencias toma antes el artículo `FOR SHARE`, mientras dura la compra nadie cambia su existencia en ninguna sucursal y la suma total que usa el costo promedio es estable. **Regla para las fases 6 y 7:** toda operación que cambie existencias toma el artículo `FOR SHARE` antes de `inv.fn_existencias_bloquear` |
| 10 | Egreso | `FOR UPDATE` sobre `egr.egreso` |

- La verificación de período abierto (`cfg.fn_periodo_verificar_abierto(fecha)`) toma el nivel 1 y comprueba el estado **dentro de la misma transacción** que modifica los datos.
- **Cierre de mes (Fase 9C):** cerrar y reabrir toman primero `pg_advisory_xact_lock(hashtext('cfg.cierre_mes_accion'), 0)` (solo ellos: se ordenan entre sí y cada uno ve el estado que dejó el anterior) y después el candado **exclusivo** del mes (nivel 1). El cierre espera a las operaciones en curso del mes; las que esperaban al cierre ven el mes cerrado (51123). Los meses anteriores al primer cierre se tratan como cerrados al validar. **Límite conocido:** el primer cierre solo toma el candado de su propio mes, así que una operación en curso con fecha anterior a ese mes podría confirmarse mientras se cierra.
- Los correlativos se asignan con `UPDATE … RETURNING` sobre la fila bloqueada, no con secuencias (las secuencias dejan huecos). Las recetas y constancias sí usan secuencias porque pueden tener huecos (especificación §7).
- Las pruebas de concurrencia de cada fase verifican este orden.
- **Estado del paciente (Fase 9D, `pac.fn_paciente_cambiar_estado`):** toma solo el paciente `FOR UPDATE`. Las citas, atenciones, recetas (V051, solo por su trigger), incapacidades, antecedentes, documentos y consumos lo toman `FOR KEY SHARE` (trigger y llave foránea), así que nadie sube de nivel su bloqueo: la operación espera al cambio de estado en curso y ve el nuevo (51324), y el cambio de estado espera a la operación en curso y ve sus citas (51323).
- **Emisión (Fase 6A, `fac.fn_documento_emitir`):** 1 mes de hoy → 2 sucursal → atención, paciente, médico y formas de pago `FOR SHARE` → 4 tipo de documento → 5 CAI `FOR UPDATE` (solo la factura) → 9 artículos `FOR SHARE` y existencias `FOR UPDATE` → 10 egreso (insert). **Fase 9B:** después de la sucursal, 3 la caja abierta del usuario `FOR SHARE` (cerrar la caja espera a las emisiones en curso y una emisión que esperaba al cierre ve la caja cerrada).
- **Anulación (Fase 6B, `fac.fn_documento_anular`):** 1 mes del documento y mes de hoy → 2 sucursal → **(Fase 9B)** candado del usuario y 3 la caja del documento y la caja abierta de quien anula en esta sucursal, `FOR UPDATE` por id → 6 documento `FOR UPDATE` (el estado se vuelve a leer con el bloqueo) → 9 artículos `FOR SHARE` y existencias `FOR UPDATE` → 10 egreso `FOR UPDATE`. No toma tipo de documento ni CAI: `facturas_emitidas` no baja. La salida `DEVOLUCION` (7) se inserta al final, con la caja ya bloqueada.
- **Caja (Fase 9B):** abrir: 1 mes de hoy → 2 sucursal → candado del usuario. Salida: 1 mes de hoy → 2 sucursal → 3 caja propia `FOR UPDATE` → categoría y proveedor `FOR SHARE` → 8 candado del par (si trae proveedor y número) → 10 egreso (insert). Anular salida: 1 mes de la salida → 2 sucursal → 3 caja → 7 salida `FOR UPDATE` → 10 egreso `FOR UPDATE`. Cerrar: 2 sucursal → 3 caja `FOR UPDATE` (el estado se vuelve a leer con el bloqueo). Desactivar una sucursal (CFG-06) la toma `FOR UPDATE` y luego busca cajas abiertas (51140): una apertura en curso termina antes o falla con 51139.
- **Gasto manual (Fase 7, `egr.fn_gasto_registrar`/`fn_gasto_editar`/`fn_gasto_anular`):** 1 mes del gasto (y, al editar fecha, el de la fecha nueva) → 2 sucursal → categoría y proveedor `FOR SHARE` → 8 candado del par proveedor + número (si vienen los dos) → 10 egreso `FOR UPDATE` (el estado y los datos se vuelven a leer con el bloqueo: 51712, 51718). Cambiar solo la descripción o el comprobante no toma el mes (se permite con el mes cerrado).
- **Consumo interno (Fase 7, `egr.fn_consumo_registrar`/`fn_consumo_anular`):** 1 mes de hoy (al anular, también el del consumo) → 2 sucursal → atención y paciente `FOR KEY SHARE` → 8 consumo `FOR UPDATE` (al anular) → 9 artículos `FOR SHARE` y existencias `FOR UPDATE` → 10 egreso (insert, o `FOR UPDATE` al anular).

## 8. Reglas generales de datos

- **Nada se borra:** sin `DELETE` en la aplicación; los registros cambian de estado. Los movimientos de inventario, el historial del cierre y la bitácora son inmutables.
- Consultas siempre parametrizadas (Dapper). Nada de SQL concatenado.
- Las operaciones críticas (correlativos, inventario, costo promedio, caja, bloqueo de meses cerrados) viven en funciones PL/pgSQL que la API llama dentro de una transacción.
- **Rol de la API (Fase 10, V054):** `consultorio_api`, de permisos mínimos; las migraciones se aplican por el MCP con el rol dueño. Nace sin ingreso ni contraseña (los pone el usuario, `docs/produccion.md`).
  - Lee todas las tablas, ejecuta las funciones y usa las secuencias de los 9 esquemas. `INSERT` y `UPDATE` solo donde escriben las funciones (son `SECURITY INVOKER`). `DELETE` solo en las 7 tablas de `cli.fn_historial_eliminar`.
  - No puede crear ni alterar objetos, vaciar tablas, modificar la bitácora ni los movimientos, ni leer `public.schema_migrations`.
  - **Toda migración que cree una tabla, una secuencia o una escritura nueva lleva su `GRANT`** (también `USAGE` si crea un esquema). Lo comprueba `RolApiBaseTests`.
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
| 6 | `V006__seg_pantallas_y_permisos.sql` | 2 | `518d66a3…` |
| 7 | `V007__seg_usuarios.sql` | 2 | `f7edbac4…` |
| 8 | `V008__seg_roles_permisos_bitacora.sql` | 2 | `a1d8fe84…` |
| 9 | `V009__cfg_consultorio_completo.sql` | 3A | `6a012a65…` |
| 10 | `V010__cfg_tipos_documento_y_cai.sql` | 3A | `2b6975fa…` |
| 11 | `V011__cfg_parametros.sql` | 3A | `10a9187d…` |
| 12 | `V012__cfg_cierre_mes_estructura.sql` | 3A | `b5730094…` |
| 13 | `V013__cat_impuestos_servicios_articulos.sql` | 3B | `fead2fae…` |
| 14 | `V014__cat_medicos_y_usuario_medico.sql` | 3B | `7fea59e8…` |
| 15 | `V015__cat_formas_pago_gastos_proveedores.sql` | 3B | `ed771397…` |
| 16 | `V016__seg_habilitar_mantenimientos.sql` | 3B | `d628f9ed…` |
| 17 | `V017__cfg_agenda_dias.sql` | 4A | `0904fe89…` |
| 18 | `V018__pac_pacientes.sql` | 4A | `af34a448…` |
| 19 | `V019__pac_citas.sql` | 4A | `8aa05596…` |
| 20 | `V020__seg_habilitar_pacientes_agenda.sql` | 4A | `0b6d9329…` |
| 21 | `V021__cli_antecedentes_atencion.sql` | 4B | `84477d00…` |
| 22 | `V022__cli_recetas.sql` | 4B | `e482e230…` |
| 23 | `V023__cli_adjuntos.sql` | 4B | `a7558f54…` |
| 24 | `V024__cli_historial_impresiones.sql` | 4B | `35a3e672…` |
| 25 | `V025__seg_habilitar_expediente.sql` | 4B | `9c476cca…` |
| 26 | `V026__cli_firma_nota_consulta.sql` | 4B (revisión) | `7db782cd…` |
| 27 | `V027__cli_eliminar_historial_bitacora_impresion.sql` | 4B (revisión 2) | `7adb00cb…` |
| 28 | `V028__cfg_sucursales_sesion.sql` | 4C | `038ad848…` |
| 29 | `V029__cfg_cai_por_sucursal.sql` | 4C | `efb16141…` |
| 30 | `V030__pac_cli_sucursal.sql` | 4C | `481556e9…` |
| 31 | `V031__cfg_sucursal_estado_candado.sql` | 4C | `ebe91ccf…` |
| 32 | `V032__inv_existencias_movimientos_ajustes.sql` | 5A | `a5aa00ed…` |
| 33 | `V033__inv_compras_egreso.sql` | 5B | `17114599…` |
| 34 | `V034__egr_origen_documento.sql` | 6A | `7aaaf613…` |
| 35 | `V035__fac_documentos_emision.sql` | 6A | `ed080582…` |
| 36 | `V036__fac_emitir_tipos.sql` | 6A | `7b057a0d…` |
| 37 | `V037__fac_consulta_anulacion_carta.sql` | 6B | `5737ea32…` |
| 38 | `V038__egr_gastos_comprobantes.sql` | 7 | `36fdca59…` |
| 39 | `V039__egr_consumo_interno.sql` | 7 | `0484fc25…` |
| 40 | `V040__rep_ingresos_contador.sql` | 8A | `9e892ad7…` |
| 41 | `V041__rep_inventario_dashboard.sql` | 8B | `7d5ec311…` |
| 42 | `V042__inv_alerta_agotado_con_movimientos.sql` | 8B (revisión) | `8b1c39a7…` |
| 43 | `V043__cli_notas_constancias.sql` | 9A | `9439d84d…` |
| 44 | `V044__cli_encabezado_sucursal_emisora.sql` | 9A (revisión) | `ae7636f8…` |
| 45 | `V045__fac_caja.sql` | 9B | `8430c6fd…` |
| 46 | `V046__fac_caja_sin_caja.sql` | 9B | `d88291b0…` |
| 47 | `V047__fac_caja_limpieza_pruebas.sql` | 9B (revisión) | `1f357b1b…` |
| 48 | `V048__cfg_cierre_mes.sql` | 9C | `47f71002…` |
| 49 | `V049__egr_mes_cerrado_antes_del_primer_cierre.sql` | 9C | `8edae6ea…` |
| 50 | `V050__pac_paciente_estado.sql` | 9D | `04d1c681…` |
| 51 | `V051__cli_receta_paciente_inactivo.sql` | 9D | `05e542f6…` |
| 52 | `V052__cli_incapacidad_antecedente_paciente_inactivo.sql` | 9D | `90d80d67…` |
| 53 | `V053__fase10_excepciones_de_pruebas_y_login.sql` | 10B | `717be740…` |
| 54 | `V054__rol_consultorio_api.sql` | 10B | `57af9ec0…` |
| 55 | `V055__quitar_firmas_obsoletas.sql` | 10B | `60e68f69…` |
| 56 | `V056__rep_dashboard_graficas.sql` | Mejora del dashboard | `0f9d0fd8…` |

### `public`

- `schema_migrations (version PK, nombre, checksum char(64), fecha timestamptz)`.
- Extensiones: `plpgsql`, `unaccent`, `pg_trgm` y `btree_gist` (V019, para las restricciones de exclusión de `pac.cita`).

### `cfg`

| Objeto | Descripción |
|---|---|
| `cfg.fn_ahora() → timestamp(0)` | Hora local de Honduras. Única fuente de "ahora" |
| `cfg.fn_error(p_codigo, p_mensaje, p_tipo default null)` | Lanza un error de negocio 510xx–518xx; `p_tipo` va en `HINT` (§6). Rechaza códigos fuera de rango y tipos desconocidos |
| `cfg.consultorio` | Una sola fila (`uq_consultorio_unico` sobre `(true)`). Fase 1: `nombre`, `logo_login` + `logo_login_tipo_mime` (PNG/JPEG ≤ 512 KB), `color_primario` (`#1F5F8B`), `color_secundario` (`#2A9D8F`), auditoría. Colores `CHECK ~ '^#[0-9A-F]{6}$'` (mayúsculas). Fila inicial con nombre "Consultorio médico", que se cambia en CFG-01 (Fase 3) |
| `cfg.fn_consultorio_obtener_publico()` | Nombre, logo de login y colores, para el login sin token |

#### Fase 3A: datos del consultorio (V009)

| Objeto | Descripción |
|---|---|
| `cfg.consultorio` (columnas nuevas) | `direccion(300)`, `telefonos(100)` (un solo campo, F3-6), `correo(150)`, `rtn char(14)` opcional (`^[0-9]{14}$`, F3-5), `leyenda_factura(500)`, `leyenda_recibo(500)` (F3-7), `logo_factura` + `logo_factura_tipo_mime` (PNG/JPEG ≤ 512 KB) |
| `cfg.fn_colores_predeterminados()` | `#1F5F8B` y `#2A9D8F`. Única fuente; una prueba verifica que las constantes de la API coinciden |
| `cfg.fn_consultorio_json()`, `cfg.fn_consultorio_obtener()` | Datos para CFG-01 (la foto de bitácora lleva los logos como `{tipo, bytes}`, sin la imagen) |
| `cfg.fn_consultorio_bloquear()` | `FOR UPDATE` de la fila; devuelve la foto `antes` |
| `cfg.fn_consultorio_editar(...)` | 51101, 51102. Bitácora CFG-01 `EDITAR` |
| `cfg.fn_consultorio_logo_guardar(p_tipo, p_logo, p_mime, ...)` | `LOGIN` o `FACTURA`; `null` quita el logo. 51103 |
| `cfg.fn_consultorio_colores_guardar(...)`, `cfg.fn_consultorio_colores_restaurar(...)` | Guardan en mayúsculas. 51104. Bitácora `EDITAR` con `cambio = 'COLORES'` |

#### Fase 3A: tipos de documento y CAI (V010)

| Objeto | Descripción |
|---|---|
| `cfg.tipo_documento` | `codigo` `FACTURA` \| `RECIBO`, `nombre`, `es_fiscal`, `prefijo`, `digitos`, `numero_siguiente`. La factura no tiene numeración propia (la da el CAI); el recibo sí (`CHECK`). Seed: Factura (fiscal) y Recibo interno (`RI-`, 6 dígitos, siguiente 1). No se desactivan (F3-8) |
| `cfg.tipo_documento_cambio` | Historia de cambios del recibo: `campo` `PREFIJO` \| `NUMERO_SIGUIENTE`, valor anterior y nuevo, fecha y usuario. Para explicar saltos en el reporte de recibos |
| `cfg.cai` | `cai char(37)` en mayúsculas (`uq_cai_cai`), `establecimiento char(3)`, `punto_emision char(3)`, `tipo char(2)`, `rango_inicial`, `rango_final`, `numero_siguiente` (entre el inicial y final + 1), `fecha_limite date`, `activo`, `facturas_emitidas` (lo incrementa la Fase 6). Un solo CAI activo por tipo de documento (`uq_cai_activo`) |
| `cfg.fn_numero_sar(est, punto, tipo, numero)` | `000-001-01-00000001` |
| `cfg.fn_numero_recibo(prefijo, digitos, numero)` | `RI-000001` |
| `cfg.fn_tipo_documento_listar()` | Con `proximo_numero` tal como se imprimirá (null: factura sin CAI activo con números) |
| `cfg.fn_tipo_documento_editar(...)` | `FOR UPDATE`. 51110 a 51114. El correlativo del recibo solo sube; cada cambio va a `tipo_documento_cambio` y a la bitácora CFG-03 |
| `cfg.fn_cai_listar(p_limite)` | Historial con `numero_desde`, `numero_hasta` y `total_filas` |
| `cfg.fn_cai_validar(...)` | 51105 a 51109, 51115 (rangos que se cruzan con el mismo establecimiento, punto y tipo, F3-2) y 51116 |
| `cfg.fn_cai_crear(...) → integer` | Bloquea el tipo de documento, desactiva el CAI anterior y deja el nuevo activo con el siguiente = inicial. Bitácora CFG-02 `CREAR` |
| `cfg.fn_cai_corregir(...)` | Solo el activo (51118) y sin facturas (51119). Bitácora CFG-02 `EDITAR` |

#### Fase 3A: parámetros generales (V011)

| Objeto | Descripción |
|---|---|
| `cfg.parametro` | `codigo` (PK), `grupo`, `nombre`, `descripcion`, `tipo` `OPCION` \| `ENTERO` \| `HORA`, `opciones[]`, `minimo`, `maximo`, `valor` (texto), `orden` |
| Seeds | `FACTURAR_SIN_STOCK = ADVERTIR` (ADVERTIR/BLOQUEAR), `MOSTRAR_LOGO_FACTURA = NO`, `RECIBO_CALCULA_ISV = SI`, `CAJA_OBLIGATORIA = NO`, `CAI_ALERTA_DIAS = 30` (1–365), `CAI_ALERTA_NUMEROS = 50` (1–1 000 000), `AGENDA_HORA_INICIO = 08:00`, `AGENDA_HORA_FIN = 17:00`, `CITA_DURACION_MINUTOS = 30` (5–240) |
| `cfg.fn_parametro_listar()`, `cfg.fn_parametro_valor(p_codigo)` | Lectura; `fn_parametro_valor` lanza 51120 si no existe |
| `cfg.fn_parametro_normalizar(...)` | Valida y normaliza según el tipo (51121) |
| `cfg.fn_parametros_guardar(p_parametros jsonb, ...)` | Guarda varios juntos; 51122 si la agenda empieza después de terminar. La bitácora CFG-04 lleva solo los que cambiaron |
| `seg.pantalla` | V011 habilita CFG-01 a CFG-04 |
| `cfg.parametro.multiple` (V017) | Solo `OPCION`: el valor es una lista de opciones separadas por coma, en el orden de `opciones` (`ck_parametro_multiple`) |
| Seed `AGENDA_DIAS` (V017) | `OPCION` múltiple `LU,MA,MI,JU,VI,SA,DO`; valor inicial `LU,MA,MI,JU,VI,SA` (F4A-9) |
| `cfg.fn_parametro_normalizar` (V017) | Reemplazada: el `OPCION` múltiple quita repetidos, ordena y exige al menos una opción válida (51121) |
| `cfg.fn_dia_codigo(p_fecha)`, `cfg.fn_dia_nombre(p_fecha)` | `LU` … `DO` y `lunes` … `domingo` (`IMMUTABLE`) |
| `cfg.fn_agenda_atiende(p_fecha) → boolean` | ¿El día está en `AGENDA_DIAS`? |

#### Fase 3A: cierre de mes, estructura (V012)

| Objeto | Descripción |
|---|---|
| `cfg.cierre_mes` | `anio`, `mes` (únicos juntos), `estado` `CERRADO` \| `REABIERTO`, `version`, fecha y usuario de cierre y de reapertura. La pantalla CFG-05 llegó en la Fase 9C (V048, abajo) |
| `cfg.fn_periodo_clave(p_fecha) → integer` | `yyyymm` |
| `cfg.fn_periodo_verificar_abierto(p_fecha)` | `pg_advisory_xact_lock_shared(hashtext('cfg.cierre_mes'), yyyymm)` (nivel 1 del orden de bloqueos) y 51123 si el mes está cerrado. Toda operación fechada (fac, caja, inv, egr) la llama primero. **V048:** también 51123 si el mes es anterior al primer mes con fila en `cfg.cierre_mes` |

#### Fase 9C: cierre de mes, CFG-05 (V048)

Especificación §4.2 y §10.4. **Decisiones del usuario (2026-12-12):** el primer mes que se cierra es el más antiguo con operaciones (documentos, cajas, salidas de caja, movimientos de inventario, ajustes, compras, egresos o consumos; sin operaciones, el mes anterior al de hoy) y después siempre el siguiente al último cerrado; los meses anteriores al primer cierre quedan cerrados; una caja abierta no impide cerrar, pero la vista previa y la confirmación advierten las cajas abiertas y las existencias negativas; REP-03 se calcula en vivo y avisa que la foto oficial está en CFG-05; el cierre es general para toda la empresa.

| Objeto | Descripción |
|---|---|
| `cfg.cierre_mes_historial` | Una fila por acción: `accion` `CIERRE` (con `foto` jsonb, sin motivo) o `REAPERTURA` (con `motivo` hasta 500, sin foto), `version`, `fecha` (`cfg.fn_ahora()`), `usuario_id`. `ix_cierre_mes_historial_mes` |
| `cfg.fn_cierre_mes_proteger()` | Triggers de fila (`UPDATE`/`DELETE`) y de `TRUNCATE` en `cfg.cierre_mes` y `cfg.cierre_mes_historial` → 51145. En `cfg.cierre_mes` se permite `UPDATE` sin cambiar `cierre_mes_id`, `anio` ni `mes`. El historial no cambia. **Excepción autorizada por el usuario (a revisar en la Fase 10):** `DELETE` con `cfg.limpiando_pruebas_concurrencia = 'si'` puesta con `set_config(…, true)` en la propia transacción y solo de filas con `anio = 2000`: la limpieza de `CierreMesConcurrenciaTests`. Ninguna función de la aplicación pone esa variable |
| `cfg.fn_mes_de_clave(yyyymm) → date` | Primer día del mes |
| `cfg.fn_mes_primera_operacion() → date` | Mes más antiguo con operaciones (ver arriba); sin operaciones, el mes anterior al de hoy |
| `cfg.fn_mes_siguiente_cierre() → date` | Primer mes no `CERRADO` desde el inicio (la fila más antigua de `cfg.cierre_mes` o, sin filas, el mes de la primera operación) |
| `cfg.fn_mes_ultimo_cerrado() → date` | El mes anterior al siguiente por cerrar, si hay alguna fila; si no, null. `GET /api/sistema/fecha` lo devuelve como `ultimoMesCerrado` (`yyyy-MM`) |
| `cfg.fn_cierre_avisos(p_mes) → jsonb` | `{cajasAbiertas: [{cajaSesionId, usuario, sucursal, fechaApertura}], existenciasNegativas: [{articuloId, codigo, articulo, sucursal, cantidad}]}`. Cajas `ABIERTA` abiertas antes del fin del mes y existencias < 0. No impiden cerrar |
| `cfg.fn_cierre_estado() → jsonb` | CFG-05 · `VER`: `{hoy, ultimoCerrado 'yyyy-MM', siguiente {anio, mes}, puedeCerrar, motivoNoCierra, reabrible {anio, mes, version}, vistaPrevia (rep.fn_utilidad_mes_json si se puede cerrar), avisos}` |
| `cfg.fn_cierre_mes_validar(anio, mes) → date` | 51147 si el mes no es válido |
| `cfg.fn_mes_cerrar(p_anio, p_mes, p_usuario_accion_id, p_direccion_ip) → integer` | CFG-05 · `EDITAR`. Candado de acción `pg_advisory_xact_lock(hashtext('cfg.cierre_mes_accion'), 0)` → 51147 → 51141 si no es el siguiente → 51142 si no ha terminado → candado **exclusivo** del mes (espera a las operaciones en curso) → foto `rep.fn_utilidad_mes_json` y avisos → `cfg.cierre_mes` `CERRADO` (nueva, o versión + 1 si estaba reabierto) → historial `CIERRE` → bitácora CFG-05 `EDITAR` con `{mes, version, historialId, cajasAbiertas, existenciasNegativas}` (conteos). Devuelve el id del historial |
| `cfg.fn_mes_reabrir(p_anio, p_mes, p_motivo, p_usuario_accion_id, p_direccion_ip) → integer` | CFG-05 · `ANULAR`. 51143 motivo (1 a 500) → candado de acción → 51144 si no es el último cerrado (o no hay ninguno) → candado exclusivo del mes → `REABIERTO` con fecha, usuario y motivo → historial `REAPERTURA` → bitácora CFG-05 `ANULAR`. Las fotos anteriores no cambian; al volver a cerrar hay versión y foto nuevas |
| `cfg.fn_cierre_historial_listar(p_limite)` | CFG-05 · `VER`: acciones, la más reciente primero, con `total_filas` (listado con tope) |
| `cfg.fn_cierre_foto(p_historial_id) → jsonb` | `{cierreMesHistorialId, anio, mes, version, fecha, usuario, foto}`; 51146 (`NO_ENCONTRADO`) si no es un `CIERRE` |
| `seg.pantalla` | V048 habilita CFG-05: desde la 9C todas las pantallas están habilitadas |

V049 reemplaza `egr.fn_mes_cerrado` (ayuda "mes cerrado" de EGR-01) con la misma regla: también los meses anteriores al primer cierre.

#### Fase 3B: textos (V013)

| Objeto | Descripción |
|---|---|
| `cfg.fn_texto_clave(text) → text` | `IMMUTABLE`: minúsculas, sin tildes (`unaccent` con diccionario explícito) y espacios simples. Base de los índices únicos de nombres (F3B-8) |
| `cfg.fn_texto_contiene(p_campos, p_texto) → boolean` | Búsqueda de los listados con `strpos` sobre las claves (sin comodines de `LIKE`); texto vacío = todo |

### `cat` (Fase 3B)

Reglas comunes:
- Nombres únicos con `uq_<tabla>_nombre` sobre `cfg.fn_texto_clave(nombre)`, también contra los inactivos. Las funciones validan antes (51203) y el índice cubre dos altas simultáneas (23505, con mensaje en el middleware).
- Cada catálogo tiene `fn_<x>_json` (foto para la bitácora), `fn_<x>_listar(p_texto, p_activo, p_limite, p_id default null)` con `total_filas` (con `p_id`, un solo registro con las mismas columnas), `fn_<x>_crear`, `fn_<x>_editar` y `fn_<x>_cambiar_estado`. Bitácora `MNT-0X` con `CREAR`, `EDITAR`, `ACTIVAR` o `DESACTIVAR` y `{antes, despues}`; editar sin cambios no registra nada.
- Activar o desactivar es la acción `EDITAR` de la pantalla.

| Objeto | Descripción |
|---|---|
| `cat.impuesto` (V013) | `codigo` `EXENTO` \| `ISV15` \| `ISV18` (decide la columna de los totales, F3B-4), `nombre`, `porcentaje numeric(5,2)` (Exento = 0; ISV > 0 y ≤ 100, `CHECK`), `orden`. **Sin `activo`: no se crean ni se desactivan.** Seed: Exento 0, ISV 15 % 15, ISV 18 % 18 |
| `cat.fn_impuesto_listar()`, `cat.fn_impuesto_editar(...)` | Nombre y porcentaje, `FOR UPDATE`. 51201, 51202, 51203, 51204, 51205 |
| `cat.fn_impuesto_verificar(p_impuesto_id)` | `FOR SHARE`; 51201 |
| `cat.categoria_articulo` (V013) | `nombre`, `activo`. El listado trae `articulos_activos` |
| `cat.fn_categoria_articulo_cambiar_estado(...)` | `FOR UPDATE` de la categoría; 51207 si tiene artículos activos |
| `cat.fn_categoria_articulo_verificar(p_id, p_debe_estar_activa)` | `FOR SHARE`; 51206, 51210 |
| `cat.servicio` (V013) | `nombre`, `precio numeric(14,2) > 0` (sin ISV), `impuesto_id`, `activo`. **Sin columnas de inventario:** nunca lo controla. 51208, 51209 |
| `cat.articulo` (V013) | `codigo varchar(30)` opcional (`uq_articulo_codigo` sobre `lower(codigo)`), `nombre`, `presentacion varchar(50)` opcional, `categoria_articulo_id`, `impuesto_id`, `precio > 0`, `costo_promedio numeric(18,6) ≥ 0`, `controla_inventario`, `existencia_minima integer ≥ 0` (0 si no controla, `CHECK`), `activo`. **La existencia no está aquí** (Fase 5) |
| `cat.fn_articulo_tiene_movimientos(p_articulo_id)` | Hoy devuelve `false`. **La Fase 5 la reemplaza** para consultar `inv.movimiento` |
| `cat.fn_articulo_listar(p_texto, p_categoria_articulo_id, p_activo, p_limite, p_id)` | Busca por código, nombre o presentación; trae `categoria_activa` y `tiene_movimientos` |
| `cat.fn_articulo_crear/editar/cambiar_estado` | Orden de bloqueos: categoría (`FOR SHARE`) → artículo (`FOR UPDATE`). Un artículo activo solo está en una categoría activa (51210). Costo y control de inventario solo sin movimientos (51214). 51211, 51212, 51213, 51215 |
| `cat.medico` (V014) | `titulo` opcional (Dr., Dra.), `nombre`, `especialidad`, `numero_colegiacion` opcional (`uq_medico_numero_colegiacion` sobre `lower(...)`), `telefono`, `firma` y `sello` (`bytea` + `tipo_mime`, PNG/JPEG ≤ 512 KB, `CHECK`), `activo` |
| `cat.fn_medico_nombre_mostrar(titulo, nombre)` | "Dra. Ana López", como se imprime |
| `cat.fn_medico_listar(...)` | Sin las imágenes (`tiene_firma`, `tiene_sello`) y con el usuario ligado |
| `cat.fn_medico_imagenes(p_id)`, `cat.fn_medico_imagen_guardar(p_id, p_tipo, p_imagen, p_tipo_mime, ...)` | `FIRMA` \| `SELLO`; `null` quita. 51218. La bitácora guarda `{tipo, bytes}`, nunca la imagen |
| `cat.forma_pago` (V015) | `nombre`, `es_efectivo` (una sola: `uq_forma_pago_efectivo`), `activo`; `CHECK (NOT es_efectivo OR activo)`. Seed: Efectivo (`es_efectivo`), Tarjeta, Transferencia |
| `cat.fn_forma_pago_crear/editar/cambiar_estado` | Las nuevas nunca son de efectivo; editar cambia solo el nombre. Estado: bloquea todas las formas (`FOR UPDATE` por id); 51219, 51220 (efectivo), 51221 (al menos una activa) |
| `cat.categoria_gasto` (V015) | `codigo` (`COMPRAS` \| `CONSUMO` solo en las de sistema), `nombre`, `es_sistema`, `activo`; `CHECK`: las de sistema siempre activas. Seed: Compras de insumos, Consumo de insumos |
| `cat.fn_categoria_gasto_bloquear_editable(p_id)` | 51222; 51223 si es de sistema (no se edita ni se desactiva) |
| `cat.proveedor` (V015) | `nombre` único, `rtn char(14)` opcional (`^[0-9]{14}$`, `uq_proveedor_rtn`), `telefono`, `contacto`, `activo`. Búsqueda por nombre, RTN o contacto. 51224, 51225, 51226 |

#### Fase 3B: usuario ligado a un médico (V014)

| Objeto | Descripción |
|---|---|
| `seg.usuario.medico_id` | FK a `cat.medico`. `uq_usuario_medico_id` (parcial): un médico, un solo usuario |
| `seg.fn_usuario_json` | Ahora incluye `medicoId` y `medico` |
| `seg.fn_usuario_medico_ligar(p_usuario_id, p_medico_id, ...) → integer` | `null` desliga. Usuario `FOR UPDATE`, médico `FOR SHARE`. 51003, 51216, 51011 (médico inactivo), 51012 (ya ligado a otro). Bitácora SEG-02 `EDITAR` con `cambio = 'MEDICO'`. Devuelve el usuario para encadenarla con `fn_usuario_crear` en **una sola sentencia** (crear y ligar es todo o nada); al editar, la API la llama en la misma sentencia después de `fn_usuario_editar` |
| `seg.fn_usuario_medico_listar()` | Vínculos usuario → médico (columna "Médico" de SEG-02) |
| `seg.pantalla` | V016 habilita MNT-01 a MNT-08 |

Desactivar un médico no quita su vínculo con el usuario (F3B-1).

### `pac` (Fase 4A)

No aplica el bloqueo por mes cerrado (D7). Bitácora `PAC-01` (`CREAR`, `EDITAR`) y `PAC-02` (`CREAR`, `REPROGRAMAR`, `EDITAR`, `CANCELAR`, `ATENDER`) con `{antes, despues}`; editar sin cambios no registra nada.

| Objeto | Descripción |
|---|---|
| `pac.paciente` (V018) | `tipo_identificacion` `IDENTIDAD` \| `PASAPORTE` y `numero_identificacion`, opcionales y juntos (`ck_paciente_identificacion`: identidad 13 dígitos sin guiones; pasaporte `[A-Z0-9]{1,20}`), únicos por tipo (`uq_paciente_identificacion`). `nombres`, `apellidos`, `fecha_nacimiento` (≥ 1900), `sexo` `F` \| `M`, `tipo_sangre` opcional (8 valores), `telefono`, `correo`, `direccion`, `contacto_emergencia_nombre` y `_telefono`, `rtn char(14)` opcional **no único** (F4A-4). **Sin `activo`: no se desactivan** (F4A-5) |
| Índices de `pac.paciente` | `ix_paciente_nombre_completo` (GIN `gin_trgm_ops` sobre `fn_texto_clave(nombres ‖ ' ' ‖ apellidos)`) y `ix_paciente_duplicado` (`fn_texto_clave(nombres)`, `fn_texto_clave(apellidos)`, `fecha_nacimiento`) |
| `pac.fn_identificacion_normalizar(p_tipo, p_numero)` | Sin espacios ni guiones, pasaporte en mayúsculas; `NULL` si no hay identificación. 51302 |
| `pac.fn_identificacion_mostrar(p_tipo, p_numero)` | Identidad `0801-1990-12345`; pasaporte tal cual |
| `pac.fn_paciente_listar(p_texto, p_limite, p_id default null)` | Búsqueda rápida: cada palabra dentro del nombre completo (sin mayúsculas ni tildes, `LIKE ALL`), o la identificación desde el inicio (con o sin guiones), o el teléfono (4 dígitos o más). Trae `identificacion` para mostrar y `total_filas` |
| `pac.fn_paciente_validar(...)` | 51302, 51303, 51305, 51306, 51307, 51308 (identificación repetida). Con `p_confirmar_duplicado = false`, si hay pacientes con los mismos nombres, apellidos y fecha de nacimiento (claves de texto), lanza **51304 `CONFIRMAR:DUPLICADO` (409)** con su nombre, número y identificación (F4A-2) |
| `pac.fn_paciente_crear/editar(..., p_confirmar_duplicado, ...)` | Normalizan espacios, correo en minúsculas, tipo de sangre en mayúsculas. Editar: `FOR UPDATE`, 51301 |
| `pac.cita` (V019) | `paciente_id`, `medico_id`, `inicio` y `fin` `timestamp(0)` (hora de Honduras; el mismo día, de 5 a 240 minutos, `ck_cita_horas`), `motivo` opcional, `estado` `PROGRAMADA` \| `ATENDIDA` \| `CANCELADA`, `motivo_cancelacion` (obligatorio si y solo si cancelada, `ck_cita_cancelacion`) |
| `ex_cita_medico`, `ex_cita_paciente` | `EXCLUDE USING gist (medico_id/paciente_id WITH =, tsrange(inicio, fin) WITH &&) WHERE estado = 'PROGRAMADA'`. Garantizan que dos programadas no se crucen aunque lleguen al mismo tiempo: la segunda transacción espera a la primera y, si esta se confirma, falla (23P01) |
| `pac.fn_cita_listar(p_desde, p_hasta, p_medico_id, p_paciente_id, p_estado, p_limite, p_id default null)` | Citas que empiezan en el rango, con nombre e identificación del paciente y nombre del médico |
| `pac.fn_cita_validar(p_cita_id, p_paciente_id, p_medico_id, p_inicio, p_duracion_minutos) → fin` | 51301, 51311 (médico inexistente o inactivo), 51312, 51313 (duración), 51314 (en el pasado, `cfg.fn_ahora()`), 51315 (día fuera de `AGENDA_DIAS`), 51316 (fuera de `AGENDA_HORA_INICIO`–`AGENDA_HORA_FIN`), 51317 (cruce con el médico), 51318 (cruce con el paciente) |
| `pac.fn_cita_error_cruce(p_restriccion)` | Traduce el 23P01 de `ex_cita_medico`/`ex_cita_paciente` a 51317/51318 (lo atrapan crear y reprogramar) |
| `pac.fn_cita_crear(...)` | Inicio truncado al minuto; valida y luego inserta |
| `pac.fn_cita_bloquear_programada(p_id)` | `FOR UPDATE`; 51310 (no existe), 51319 (ya no está programada: atendida o cancelada no cambian, F4A-8) |
| `pac.fn_cita_reprogramar(p_id, p_medico_id, p_inicio, p_duracion_minutos, p_motivo, ...)` | Si cambia el médico, el inicio o la duración, valida como una cita nueva (sin cruzarse consigo misma; bitácora `REPROGRAMAR`). Si solo cambia el motivo, no valida el horario (bitácora `EDITAR`). El paciente no cambia |
| `pac.fn_cita_cancelar(p_id, p_motivo, ...)` | 51320 sin motivo |
| `pac.fn_cita_atender(p_id, ...)` | 51321 si la cita es de un día futuro |
| `seg.pantalla` | V020 habilita PAC-01 y PAC-02 |

#### Fase 9D: estado del paciente (V050 a V052)

Reemplaza la decisión F4A-5 ("los pacientes no se desactivan"). Bitácora `PAC-01` `DESACTIVAR` / `ACTIVAR` con `{activo, motivo}`.

| Objeto | Descripción |
|---|---|
| `pac.paciente` (columnas nuevas) | `activo` (por omisión `true`), `fecha_estado`, `usuario_estado_id`, `motivo_estado(500)`: el último cambio de estado, los tres juntos o ninguno (`ck_paciente_estado`) |
| `pac.fn_paciente_buscar(p_texto, p_limite, p_id, p_activo)` | La búsqueda de `fn_paciente_listar` con los datos del estado y el filtro `p_activo` (`true` activos, `false` inactivos, `NULL` todos). `pac.fn_paciente_listar` queda **sin uso**: cambiar su resultado exigía borrarla |
| `pac.fn_paciente_cambiar_estado(p_id, p_activo, p_motivo, p_usuario_accion_id, p_direccion_ip)` | Paciente `FOR UPDATE`; 51322, 51301, 51325. Al desactivar, 51323 si tiene citas `PROGRAMADA` con inicio posterior a `cfg.fn_ahora()` |
| `pac.fn_paciente_verificar_activo()` y sus triggers `BEFORE INSERT` | `tg_cita_paciente_activo` (`pac.cita`), `tg_atencion_paciente_activo` (`cli.atencion`), `tg_documento_paciente_activo` (`fac.documento`) y `tg_consumo_paciente_activo` (`egr.consumo`): llaman a `pac.fn_paciente_exigir_activo`. Lo ya registrado se sigue editando, anulando e imprimiendo |
| `pac.fn_paciente_exigir_activo(p_paciente_id)` (V051) | Paciente `FOR KEY SHARE` y 51324 si está inactivo |
| `cli.fn_receta_verificar_paciente_activo()` y `tg_receta_paciente_activo` (V051) | `BEFORE INSERT` en `cli.receta`: la receta no guarda el paciente, lo toma de su atención. Ver, imprimir y anular recetas existentes no cambia |
| `tg_antecedente_paciente_activo` (`cli.antecedente`) y `tg_incapacidad_paciente_activo` (`cli.constancia`, solo `WHEN tipo = 'INCAPACIDAD'`) (V052) | `BEFORE INSERT` con `pac.fn_paciente_verificar_activo`. Las notas aclaratorias y las constancias comunes se permiten; editar o marcar como no vigente un antecedente y anular una incapacidad no cambia |

### `cli` (Fase 4B)

No aplica el bloqueo por mes cerrado (F4B-10). Nada se borra: los antecedentes se marcan no vigentes, las recetas y los adjuntos se anulan con motivo y las atenciones no se anulan (F4B-4). **Única excepción:** `cli.fn_historial_eliminar` (CLI-05 · `ELIMINAR`, V027). Bitácora: `CLI-01` (`CREAR`, `EDITAR`), `CLI-02` (`CREAR`, `EDITAR`, `IMPRIMIR`), `CLI-03` (`CREAR`, `ANULAR`, `IMPRIMIR`), `CLI-04` (`CREAR`, `ANULAR`, `DESCARGAR`, `VER`) y `CLI-05` (`IMPRIMIR` con `{desde, hasta}` y `ELIMINAR`, sobre `pac.paciente`).

**Bitácora sin contenido clínico (V027):** `fn_antecedente_json` → `{pacienteId, vigente}`, `fn_atencion_json` → `{pacienteId, medicoId, citaId}`, `fn_receta_json` → `{numero, atencionId, estado, motivoAnulacion}`, `fn_adjunto_json` → `{pacienteId, atencionId, estado, motivoAnulacion}`. Para saber si una edición cambió algo se comparan `fn_antecedente_contenido` y `fn_atencion_contenido` (la fila sin auditoría), que no se guardan. Antes de V027 quedaron 6 entradas con contenido clínico (antecedente `CREAR` ×2, atención `CREAR` ×1, receta `CREAR` ×1 con líneas, adjunto `CREAR` ×1 y `DESCARGAR` ×1 con el nombre del archivo); la bitácora es inmutable y se conservan.

| Objeto | Descripción |
|---|---|
| `seg.fn_usuario_es_administrador(p_usuario_id)` (V021) | ¿El usuario tiene el rol de sistema activo? Lo usan editar atención y su `puede_editar` |
| `cli.antecedente` (V021) | `tipo` `ALERGIA` \| `CRONICA` \| `CIRUGIA` \| `MEDICAMENTO`, `descripcion(300)`, `notas(500)`, `vigente`, auditoría |
| `cli.fn_antecedente_listar(p_paciente_id, p_id default null)`, `_crear`, `_editar` | Validan con `cli.fn_antecedente_validar` (51402, 51403). Crear 51301; editar 51401 y registra solo si hubo cambios |
| `cli.signo_vital` (V021) | **Única fuente de los rangos de captura (F4B-2):** `codigo` (= columna de `cli.atencion`), `nombre`, `unidad`, `minimo`, `maximo`, `decimales`, `orden`. 9 filas: presión sistólica 40–300 y diastólica 20–200, FC 20–250, FR 5–80, temperatura 30–45 (1 decimal), peso 0.5–400 (2), talla 30–250 (1), saturación 50–100, glucosa capilar 10–1000. La API los entrega en `GET /api/cli/atenciones/opciones` y el frontend valida con ellos |
| `cli.fn_signos_validar(jsonb)`, `cli.fn_signo(jsonb, codigo)` | 51405 (no es número, fuera de rango o con más decimales), 51413 (presión incompleta) |
| `cli.atencion` (V021) | `paciente_id`, `medico_id`, `cita_id` opcional y único (`uq_atencion_cita`), `fecha` (`cfg.fn_ahora()`), `motivo(1000)` obligatorio, los 9 signos, `imc numeric(5,1)` **generada** (`peso / (talla/100)²`), `examen(4000)`, `diagnostico(1000)` (CIE-10 en texto libre), `tratamiento(4000)`, auditoría. `ck_atencion_presion`: sistólica y diastólica juntas |
| `cli.fn_atencion_signos(id)` | Signos tomados `[{codigo, nombre, valor, unidad}]` con el IMC al final (impresiones) |
| `cli.fn_atencion_listar(p_paciente_id, p_limite, p_id, p_usuario_id)` | Más reciente primero; `puede_editar` = es de hoy y el usuario es su médico o administrador |
| `cli.fn_atencion_crear(p_paciente_id, p_medico_id, p_cita_id, p_motivo, p_signos, p_examen, p_diagnostico, p_tratamiento, ...)` | Orden: bloquea la cita (`pac.fn_cita_bloquear_programada`: 51310/51319), 51408 cita de otro paciente, 51301, médico ligado fijo (51407 si se pide otro), 51406 médico faltante o inactivo, validaciones (51409, 51405, 51413), `pac.fn_cita_atender` (51321 día futuro) e inserción. Todo en la misma transacción (F4B-1) |
| `cli.fn_atencion_editar(p_id, ...)` | `FOR UPDATE`; 51410, 51411 (no es del mismo día), 51412 `NO_AUTORIZADO` (ni su médico ni administrador). Paciente, médico y cita no cambian |
| `cli.receta` + `cli.receta_linea` (V022) | `numero` por `cli.receta_numero_seq` (único; puede tener huecos), `atencion_id`, `fecha`, `estado` `VIGENTE` \| `ANULADA` con motivo, fecha y usuario (`ck_receta_anulacion`). Línea: `orden`, `articulo_id` opcional, `medicamento(200)`, `presentacion(100)`, `indicaciones(500)`, `duracion(100)`, `cantidad` 1–9999 opcional |
| Triggers `tg_receta_proteger`, `tg_receta_linea_proteger` | `cli.fn_receta_proteger`: solo se permite pasar de `VIGENTE` a `ANULADA`; cualquier otro cambio o borrado (y todo cambio en las líneas) da 51427. Excepción (V027): el borrado se permite cuando `cli.eliminando_historial` = `si`, que fija solo `fn_historial_eliminar` en su transacción |
| `cli.fn_receta_crear(p_atencion_id, p_lineas jsonb, ...)` | 51410, 51420 sin líneas, 51421 sin medicamento o texto largo, 51422 artículo inexistente o inactivo, 51423 sin indicaciones, 51429 cantidad. Con artículo, **copia su nombre y presentación** (F4B-3) |
| `cli.fn_receta_anular(p_id, p_motivo, ...)`, `cli.fn_receta_listar(p_paciente_id, p_atencion_id, p_limite, p_id)` | 51424, 51425, 51426 |
| `cli.adjunto` (V023) | Solo metadatos (F4B-11): `paciente_id`, `atencion_id` opcional, `nombre_archivo(255)`, `tipo_mime` PDF/JPEG/PNG, `tamano_bytes` 1–10 485 760, `clave` única en el almacén, `descripcion(300)`, `estado` `VIGENTE` \| `ANULADO` con motivo |
| `cli.fn_adjunto_crear(...)`, `_anular`, `_listar` (sin la clave), `_descargar(p_id, ...)` | 51301, 51431 atención de otro paciente, 51432 tipo o nombre, 51433 tamaño; anular 51430, 51434, 51435. Descargar devuelve la clave y **registra cada descarga** (F4B-9); un anulado también se descarga |
| `cli.fn_adjunto_abrir(p_id, p_accion, ...)` (V027) | `p_accion` `DESCARGAR` \| `VER`: registra la acción en la bitácora (CLI-04) y devuelve clave, nombre, tipo y tamaño. `fn_adjunto_descargar` la llama con `DESCARGAR` |
| `cli.fn_historial_eliminar(p_paciente_id, p_motivo, p_nombre, ...)` (V027) | **Borrado real** (CLI-05 · `ELIMINAR`). 51301, 51441 motivo obligatorio (≤ 500), 51442 el nombre no coincide (`cfg.fn_texto_clave` de nombres + apellidos). Bloquea el paciente y sus atenciones `FOR UPDATE`; borra líneas de receta, recetas, adjuntos, atenciones y antecedentes (desde V043 también notas aclaratorias y constancias); registra `{motivo, borrados:{antecedentes, atenciones, recetas, lineasReceta, adjuntos, notas, constancias}}` sin contenido; devuelve los conteos y las `claves` de los archivos, que la API borra del almacén después de confirmar. No toca paciente, citas (la atendida queda sin atención ligada) ni nada fiscal o de inventario |
| `cli.fn_historial_listar(p_paciente_id, p_desde, p_hasta, p_limite)` (V024) | Eventos `ATENCION` y `RECETA` del rango, más reciente primero, con `total_filas`. Las fases 6, 7 y 9 agregan facturas, pagos, insumos, notas y constancias (V043: `NOTA`, con la atención como referencia, y `CONSTANCIA`) |
| `cli.fn_encabezado_impresion()`, `fn_paciente_impresion` (sin RTN), `fn_medico_impresion(id, p_firma)`, `fn_alergias`, `fn_atencion_impresion` | Piezas de las impresiones. Encabezado: nombre, dirección, teléfonos, correo, **logo del login** y colores (F4B-6). `fn_atencion_impresion` trae `notas` (desde V043: `{fecha, texto, autor}` por fecha) |
| `cli.fn_receta_imprimir(p_id, ...)` | IMP-01: 51424, 51428 (anulada no se imprime). Médico con firma (F4B-7) |
| `cli.fn_atencion_imprimir(p_id, ...)` | IMP-02: paciente, alergias vigentes, atención, `medico` **con firma** (V026), y desde V027 `recetas` (todas por número: `{numero, estado, motivoAnulacion, lineas}`, líneas solo de las vigentes) y `adjuntos` (solo vigentes: `{nombreArchivo, tipoMime, fecha}`). "Solo la nota" es del frontend |
| `cli.fn_expediente_imprimir(p_paciente_id, p_desde, p_hasta, ...)` | IMP-03: 51301, 51440 (rango inválido). Antecedentes, atenciones del rango con sus recetas y notas, y adjuntos; desde V043 también `constancias` del rango (una línea cada una, las anuladas con su motivo). Sin montos |
| `seg.pantalla` | V025 habilita CLI-01 a CLI-05 |

Almacén de adjuntos: `IAlmacenArchivos` en la API. `Almacenes.Crear` elige al arrancar: **Cloudflare R2** (`AlmacenR2`, bucket privado, API S3 con `AWSSDK.S3`) si están las cuatro variables `Almacen__R2__CuentaId`, `Almacen__R2__Bucket`, `Almacen__R2__AccessKeyId` y `Almacen__R2__SecretAccessKey`; si no hay ninguna, la carpeta local (`AlmacenLocal`, `Almacen:Ruta`, por omisión `almacen/`, ignorada por Git); si faltan algunas o la cuenta no es válida, la API no arranca y el mensaje nombra las variables, nunca sus valores. En R2 una clave nunca se sobrescribe (`If-None-Match: *`), no hay enlaces públicos ni prefirmados y el log solo muestra el bucket. Claves `adjuntos/yyyy/MM/<guid>.<pdf|jpg|png>`, generadas y validadas por la API. La API reconoce el tipo por el contenido (no por el nombre), guarda el archivo antes de registrarlo y lo descarta si el registro falla.

#### Fase 9A: notas aclaratorias, constancias e incapacidades (V043)

Sin bloqueo por mes cerrado (F4B-10). Bitácora sin texto clínico: notas `CLI-02 · CREAR` con `{atencionId, medicoId}`; constancias `CLI-02 · CREAR`, `ANULAR` e `IMPRIMIR` con `{numero, tipo, atencionId, medicoId, estado, motivoAnulacion}`. Las plantillas de constancia viven en el frontend: la base guarda solo el texto final.

| Objeto | Descripción |
|---|---|
| `cli.nota_aclaratoria` | `atencion_id`, `texto(2000)`, `medico_id` del autor si está ligado (si no, `NULL`), `fecha`, `usuario_creacion_id`. Trigger `tg_nota_aclaratoria_proteger`: no se edita ni se borra (51453), salvo dentro de `fn_historial_eliminar` |
| `cli.constancia` | `numero` por `cli.constancia_numero_seq` (**una sola serie** para constancias e incapacidades), `tipo` `CONSTANCIA` \| `INCAPACIDAD`, `atencion_id`, `paciente_id`, `medico_id` (el emisor), `sucursal_id` (la de la sesión), `fecha`, `texto(2000)`, `dias_reposo` 1–90, `fecha_inicio`, `fecha_fin` (= inicio + días − 1), `estado` `VIGENTE` \| `ANULADA` con motivo, fecha y usuario. `ck_constancia_contenido`: la constancia lleva texto y no lleva días; la incapacidad lleva días y fechas. Trigger `tg_constancia_proteger`: solo `VIGENTE` → `ANULADA` (51467) |
| `cli.fn_atencion_acciones(p_atencion_id, p_usuario_id)` | Qué puede hacer el usuario sobre la atención: `puede_nota` (no es de hoy y es su médico o administrador), `puede_constancia` (médico ligado y activo), `puede_incapacidad` (además es el médico de la atención y la atención es de los últimos 7 días), `inicio_minimo` y `inicio_maximo` de la incapacidad |
| `cli.fn_nota_listar(p_atencion_id, p_id default null)`, `cli.fn_nota_crear(p_atencion_id, p_texto, ...)` | Crear: 51410, 51450 (atención de hoy: se edita), 51451 `NO_AUTORIZADO` (ni su médico ni administrador), 51452 texto. No exige médico activo. La lista trae `autor` |
| `cli.fn_constancia_listar(p_paciente_id, p_atencion_id, p_limite, p_id, p_usuario_id)` | Más reciente primero, con `puede_anular` (emisor o administrador, y vigente) y `total_filas` |
| `cli.fn_constancia_crear(p_sucursal_id, p_atencion_id, p_tipo, p_texto, p_dias_reposo, p_fecha_inicio, ...)` | 51139 sucursal, 51410, 51455 `NO_AUTORIZADO` sin médico ligado y activo (`FOR SHARE` del médico), 51457 tipo, 51458 texto. Incapacidad: 51456 `NO_AUTORIZADO` (otro médico), 51459 atención de hace más de 7 días, 51460 días, 51461 inicio fuera de [fecha de la atención, + 7 días] (por omisión, la fecha de la atención). La constancia común no tiene límite de fecha |
| `cli.fn_constancia_anular(p_id, p_motivo, ...)` | `FOR UPDATE`; 51462, 51465 `NO_AUTORIZADO` (ni el emisor ni el administrador), 51463 ya anulada, 51464 motivo (≤ 500) |
| `cli.fn_constancia_imprimir(p_id, ...)` | IMP-04: 51462, 51466 (anulada no se imprime). Encabezado (desde V044, de la sucursal de la constancia), paciente, constancia y médico con firma y sello |

### Sucursales (Fase 4C: V028 a V031)

La empresa opera con una o varias sucursales (especificación §4.10). Mientras haya una sola activa, la interfaz no muestra nada nuevo. Decisiones del usuario (2026-12-07): precios iguales en todas; **costo promedio global** por artículo (por confirmar con el contador) y existencia por sucursal (Fase 5); sin traspasos (la Fase 5 los quitó: dos ajustes); cierre de mes general; cruce de citas global; recibo interno con una sola serie; agenda (horario y días) compartida; un expediente por paciente; una caja abierta por usuario en total; se anula solo desde la sucursal que emitió; el administrador tiene todas de forma implícita.

**Sucursal de la sesión.** El token lleva el claim `suc`; en cada petición la API valida el par usuario–sucursal con `seg.fn_sesion_obtener(usuario, version, sucursal)`. `Db` antepone a cada sentencia `SELECT set_config('consultorio.sucursal_id', @__sucursal_sesion, true)` en el mismo lote (una transacción implícita: el valor muere con ella). `cfg.fn_sucursal_sesion()` lo lee; lo usan la bitácora y el encabezado de las impresiones. Las funciones que crean datos de una sucursal la reciben como **parámetro explícito** (`p_sucursal_id`), no del GUC.

| Objeto | Descripción |
|---|---|
| `cfg.sucursal` (V028) | `codigo(10)` `^[A-Z0-9]{2,10}$` único, `nombre(100)` único (`fn_texto_clave`), `direccion(300)`, `telefono(100)`, `establecimiento char(3)` `^[0-9]{3}$` único, `activo`, auditoría. Seed: **Principal** (`PRI`), establecimiento `000` (no había CAI), dirección y teléfonos copiados de `cfg.consultorio` |
| `cfg.fn_sucursal_sesion() → integer` | `current_setting('consultorio.sucursal_id', true)`; `NULL` fuera de una petición |
| `cfg.fn_sucursales_activas() → integer` | Cuántas activas (la interfaz muestra el selector y las columnas solo con más de una) |
| `cfg.fn_sucursal_verificar_activa(p_id)` | Nivel 2 del orden de bloqueos: `FOR SHARE`; 51139 si no existe o está inactiva |
| `cfg.fn_sucursal_json`, `cfg.fn_sucursal_listar(p_texto, p_activo, p_limite, p_id default null)` | Con `tiene_cai`, `usuarios` (asignados activos) y `total_filas` |
| `cfg.fn_sucursal_validar`, `_crear`, `_editar` | Código en mayúsculas. 51130 a 51135; 51137 si cambia el establecimiento y la sucursal ya tiene CAI. Bitácora CFG-06 `CREAR` / `EDITAR` |
| `cfg.fn_sucursal_cambiar_estado(...)` (V031) | Candado de transacción de los cambios de estado + la sucursal `FOR UPDATE`; 51136, 51138 (la última activa). Bitácora CFG-06 `ACTIVAR` / `DESACTIVAR`. V045 la reemplaza: no se desactiva con una caja abierta (51140) |
| `cfg.cai.sucursal_id` (V028) | `NOT NULL`, FK. V029 cambia `uq_cai_activo` por `uq_cai_activo_sucursal (sucursal_id, tipo_documento_id) WHERE activo`: un CAI activo por tipo **en cada sucursal** |
| `cfg.fn_cai_establecimiento_validar(p_sucursal_id, p_establecimiento)` (V029) | 51124 si el establecimiento del CAI no es el de la sucursal |
| `cfg.fn_cai_crear(p_sucursal_id, …)`, `cfg.fn_cai_corregir(p_sucursal_id, p_cai_id, …)`, `cfg.fn_cai_listar(p_sucursal_id, p_limite)`, `cfg.fn_tipo_documento_listar(p_sucursal_id)` (V029) | Firmas por sucursal (las únicas desde V055): el CAI se registra, corrige y lista en la sucursal de la sesión; el próximo número de la factura sale del CAI activo de esa sucursal |
| `pac.cita.sucursal_id`, `cli.atencion.sucursal_id` (V030) | `NOT NULL`, FK, existentes llevados a `PRI`. `ix_cita_sucursal_inicio`. El cruce de citas (`ex_cita_medico`, `ex_cita_paciente`) sigue siendo **global** |
| `cli.adjunto.sucursal_id` (V030) | Opcional (los anteriores quedan `NULL`) |
| `pac.fn_cita_crear(p_sucursal_id, …)`, `pac.fn_cita_listar(p_sucursal_id, …, p_id default null)` (V030) | Crear verifica la sucursal (nivel 2). Listar filtra por sucursal (`NULL` = todas) y trae `sucursal_id` y `sucursal_nombre`. `pac.fn_cita_json` incluye `sucursalId` |
| `cli.fn_atencion_crear(p_sucursal_id, …)`, `cli.fn_adjunto_crear(p_sucursal_id, …)` (V030) | La atención de una cita toma la sucursal de la cita; verifica la sucursal antes de bloquear la cita |
| `cli.fn_encabezado_impresion()` (V030) | Dirección y teléfono de la sucursal de la sesión, o los del consultorio si no tiene. La factura SAR queda pendiente con el contador (especificación §9). Desde V044 llama a `cli.fn_encabezado_impresion(p_sucursal_id)` con `cfg.fn_sucursal_sesion()` |
| `cli.fn_encabezado_impresion(p_sucursal_id)` (V044) | El mismo encabezado con una sucursal dada. Las impresiones clínicas usan la sucursal que **emitió** el documento: IMP-01 (`fn_receta_imprimir`) e IMP-02 (`fn_atencion_imprimir`), la de la atención; IMP-04 (`fn_constancia_imprimir`), la de la constancia. IMP-03, facturas, reportes y demás impresiones siguen con la de la sesión |
| `seg.usuario_sucursal` (V028) | `(usuario_id, sucursal_id)` PK, `activo`, auditoría. Quitar una sucursal pone `activo = false`. Seed: los usuarios existentes en `PRI` |
| `seg.usuario.sucursal_ultima_id`, `seg.bitacora.sucursal_id` (V028) | Última usada (preseleccionada en el login) y sucursal de la sesión en cada entrada de la bitácora |
| `seg.fn_bitacora_registrar(...)` (V028) | Reemplazada: guarda `cfg.fn_sucursal_sesion()` |
| `seg.fn_usuario_sucursal_permitida(usuario, sucursal) → boolean` | Asignada activa o administrador (todas, implícito); y la sucursal activa |
| `seg.fn_usuario_sucursales(usuario)` | Las activas que puede usar: `sucursal_id`, `codigo`, `nombre`, `ultima` |
| `seg.fn_usuario_sucursales_asignadas(usuario) → integer[]` | Asignación guardada (casillas de SEG-02) |
| `seg.fn_usuario_sucursales_guardar(usuario, int[], accion, ip)` | Lista `NULL` (la interfaz no muestra las casillas): solo se acepta con una sola sucursal activa y asigna esa; si hay más, 51013. Lista vacía: 51013. 51014 alguna inexistente o inactiva; 51003. Quitar una pone `activo = false` (las de sucursales inactivas se conservan). Se encadena con `fn_usuario_crear`/`fn_usuario_editar` en una sola sentencia. Bitácora SEG-02 con `cambio = 'SUCURSALES'` |
| `seg.fn_login_sucursal_resolver(usuario, pedida) → integer` | La pedida (51015 si no puede), o la única, o `NULL` (el login responde `requiereSucursal` con la lista, sin token ni bitácora). 51016 sin ninguna sucursal activa |
| `seg.fn_login_registrar_exito(usuario, p_sucursal_id, ip)` | Guarda `sucursal_ultima_id` y registra `LOGIN` en esa sucursal |
| `seg.fn_sesion_obtener(usuario, version, sucursal)` | Además: la sesión no es válida si la sucursal ya no está permitida o activa (401) |
| `seg.fn_sesion_cambiar_sucursal(usuario, sucursal, ip)` | 51015; guarda la última y registra SEG-01 `CAMBIAR_SUCURSAL`. La API emite un token nuevo con la misma versión de sesión (no cierra sesión) |
| `seg.pantalla` | CFG-06 Sucursales (orden 6, habilitada) con `VER`, `CREAR`, `EDITAR` |

**Base de pruebas (V053).** `cfg.fn_es_base_de_pruebas()`: verdadero solo si el nombre de la base termina en `_pruebas`. Las excepciones de limpieza de V047 (`fac.fn_caja_proteger`) y V048 (`cfg.fn_cierre_mes_proteger`) la exigen: en producción no hay excepción.

**Firmas obsoletas: quitadas en V055** (Fase 10B, autorizada por el usuario). Eran 12, de 11 funciones: `seg.fn_sesion_obtener`, `seg.fn_login_registrar_exito`, `cfg.fn_cai_crear`, `cfg.fn_cai_corregir`, `cfg.fn_cai_listar`, `cfg.fn_tipo_documento_listar`, `pac.fn_cita_crear`, `pac.fn_cita_listar`, `cli.fn_atencion_crear`, `cli.fn_adjunto_crear` y `cli.fn_historial_listar` (dos: 4 y 5 argumentos). Cada una queda con una sola firma, la que usa la API.

### `inv` (Fase 5A, V032)

Especificación §4.6. Cantidades **enteras**. Existencia por (artículo, sucursal); el **costo promedio es global** y sigue en `cat.articulo.costo_promedio` (pendiente de confirmar con el contador): el ajuste no lo cambia; lo recalculará la compra (5B). Solo entran al inventario los artículos **activos con control de inventario**; la existencia mínima del artículo vale para todas las sucursales. **Sin traspasos** (decisión del usuario): se usan dos ajustes con el motivo "Movimiento entre sucursales". Bitácora `INV-03` (`CREAR`, `IMPRIMIR`) e `INV-04` (`IMPRIMIR` con `{desde, hasta}`, entidad `cat.articulo`).

| Objeto | Descripción |
|---|---|
| `inv.existencia` | PK `(articulo_id, sucursal_id)`, `cantidad integer` (puede quedar negativa solo por una venta confirmada sin existencia, Fase 6), `fecha_modificacion`. Solo la cambia `inv.fn_movimiento_aplicar` |
| `inv.movimiento` | **Inmutable** (51501, también `TRUNCATE`). `sucursal_id`, `articulo_id`, `tipo` (`COMPRA`, `ANULA_COMPRA`, `VENTA`, `CONSUMO`, `AJUSTE`, `DEV_ANULACION`), `origen_tabla` (`inv.ajuste`, `inv.compra`, `fac.documento`, `egr.consumo`) + `origen_id`, `fecha` (hora de registro: orden del kárdex), `cantidad` con signo (≠ 0), `costo_unitario` del momento, `existencia_resultante` en la sucursal, `usuario_id` |
| `inv.ajuste_correlativo` | Una fila (`serie = 1`): `numero_siguiente`. Una sola serie para todas las sucursales, **sin huecos** (se toma `FOR UPDATE` y se confirma con el ajuste) |
| `inv.ajuste` + `inv.ajuste_linea` | **Inmutables** (51501; no se editan ni se anulan). Ajuste: `numero` único, `sucursal_id`, `fecha` (hoy), `motivo` (`INVENTARIO_INICIAL`, `CONTEO_FISICO`, `MERMA_VENCIMIENTO`, `MOVIMIENTO_SUCURSALES`, `OTRO`), `observacion(500)`, usuario. Línea: `orden`, `articulo_id` (una vez por ajuste), `cantidad` con signo (≠ 0, \|n\| ≤ 999 999), `costo_unitario` = costo promedio al registrar |
| `inv.fn_inmutable_proteger()` | Trigger de las tres tablas inmutables → 51501 |
| `cat.fn_articulo_tiene_movimientos(p_articulo_id)` | **Reemplazada:** `EXISTS` en `inv.movimiento` (cualquier sucursal). Con movimientos, MNT-03 ya no edita el costo ni el control (51214) |
| `inv.fn_ajuste_motivos()`, `inv.fn_ajuste_motivo_nombre(codigo)` | Lista fija de motivos con su nombre y orden |
| `inv.fn_existencias_bloquear(p_sucursal_id, p_articulos[])` | Nivel 9: crea en 0 las existencias que falten y las bloquea `FOR UPDATE` por `articulo_id`. La llama toda operación antes de aplicar movimientos (5B, 6 y 7 la reutilizan) |
| `inv.fn_movimiento_aplicar(sucursal, articulo, tipo, cantidad, costo, origen_tabla, origen_id, usuario, p_permitir_negativo default false) → existencia` | Sobre una existencia ya bloqueada: 51512 si una **salida** la deja negativa (salvo `p_permitir_negativo`, para la venta confirmada sin existencia de la Fase 6); actualiza la existencia e inserta el movimiento |
| `inv.fn_movimiento_documento(tabla, id)` | Texto del origen para el kárdex ("Ajuste N.º 12 · Conteo físico"). Las fases 5B, 6 y 7 la reemplazan para compras, documentos y consumos |
| `inv.fn_ajuste_registrar(p_sucursal_id, p_motivo, p_observacion, p_lineas jsonb, ...) → integer` | INV-03 · `CREAR`. `p_lineas`: `[{"articulo_id", "cantidad"}]`. Orden: mes abierto de hoy (51123) → sucursal activa (51139) → validaciones (51502–51507, 51510) → correlativo → artículos `FOR SHARE` (51508 inexistente o inactivo, 51509 sin control) → existencias `FOR UPDATE` → inventario inicial sin movimientos en la sucursal (51511) → líneas al costo promedio y movimientos `AJUSTE` (51512). Todo o nada |
| `inv.fn_ajuste_listar(p_sucursal_id, p_desde, p_hasta, p_motivo, p_limite, p_id default null)` | De la sucursal (con `p_id`, uno solo si es de ella): líneas, unidades que suman y que restan, `valor` (Σ cantidad × costo, 2 decimales), usuario y `total_filas` |
| `inv.fn_ajuste_lineas(p_ajuste_id)`, `inv.fn_ajuste_json`, `inv.fn_ajuste_lineas_json` | Detalle con la existencia que dejó cada línea; foto de la bitácora |
| `inv.fn_ajuste_imprimir(p_sucursal_id, p_id, ...)` | INV-03 · `IMPRIMIR`: 51513 si no es de la sucursal. Encabezado (`cli.fn_encabezado_impresion`), sucursal y ajuste con líneas |
| `inv.fn_existencia_estado(cantidad, minima)` | `AGOTADO` (≤ 0), `BAJO_MINIMO` (> 0 y **menor** que la mínima) o `NORMAL` |
| `inv.fn_existencia_listar(p_sucursal_id, p_texto, p_categoria_articulo_id, p_estado, p_limite, p_articulo_id default null)` | INV-01 / INV-05: artículos con control de inventario, activos o inactivos con existencia ≠ 0. `p_estado` `NORMAL` \| `BAJO_MINIMO` \| `AGOTADO` \| `ALERTA` (bajo mínimo o agotado, solo activos, primero los agotados). **V042 (revisión de la 8B, decisión del usuario):** en `ALERTA`, un agotado cuenta solo si el artículo tuvo algún movimiento en esa sucursal; bajo mínimo no cambia. El estado de cada fila y los demás filtros (INV-01) siguen igual |
| `inv.fn_kardex_validar`, `inv.fn_kardex_saldo_inicial(sucursal, articulo, desde)` | 51515 artículo inexistente, 51514 rango inválido; saldo = existencia que dejó el último movimiento anterior al rango |
| `inv.fn_kardex(p_sucursal_id, p_articulo_id, p_desde, p_hasta, p_limite)` | INV-04: movimientos del rango por `movimiento_id`, con documento, entrada, salida, costo, existencia y usuario |
| `inv.fn_kardex_imprimir(...)` | INV-04 · `IMPRIMIR`: hasta 5000 movimientos (`truncado`), saldos inicial y final |
| `seg.pantalla` | V032 habilita INV-01, INV-03, INV-04 e INV-05; V033 habilita INV-02 |

**Fase 10:** los triggers de inmutabilidad también impiden borrar los datos de inventario de la construcción; la limpieza (con autorización) tendrá que desactivarlos en su propia transacción.

### Compras (Fase 5B, V033) y estructura base de `egr`

Especificación §4.6 y §9 punto 12. **Decisiones provisionales del usuario, pendientes de confirmar con el contador:** la fecha de la compra es la de la factura del proveedor (pasada o de hoy, nunca futura, en un mes abierto) y el egreso toma esa fecha; el costo de la línea incluye el ISV pagado; proveedor y factura obligatorios y el par no se repite en otra compra vigente; al anular, el costo promedio **no** se revierte; con existencia total ≤ 0 el costo nuevo es el de la compra, y las muestras con costo 0 entran al promedio. **Decisiones del usuario (2026-12-07):** se captura el **total de la línea** (2 decimales) y el costo unitario es total / cantidad (6 decimales); un artículo no se repite en la compra; la compra **no lleva número propio**; hasta 500 líneas. Bitácora `INV-02` (`CREAR`, `ANULAR` con `{antes, despues}`).

| Objeto | Descripción |
|---|---|
| `egr.egreso` | **Estructura base** (la Fase 7 agrega el gasto manual, el comprobante y su historial). `sucursal_id`, `origen` (`MANUAL`, `COMPRA`, `CONSUMO`), `origen_id` (nulo solo en `MANUAL`, `CHECK`), `categoria_gasto_id`, `fecha` (`date`: la del gasto; en una compra, la de la factura), `proveedor_id`, `numero_documento(30)`, `descripcion(500)`, `monto numeric(14,2) > 0`, `estado` `VIGENTE`/`ANULADO` con motivo, fecha y usuario de anulación (`CHECK` de consistencia), creación. `uq_egreso_origen (origen, origen_id) WHERE origen <> 'MANUAL'`: un egreso por compra o consumo. Sin triggers todavía |
| `inv.compra` | `sucursal_id`, `proveedor_id`, `numero_factura varchar(30)` (sin espacios a los lados, `CHECK`), `fecha date` (la de la factura), `total numeric(14,2) ≥ 0`, `estado` `VIGENTE`/`ANULADA` con motivo, fecha y usuario de anulación (`CHECK`), creación. `uq_compra_factura (proveedor_id, upper(numero_factura)) WHERE estado = 'VIGENTE'` |
| `inv.compra_linea` | `orden`, `articulo_id` (una vez por compra), `cantidad` 1..999 999, `total numeric(12,2) ≥ 0` (lo pagado, ISV incluido), `costo_unitario` (total / cantidad, 6 decimales), `costo_promedio_anterior` y `costo_promedio_nuevo` (global, antes y después de la línea) |
| `inv.fn_compra_proteger()` | Triggers: las líneas no se modifican ni se borran (también `TRUNCATE`); el encabezado solo pasa de `VIGENTE` a `ANULADA` con sus datos de anulación → si no, 51528. Un encabezado con líneas no se puede borrar (FK de las líneas, que no se borran) |
| `inv.fn_costo_promedio_calcular(existencia_total, costo_actual, cantidad, total) → numeric` | Pura (`IMMUTABLE`): con existencia total ≤ 0, `round(total / cantidad, 6)`; si no, `round((E·C + total) / (E + q), 6)` |
| `inv.fn_movimiento_documento` | **Reemplazada:** también "Compra · Proveedor · Fact. N" para `inv.compra` (lo mismo en `COMPRA` y `ANULA_COMPRA`; el tipo los distingue) |
| `inv.fn_compra_registrar(p_sucursal_id, p_proveedor_id, p_numero_factura, p_fecha, p_lineas jsonb, ...) → integer` | INV-02 · `CREAR`. `p_lineas`: `[{"articulo_id", "cantidad", "total"}]`. Validaciones (51516–51523, 51508) → mes abierto de la factura y de hoy (51123) → sucursal activa (51139) → proveedor activo `FOR SHARE` (51516) → candado del par y factura vigente repetida (51524) → artículos `FOR NO KEY UPDATE` (51508, 51509) → existencias `FOR UPDATE` → por línea: existencia total de la empresa (todas las sucursales, también inactivas), costo nuevo, línea, movimiento `COMPRA` al costo de la línea y `cat.articulo.costo_promedio` → egreso "Compras de insumos" con la fecha de la factura si el total > 0. Todo o nada |
| `inv.fn_compra_anular(p_sucursal_id, p_id, p_motivo, ...)` | INV-02 · `ANULAR` (la API verifica el permiso sin caché). 51525 si no existe en esa sucursal, 51527 sin motivo → mes abierto de la compra y de hoy (51123) → sucursal activa → compra `FOR UPDATE` (51526 si ya está anulada) → artículos `FOR SHARE` y existencias → movimientos `ANULA_COMPRA` (−cantidad, al costo de la línea; 51512 si no alcanza la existencia de la sucursal) → compra `ANULADA` → egreso `FOR UPDATE` y `ANULADO` con el mismo motivo. **El costo promedio no se revierte** |
| `inv.fn_compra_listar(p_sucursal_id, p_desde, p_hasta, p_proveedor_id, p_factura, p_estado, p_limite, p_id default null)` | De la sucursal (con `p_id`, una sola si es de ella), por fecha de la factura descendente: proveedor y RTN, líneas, unidades, anulación, usuarios, egreso y su estado, `total_filas` |
| `inv.fn_compra_lineas(p_compra_id)`, `inv.fn_compra_json`, `inv.fn_compra_lineas_json` | Detalle con costos y la existencia que dejó cada línea al entrar; foto de la bitácora |
| `seg.pantalla` | V033 habilita INV-02 |

**Hecho en la Fase 7 (V038):** "proveedor + documento no repiten otro gasto ni una compra vigente" revisa `inv.compra` (las compras en 0 no tienen egreso) además de `egr.egreso`, con el mismo candado del par `hashtext('inv.compra')`; y la compra se rechaza también si un gasto manual vigente tiene ese par (51708).

### `fac` (Fase 6A: V034 a V036; Fase 6B: V037)

Especificación §4.7. **Decisiones del usuario (2026-12-07):** las líneas no cobradas generan **un egreso por documento**, origen `DOCUMENTO`, categoría "Consumo de insumos" (código `CONSUMO`), con la fecha del documento; el **total 0 se rechaza**; `ADVERTIR`/`BLOQUEAR` también aplica a las no cobradas; **ISV con un redondeo por tasa** sobre la suma gravada (provisional, especificación §9); recibo con `RECIBO_CALCULA_ISV = NO`: todo exento; hoja provisional (ver `fac.fn_documento_hoja`); médico opcional y, desde una atención, paciente y médico salen de ella; topes: 100 líneas, cantidad 1–9999, una fila por forma de pago con monto > 0, descuento ≤ subtotal de la línea; bitácora FAC-01 `CREAR` (factura) o `RECIBO` (recibo) con la marca sin existencia; `CAJA_OBLIGATORIA = SI` se rechaza hasta la Fase 9.

| Objeto | Descripción |
|---|---|
| `egr.egreso` (V034) | `ck_egreso_origen` admite también `DOCUMENTO` (el `DROP CONSTRAINT` fue autorizado por el usuario) |
| `fac.documento` | `sucursal_id`, `tipo` (`FACTURA`/`RECIBO`), `tipo_documento_id`, `cai_id` (obligatorio solo en la factura, `CHECK`), `numero`, `numero_documento` (SAR `000-000-00-00000000` o el del recibo), `fecha` (`cfg.fn_ahora()`), `paciente_id` opcional, `cliente_nombre(150)`, `cliente_rtn char(14)`, `medico_id`, `atencion_id` (FK **`ON DELETE SET NULL`**: eliminar el historial conserva el documento sin el vínculo), `calcula_isv`, `porcentaje_isv_15/18` vigentes, `subtotal`, `descuento`, `exento`, `gravado_15/18`, `isv_15/18`, `total > 0` (`CHECK` de la suma), `sin_stock`, `caja_sesion_id` (nulo; FK desde la Fase 9B), `estado` `VIGENTE`/`ANULADO` con motivo, fecha y usuario de anulación, creación. `uq_documento_cai_numero (cai_id, numero)` y `uq_documento_recibo_numero (tipo_documento_id, numero) WHERE cai_id IS NULL` |
| `fac.documento_linea` | `orden`, `servicio_id` o `articulo_id` (uno, `CHECK`), `descripcion` del catálogo, `cantidad` 1..9999, `precio` sin ISV (del catálogo, no editable), `subtotal`, `descuento` ≤ subtotal, `importe` (0 si no cobrada), impuesto (`impuesto_id`, `impuesto_codigo`, `impuesto_porcentaje` vigentes), `no_cobrado` (solo artículos, sin descuento), `controla_inventario`, `costo_unitario` (costo promedio al emitir) |
| `fac.documento_pago` | `forma_pago_id` (una vez por documento), `monto > 0`; suman el total |
| `fac.fn_documento_proteger()` | Triggers de fila y de `TRUNCATE` en las tres tablas → 51629. Solo permite `VIGENTE` → `ANULADO` con sus datos (para la 6B) y poner `atencion_id` en `NULL` cuando la atención ya no existe |
| `fac.fn_json_numero`, `fac.fn_documento_nombre(tipo, numero)` | Lectura segura de números del JSON; "Factura N" / "Recibo N" |
| `inv.fn_movimiento_documento` | **Reemplazada:** también nombra el documento de `fac.documento` en el kárdex |
| `fac.fn_documento_json(id)` | Foto del documento para la bitácora |
| `fac.fn_documento_emitir(p_sucursal_id, p_tipo, p_paciente_id, p_cliente_nombre, p_cliente_rtn, p_medico_id, p_atencion_id, p_lineas jsonb, p_pagos jsonb, p_confirmar_sin_stock, p_usuario_accion_id, p_direccion_ip) → integer` | FAC-01 · `CREAR`. `p_lineas`: `[{"servicio_id"\|"articulo_id", "cantidad", "descuento", "no_cobrado"}]`; `p_pagos`: `[{"forma_pago_id", "monto"}]`. Validaciones sin bloqueos (51601–51613; permiso `RECIBO`, caja obligatoria) → mes de hoy y sucursal → atención, paciente, médico y formas de pago (51614–51617) → tipo de documento y CAI activo de la sucursal `FOR UPDATE` (51618–51620; serie del recibo 51621) → servicios y artículos activos (51622, 51623), artículos `FOR SHARE` y existencias `FOR UPDATE` → cálculo con precio, impuesto y costo del catálogo → total > 0 (51627) y pagos = total (51628) → existencia de cobradas + no cobradas por artículo (51624 con `BLOQUEAR`; 51625 `CONFIRMAR:SIN_STOCK` con `ADVERTIR`; 51626 sin `SIN_STOCK`) → correlativo con `UPDATE … RETURNING` sobre la fila bloqueada y, en la factura, `facturas_emitidas + 1` en la misma transacción → líneas, pagos, movimientos `VENTA` (cobradas) y `CONSUMO` (no cobradas) al costo promedio → egreso `DOCUMENTO` "Insumos no cobrados · Factura N" si el costo > 0 → bitácora FAC-01 `CREAR`/`RECIBO`. Todo o nada: un error no deja hueco en el correlativo. V036 la reemplaza con tipos explícitos en el registro de línea |
| `fac.fn_documento_hoja(p_id) → jsonb` | Datos de FAC-02 (**provisional**, pendiente con el contador): `consultorio{nombre, rtn, correo, logo}` (el **logo de factura** de CFG-01, solo con `MOSTRAR_LOGO_FACTURA = SI`), `sucursal{nombre, direccion, telefono}` (de la sucursal; si falta, del consultorio), `documento{…}`, `cai{cai, rangoDesde, rangoHasta, fechaLimite}` (nulo en el recibo), `lineas`, `totales`, `pagos`, `leyenda` (de factura o de recibo). Sin campos del adquirente exonerado. El total en letras lo agrega la API |
| `fac.fn_documento_hoja_emision(p_sucursal_id, p_id, p_usuario_id)` | La hoja solo para quien emitió, el mismo día y en su sucursal; si no, 51630 (`NO_ENCONTRADO`). La reimpresión con bitácora es de FAC-03 (6B) |
| `fac.fn_documento_resumen(sucursal, id)`, `fac.fn_item_buscar(sucursal, texto, limite)` | Resumen de lo emitido (número, total, sin existencia, egreso); servicios y artículos activos con precio, impuesto y existencia de la sucursal, con `total_filas` |
| `seg.pantalla` | V035 habilita FAC-01 |

#### Fase 6B: consulta, reimpresión, anulación y formato carta (V037)

**Decisiones del usuario (2026-12-08):** `DEV_ANULACION` para las líneas cobradas y las no cobradas con control de inventario, al `costo_unitario` guardado en la línea, sin recalcular el costo promedio; la anulación exige abiertos el mes del documento y el de hoy (un recibo de un mes cerrado no se anula hasta reabrirlo); un documento anulado se reimprime con la marca ANULADO y el motivo; FAC-03 filtra por número, fechas (por omisión, el mes en curso), paciente o cliente (texto sin tildes), estado y tipo; CLI-05 muestra facturas y recibos (total y pagos en el detalle) de todas las sucursales, solo con FAC-03 · `VER`, sin acciones; FAC-04 muestra el efectivo cobrado como dato hasta la Fase 9. **Agregado del usuario:** formato carta de la factura y del recibo, con el parámetro `FORMATO_FACTURA`.

| Objeto | Detalle |
|---|---|
| `cfg.parametro` `FORMATO_FACTURA` | `OPCION` `MATRICIAL` \| `CARTA`, valor inicial `MATRICIAL`, orden 25 (Facturación). Decide el formato que se abre al emitir. **Pendiente con el contador** (especificación §9, punto 14) |
| `fac.fn_documento_hoja_formato(p_id, p_formato) → jsonb` | La hoja de FAC-02 en `MATRICIAL` o `CARTA` (`NULL` con otro formato). Mismos datos fiscales en los dos; cambia el logo: matricial, el de factura solo con `MOSTRAR_LOGO_FACTURA = SI`; carta, el de factura y, si no hay, el del login. Agrega `formato` y `anulacion{motivo, fecha, usuario}` (nulo si está vigente) |
| `fac.fn_documento_hoja(p_id)` | **Reemplazada:** `fn_documento_hoja_formato(p_id, 'MATRICIAL')` |
| `fac.fn_documento_hoja_emision(...)` | **Reemplazada:** misma regla (51630); devuelve el formato de `FORMATO_FACTURA` |
| `fac.fn_documento_listar(p_sucursal_id, p_numero, p_desde, p_hasta, p_cliente, p_estado, p_tipo, p_limite, p_id DEFAULT NULL)` | FAC-03: solo la sucursal dada; `p_numero` dentro del número; `p_cliente` en el nombre del cliente y del paciente (`cfg.fn_texto_contiene`); estado `VIGENTE`/`ANULADO`; tipo `FACTURA`/`RECIBO`; de la fecha más reciente a la más antigua, con `total_filas` |
| `fac.fn_documento_impedimento_anular(p_id) → varchar` | Por qué no se anula (ya anulado, factura de otro mes, mes cerrado) o `NULL`. Solo la ayuda de FAC-04, sin bloqueos |
| `fac.fn_documento_detalle(p_sucursal_id, p_id) → jsonb` | FAC-03/04: encabezado, líneas (con impuesto y no cobrado), pagos (con `esEfectivo`), totales, `efectivo` cobrado, egreso `DOCUMENTO`, anulación e `impedimentoAnulacion`. 51631 si no es de la sucursal |
| `fac.fn_documento_reimprimir(p_sucursal_id, p_id, p_formato, p_usuario_accion_id, p_direccion_ip) → jsonb` | FAC-03 · `IMPRIMIR`: siempre COPIA (la marca la pone la pantalla). 51636 formato, 51631 otra sucursal. Bitácora `FAC-03`/`IMPRIMIR` sobre `fac.documento` con `{documento, formato, copia: true}`. Devuelve la hoja en ese formato |
| `fac.fn_documento_anular(p_sucursal_id, p_id, p_motivo, p_usuario_accion_id, p_direccion_ip) → jsonb` | FAC-04 · `ANULAR`. 51631 no existe; 51632 se emitió en otra sucursal; 51633 motivo (1 a 500); 51634 ya anulado (antes y después del bloqueo); 51635 factura SAR de otro mes; 51123 mes cerrado (del documento o de hoy); 51139 sucursal inactiva. Movimiento `DEV_ANULACION` (+cantidad, `costo_unitario` de la línea) por cada línea con `controla_inventario` (cobrada o no), aunque el artículo esté inactivo; `VIGENTE` → `ANULADO` con motivo, fecha y usuario; anula el egreso `DOCUMENTO` con el mismo motivo; bitácora `FAC-04`/`ANULAR` con antes y después. No toca `cfg.cai` ni el costo promedio. Devuelve `{efectivo, cajaSesionId}` para la devolución desde la caja (Fase 9) |
| `cli.fn_historial_listar(p_paciente_id, p_desde, p_hasta, p_limite, p_documentos boolean)` | **Firma nueva.** Columnas nuevas `monto` y `sucursal` (solo en documentos). Con `p_documentos` (la API lo pasa si el rol tiene FAC-03 · `VER`) agrega `FACTURA` y `RECIBO` del paciente, de todas las sucursales: título "Factura N", detalle con los pagos ("Efectivo L 1,234.50 · Tarjeta …"), estado, total y sucursal. La firma de 4 parámetros queda como obsoleta (Fase 10). IMP-03 no cambia: sin documentos ni montos |
| `seg.pantalla` | V037 habilita FAC-03 y FAC-04 |

API de la Fase 6B: `GET /api/fac/documentos` y `GET /api/fac/documentos/{id}` (VER de FAC-03 o FAC-04), `POST /api/fac/documentos/{id}/reimpresion` (FAC-03 · `IMPRIMIR`, cuerpo `{formato}`; agrega el total en letras), `POST /api/fac/documentos/{id}/anular` (FAC-04 · `ANULAR`, sin caché, cuerpo `{motivo}`; devuelve el detalle).

#### Fase 9B: caja (V045 y V046)

Especificación §4.7 (FAC-05). **Decisiones del usuario (2026-12-12):** permisos FAC-05: `CREAR` abre la caja y registra salidas, `EDITAR` la cierra, `ANULAR` anula salidas, `IMPRIMIR` cuadre y corte parcial, `VER` consulta. Cada usuario ve sus cajas; el administrador, todas las de la sucursal. Una caja abierta por usuario en total, en la sucursal donde la abrió. Salidas: solo el dueño, en su caja abierta (el administrador no registra salidas en una caja ajena); concepto obligatorio hasta 500; con gasto, categoría no de sistema, proveedor y número opcionales; el comprobante se adjunta después en EGR-01. Anular una salida: el dueño o el administrador, con la caja abierta y motivo. Cierre: efectivo esperado = fondo + cobros en efectivo vigentes − salidas vigentes; las demás formas, la suma de sus cobros vigentes; lo contado va por el efectivo siempre y por cada forma con movimientos; con diferencia, observación obligatoria (su tratamiento queda pendiente con el contador). Devolución al anular: ver `fac.fn_documento_devolucion`. Con `CAJA_OBLIGATORIA = NO` se emite sin caja si la del usuario está en otra sucursal o no hay; con `SI`, se rechaza. El cambio de sucursal no se bloquea.

| Objeto | Detalle |
|---|---|
| `fac.caja_sesion` | `sucursal_id`, `usuario_id`, `fecha_apertura`, `monto_apertura numeric(14,2) ≥ 0`, `estado` `ABIERTA`/`CERRADA`, `fecha_cierre`, `usuario_cierre_id`, `observacion_cierre(500)`. `ck_caja_sesion_cierre` (cerrada ⇔ datos de cierre), `ck_caja_sesion_observacion`. `uq_caja_sesion_abierta (usuario_id) WHERE estado = 'ABIERTA'` (una abierta por usuario en total); `ix_caja_sesion_sucursal_apertura` |
| `fac.caja_salida` | `caja_sesion_id`, `tipo` `SALIDA`/`DEVOLUCION`, `fecha`, `monto > 0`, `concepto(500)`, `documento_id` (obligatorio solo en `DEVOLUCION`, `CHECK`), `estado` `VIGENTE`/`ANULADA` con motivo, fecha y usuario de anulación, `usuario_creacion_id`. `uq_caja_salida_devolucion (documento_id)`: una devolución por documento |
| `fac.caja_cierre_detalle` | PK `(caja_sesion_id, forma_pago_id)`: `esperado`, `contado ≥ 0`, `diferencia` (`GENERATED`: contado − esperado). Es la foto del cuadre: no cambia después |
| `fac.documento` | FK `fk_documento_caja_sesion_id`; índices `ix_documento_caja_sesion` y `ix_documento_sin_caja (usuario_creacion_id, sucursal_id, fecha) WHERE caja_sesion_id IS NULL` |
| `egr.egreso` | `caja_salida_id` (FK, solo origen `MANUAL`: `ck_egreso_caja_salida`; `uq_egreso_caja_salida`). `egr.fn_egreso_proteger` reemplazada: en un gasto de caja, la fecha y el monto no cambian |
| `fac.fn_caja_proteger()` | Triggers de fila y de `TRUNCATE` en las tres tablas → 51660. Solo `ABIERTA` → `CERRADA` con los datos de cierre y `VIGENTE` → `ANULADA` en salidas; el detalle no cambia; nada se borra. **V047 (autorizada por el usuario, a revisar en la Fase 10):** única excepción, `DELETE` con `fac.limpiando_pruebas_concurrencia = 'si'` puesta con `set_config(…, true)` en la propia transacción y solo de cajas de sucursales "[CONCURRENCIA] …": la limpieza de `CajaConcurrenciaTests`. Ninguna función de la aplicación pone esa variable |
| `fac.fn_caja_esperado(id)` → tabla | Por forma de pago: `cobrado` (pagos de documentos vigentes de la caja), `salidas` (vigentes, solo efectivo) y `esperado` (el efectivo suma el fondo). El efectivo siempre aparece; las demás formas, si tienen cobros |
| `fac.fn_caja_efectivo_esperado(id)`, `fac.fn_lempiras(n)`, `fac.fn_caja_json`, `fac.fn_caja_salida_json` | Esperado de efectivo; "L 1,234.50" para los mensajes; fotos para la bitácora |
| `fac.fn_caja_obtener(suc, id, usuario)` | La caja de la sucursal (51651, 404) y del usuario o del administrador (51656, 403) |
| `fac.fn_caja_abrir(p_sucursal_id, p_monto_apertura, p_usuario_accion_id, p_direccion_ip) → integer` | FAC-05 · `CREAR`. 51640 fondo; mes de hoy, sucursal, candado del usuario; 51641 si ya tiene una abierta (en cualquier sucursal). Bitácora `FAC-05`/`CREAR` |
| `fac.fn_caja_salida_registrar(p_sucursal_id, p_monto, p_concepto, p_categoria_gasto_id, p_proveedor_id, p_numero_documento, p_usuario_accion_id, p_direccion_ip) → integer` | FAC-05 · `CREAR`. 51643 monto, 51644 concepto; con categoría, `egr.fn_gasto_validar` (517xx); proveedor o número sin categoría: 51701. Caja propia abierta en esta sucursal (51642); 51645 si deja el esperado en negativo. Con categoría (no de sistema, 51702), proveedor activo y par libre (51708/51709): egreso `MANUAL` ligado (`caja_salida_id`), fecha de hoy, descripción = concepto. Bitácora `FAC-05`/`CREAR` de la salida (y del egreso) |
| `fac.fn_caja_salida_anular(p_sucursal_id, p_id, p_motivo, p_usuario_accion_id, p_direccion_ip)` | FAC-05 · `ANULAR`. 51646 (404), 51649 ni dueño ni administrador (403), 51661 una `DEVOLUCION` no se anula, 51648 motivo, 51647 ya anulada, 51650 caja cerrada (antes y después de los bloqueos). Anula también su gasto. Bitácora `FAC-05`/`ANULAR` |
| `fac.fn_caja_cerrar(p_sucursal_id, p_id, p_contado jsonb, p_observacion, p_usuario_accion_id, p_direccion_ip)` | FAC-05 · `EDITAR`. `p_contado`: `[{"forma_pago_id", "monto"}]`. 51651, 51652 (403), 51653 ya cerrada, 51654 formato / forma faltante o sobrante / monto, 51655 observación (falta con diferencia, o > 500). Guarda el detalle con el esperado del momento y pasa a `CERRADA`. Bitácora `FAC-05`/`EDITAR` |
| `fac.fn_caja_actual(p_sucursal_id, p_usuario_id) → jsonb` | `{cajaSesionId, sucursalId, sucursal, enEstaSucursal, fechaApertura}` o `NULL`. Lo usan FAC-01 (opciones) y FAC-05 |
| `fac.fn_caja_detalle(p_sucursal_id, p_id, p_usuario_id) → jsonb` | Encabezado; `esPropia`, `puedeCerrar`, `puedeRegistrarSalidas`, `puedeAnularSalidas`; `efectivo{apertura, cobrado, salidas, esperado}` (en vivo si está abierta; el del cierre si está cerrada); `formas[]` con esperado, contado y diferencia; `documentos[]` (número, cliente, total, estado, efectivo); `salidas[]` (con el documento de la devolución y el gasto); `sinCaja[]`. **V046:** `sinCaja` son los documentos del dueño emitidos sin caja en **cualquier sucursal** entre la apertura y el cierre (o ahora), con el nombre de la sucursal. Con la regla de emisión, en la sucursal de la caja nunca hay documentos sin caja mientras está abierta: la versión de V045 (misma sucursal) siempre daba la lista vacía |
| `fac.fn_caja_listar(p_sucursal_id, p_usuario_id, p_desde, p_hasta, p_estado, p_limite)` | Historial por fecha de apertura: las propias; el administrador, todas las de la sucursal. Esperado de efectivo y suma de diferencias, con `total_filas` |
| `fac.fn_caja_imprimir(p_sucursal_id, p_id, p_usuario_accion_id, p_direccion_ip) → jsonb` | FAC-05 · `IMPRIMIR`: `{encabezado (de la sucursal de la caja), corteParcial (abierta), impreso, caja: detalle}`. Bitácora `FAC-05`/`IMPRIMIR` |
| `fac.fn_documento_emitir(...)` | **Reemplazada** (misma firma): toma la caja abierta del usuario `FOR SHARE`; si es de esta sucursal, el documento queda en ella; si no hay o es de otra, con `CAJA_OBLIGATORIA = SI` → 51605 (el mensaje nombra la sucursal de su caja), con `NO` se emite sin caja |
| `fac.fn_documento_devolucion(p_sucursal_id, p_id, p_usuario_id) → jsonb` | Qué pasa con el efectivo al anular: `{efectivo, modo, cajaSesionId, codigo, impedimento}`. `SIN_EFECTIVO`; `CAJA_ABIERTA` (la caja del documento sigue abierta: su esperado baja; 51659 si quedaría en negativo); `DEVOLUCION` (caja cerrada o sin caja y quien anula tiene su caja abierta en esta sucursal: salida `DEVOLUCION`; 51658 si no alcanza); `SIN_CAJA` (quien anula no tiene caja aquí: con `CAJA_OBLIGATORIA = SI`, 51657; con `NO`, se anula sin salida). FAC-04 la muestra antes de anular |
| `fac.fn_documento_anular(...)` | **Reemplazada** (misma firma): bloqueos de caja (ver §7), aplica `fn_documento_devolucion` (su `codigo` se lanza como error), registra la salida `DEVOLUCION` y devuelve `{efectivo, cajaSesionId, devolucion{modo, cajaSesionId, cajaSalidaId, monto}}`; la bitácora lleva `devolucion` |
| `egr.fn_egreso_listar(...)` | **Reemplazada** (mismas columnas): `origen_referencia` "Salida de caja N.º X" y `editable_fecha_monto` falso en un gasto de caja |
| `egr.fn_gasto_editar`, `egr.fn_gasto_anular` | **Reemplazadas:** en un gasto de caja, 51731 si cambian la fecha o el monto; 51732 al anularlo (se anula la salida en FAC-05) |
| `cfg.fn_sucursal_cambiar_estado(...)` | **Reemplazada:** 51140 al desactivar una sucursal con una caja abierta |
| `seg.pantalla` | V045 habilita FAC-05 |

API de la Fase 9B (`api/fac/caja`, FAC-05): `GET opciones` (categorías sin las de sistema, proveedores, `CAJA_OBLIGATORIA`), `GET actual`, `GET` (historial: `desde`, `hasta`, `estado`) y `GET {id}` con `VER`; `POST` (abrir) y `POST salidas` con `CREAR`; `POST salidas/{id}/anular` con `ANULAR`; `POST {id}/cerrar` con `EDITAR`; `POST {id}/impresion` con `IMPRIMIR`. `GET /api/fac/opciones` agrega `cajaActual`; `GET /api/fac/documentos/{id}` agrega `devolucion`; `POST /api/fac/documentos/{id}/anular` agrega `resultadoCaja` y el mensaje dice qué pasó con el efectivo.

### `egr` (Fase 7: V038 y V039)

Especificación §4.8. **Decisiones del usuario (2026-12-08):** proveedor y número de documento del gasto **opcionales**; el número exige proveedor; "proveedor + número no repiten otro gasto ni una compra vigente" aplica solo cuando vienen los dos, **en los dos sentidos** (la compra también se rechaza si un gasto manual vigente tiene ese par); el comprobante es **opcional al crear** y se agrega o reemplaza después (el reemplazado se conserva); el consumo se identifica por su id ("Consumo N.º 15", con huecos posibles); observación opcional del consumo (hasta 500); CLI-05 muestra los consumos del paciente con EGR-02 · `VER`, de todas las sucursales, con artículos, cantidades y valor al costo, sin acciones; IMP-03 sigue sin montos.

#### Gastos (EGR-01, V038)

| Objeto | Descripción |
|---|---|
| `egr.egreso` | **Columnas nuevas** `fecha_modificacion`, `usuario_modificacion_id`. `ck_egreso_documento` (en `MANUAL`, número solo con proveedor) y `ck_egreso_numero_documento` (sin espacios a los lados). `uq_egreso_documento (proveedor_id, upper(numero_documento)) WHERE origen = 'MANUAL' AND estado = 'VIGENTE'` con los dos presentes (la API lo traduce a mensaje de negocio) |
| `egr.egreso_comprobante` | Historial de comprobantes del gasto: `nombre_archivo`, `tipo_mime` (PDF, JPEG, PNG), `tamano_bytes` 1..10 MB, `clave` única del almacén (carpeta `comprobantes/`), `vigente`, creación y reemplazo (fecha y usuario, `CHECK`). `uq_egreso_comprobante_vigente (egreso_id) WHERE vigente`: uno vigente por gasto. El reemplazado queda `vigente = false` y su archivo se conserva |
| `egr.fn_egreso_proteger()` | Triggers de fila y de `TRUNCATE` en `egr.egreso` y `egr.egreso_comprobante` → 51715. Permite: `VIGENTE` → `ANULADO` con sus datos (cualquier origen); en un `MANUAL` vigente, cambiar los campos editables y su auditoría; en el comprobante, solo vigente → no vigente con fecha y usuario |
| `egr.fn_mes_cerrado(fecha)` | Solo para mostrar; las operaciones usan `cfg.fn_periodo_verificar_abierto`. V049: también cerrado si es anterior al primer cierre |
| `egr.fn_documento_par_bloquear(proveedor, numero)`, `egr.fn_documento_par_verificar(...)` | Candado del par (el mismo de la compra) y 51708 (otro gasto manual vigente) / 51709 (compra vigente). Al editar, el gasto no choca consigo mismo |
| `egr.fn_gasto_validar`, `fn_gasto_categoria_verificar`, `fn_gasto_proveedor_verificar`, `fn_comprobante_validar`, `fn_egreso_json` | Validaciones sin bloqueos (51701–51707, 51716); categoría activa y no de sistema (`FOR SHARE`); proveedor activo (`FOR SHARE`); foto para la bitácora |
| `egr.fn_gasto_registrar(p_sucursal_id, p_categoria_gasto_id, p_fecha, p_monto, p_proveedor_id, p_numero_documento, p_descripcion, p_comprobante_nombre, p_comprobante_tipo, p_comprobante_tamano, p_comprobante_clave, p_usuario_accion_id, p_direccion_ip) → integer` | EGR-01 · `CREAR`. Fecha no futura, monto > 0 (2 decimales, ≤ 99 999 999.99), descripción 1..500 → mes del gasto abierto → sucursal → categoría y proveedor → par → egreso `MANUAL` y, si viene, el comprobante → bitácora |
| `egr.fn_gasto_obtener(sucursal, id)` | 51710 (`NO_ENCONTRADO`) si no es de la sucursal; 51711 si no es `MANUAL` |
| `egr.fn_gasto_editar(...)` | EGR-01 · `EDITAR`. 51712 anulado. **Fecha y monto** solo en un gasto del mes en curso y con la fecha nueva también en él (51713). Categoría, proveedor y número exigen el mes del gasto abierto (51123). **Descripción** siempre, aunque el mes esté cerrado (§4.2). Egreso `FOR UPDATE` y relectura: 51718 si cambió mientras se guardaba. Bitácora con antes y después |
| `egr.fn_gasto_anular(sucursal, id, motivo, ...)` | EGR-01 · `ANULAR` (sin caché en la API). 51714 motivo; 51712 ya anulado (antes y después del bloqueo); mes del gasto abierto |
| `egr.fn_gasto_comprobante_guardar(...) → integer` | EGR-01 · `EDITAR`: agrega o reemplaza el comprobante (también con el mes cerrado); 51712 si el gasto está anulado. Bitácora `EDITAR` |
| `egr.fn_gasto_comprobantes(sucursal, id)` | Historial de comprobantes, el vigente primero |
| `egr.fn_gasto_comprobante_abrir(sucursal, comprobante, accion, ...)` | EGR-01 · `VER`: `VER` o `DESCARGAR` en la bitácora; 51717 (`NO_ENCONTRADO`) si no es de la sucursal |
| `egr.fn_egreso_origen_referencia(origen, origen_id)` | "Compra · Fact. N", "Factura N", "Consumo N.º 15"; `NULL` en el manual |
| `egr.fn_egreso_listar(p_sucursal_id, p_desde, p_hasta, p_origen, p_categoria_gasto_id, p_proveedor_id, p_estado, p_texto, p_limite, p_id DEFAULT NULL)` | EGR-01: los cuatro orígenes de la sucursal, por fecha descendente, con `mes_cerrado`, `editable_fecha_monto`, comprobante vigente y cantidad, anulación, modificación y `total_filas` |
| `inv.fn_compra_registrar` | **Reemplazada:** después de 51524, 51708 si un gasto manual vigente tiene el par |
| `seg.pantalla` | V038 habilita EGR-01 |

#### Consumo interno (EGR-02, V039)

| Objeto | Descripción |
|---|---|
| `egr.consumo` | `sucursal_id`, `fecha` (hoy), `paciente_id` y `atencion_id` opcionales (FK de la atención **`ON DELETE SET NULL`**; `ck_consumo_atencion`: con atención hay paciente), `observacion(500)`, `total numeric(14,2) ≥ 0`, `estado` `VIGENTE`/`ANULADO` con motivo, fecha y usuario de anulación (`CHECK`), creación. Índices por sucursal y fecha, paciente y atención |
| `egr.consumo_linea` | `orden`, `articulo_id` (una vez por consumo), `cantidad` 1..9999, `costo_unitario numeric(18,6)` (costo promedio al registrar), `importe` = round(cantidad × costo, 2) |
| `egr.fn_consumo_proteger()` | Triggers de fila y de `TRUNCATE` → 51730. Solo `VIGENTE` → `ANULADO` con sus datos, y `atencion_id` a `NULL` al eliminar el historial |
| `inv.fn_movimiento_documento` | **Reemplazada:** "Consumo interno N.º N" para `egr.consumo` en el kárdex |
| `egr.fn_consumo_json` | Foto para la bitácora (solo ids, sin contenido clínico) |
| `egr.fn_consumo_registrar(p_sucursal_id, p_paciente_id, p_atencion_id, p_observacion, p_lineas jsonb, p_usuario_accion_id, p_direccion_ip) → integer` | EGR-02 · `CREAR`. `p_lineas`: `[{"articulo_id", "cantidad"}]`, de 1 a 100 (51720–51723, 51726) → mes de hoy y sucursal → atención (del paciente; si solo viene la atención, el paciente sale de ella) y paciente (51725) → artículos activos con control de inventario (51723, 51724) `FOR SHARE` y existencias `FOR UPDATE` → sin existencia se rechaza (51512) → líneas y movimientos `CONSUMO` al costo promedio → egreso `CONSUMO` "Consumo de insumos" con la fecha de hoy si el valor > 0 → bitácora |
| `egr.fn_consumo_anular(sucursal, id, motivo, ...)` | EGR-02 · `ANULAR` (sin caché). 51727 (`NO_ENCONTRADO`) si no es de la sucursal; 51729 motivo; 51728 ya anulado (antes y después del bloqueo); meses del consumo y de hoy abiertos → `DEV_ANULACION` al costo de la línea (aunque el artículo esté inactivo) → `ANULADO` → egreso anulado con el mismo motivo. El costo promedio no cambia |
| `egr.fn_consumo_listar(p_sucursal_id, p_desde, p_hasta, p_paciente_id, p_estado, p_limite, p_id DEFAULT NULL)`, `egr.fn_consumo_lineas(id)` | Listado de la sucursal con paciente, atención, total, egreso y `total_filas`; líneas con artículo, cantidad, costo e importe |
| `cli.fn_historial_listar(p_paciente_id, p_desde, p_hasta, p_limite, p_documentos, p_insumos)` | **Firma nueva (6 parámetros).** Con `p_insumos` (la API lo pasa si el rol tiene EGR-02 · `VER`) agrega `CONSUMO`: "Consumo N.º N", artículos × cantidad, médico de la atención, estado, total al costo y sucursal, de todas las sucursales. La firma de 5 parámetros queda **obsoleta** (comentario en la base); se quita en la Fase 10 junto con la de 4, con autorización |
| `seg.pantalla` | V039 habilita EGR-02 |

API de la Fase 7:
- `api/egr/gastos`: `GET` (listado con tope; filtros desde, hasta, origen, categoría, proveedor, estado, texto), `GET {id}` (con el historial de comprobantes si es manual), `GET opciones` (categorías no de sistema y proveedores activos), `POST` multipart (`archivo` opcional; tope de 12 MB), `PUT {id}` (EDITAR), `POST {id}/anular` (ANULAR, sin caché), `POST {id}/comprobante` (EDITAR, multipart), `GET comprobantes/{id}/archivo` y `/ver` (VER; `nosniff`, `no-store`, `inline` en ver).
- `api/egr/consumos`: `GET` y `GET {id}` (VER), `GET articulos` (CREAR), `GET pacientes` (VER), `GET atenciones/{id}` (CREAR), `POST` (CREAR; "Consumo N.º N registrado."), `POST {id}/anular` (ANULAR, sin caché).
- El almacén admite dos carpetas: `adjuntos/` y `comprobantes/` (`ClaveAlmacen`). Si guardar el comprobante en la base falla, el archivo recién subido se borra del almacén; si el archivo de un comprobante falta en el almacén → 404.

### `rep` (Fase 8A: V040; Fase 8B: V041)

Especificación §4.9. Solo funciones `STABLE` de lectura que devuelven `jsonb`, sin tablas ni bloqueos. Los ingresos son los documentos **vigentes** sin ISV; los anulados se informan aparte. El ISV de los recibos se informa aparte y **no** suma a los ingresos. Los egresos son los vigentes. **Decisiones del usuario (2026-12-11):**
- "Todas" = el administrador o un usuario asignado a todas las sucursales activas; incluye el historial de las inactivas.
- REP-01 por forma de pago muestra lo cobrado con ISV, en la columna "Cobrado (ISV incluido)".
- REP-03: el egreso `DOCUMENTO` (insumos no cobrados) va con el consumo interno, como dato informativo, sin restarse.
- REP-05: los saltos se calculan sobre la serie completa del tipo de recibo (todas las sucursales).
- REP-04 y REP-05 sin tope.
- REP-06 sigue la regla general de sucursal.
- En la bitácora solo queda la impresión de REP-06.
- El Excel de REP-04 exige REP-04 · `IMPRIMIR`.

| Objeto | Descripción |
|---|---|
| `ix_documento_fecha`, `ix_egreso_fecha` | Índices por fecha sin sucursal (filtro "Todas") |
| `rep.fn_usuario_tiene_todas(usuario) → boolean` | Administrador, o asignado a todas las sucursales activas |
| `rep.fn_sucursal_resolver(usuario, sesion, sucursal, todas) → integer` | Sucursal del reporte: `NULL` con "Todas" (51801 si no las tiene); la pedida si es del usuario y está activa (51802); si no se pide, la de la sesión |
| `rep.fn_opciones(usuario, sesion)` | `{sucursalActivaId, sucursales[], todas, mostrarFiltro}`. `mostrarFiltro`: más de una sucursal activa y (más de una sucursal del usuario o "todas") |
| `rep.fn_sucursal_filtro(id)` | `{sucursalId, codigo, nombre}`; con `NULL`, "Todas las sucursales" |
| `rep.fn_encabezado(sucursal)` | Encabezado de la impresión: nombre, RTN, correo, logo del login y colores del consultorio; dirección y teléfono de la sucursal (con "Todas", los del consultorio) |
| `rep.fn_rango_validar(desde, hasta)` (51803), `rep.fn_periodo_validar(anio, mes) → date` (51808) | Validaciones comunes |
| `rep.fn_documentos(suc, desde, hasta, tipo) SETOF fac.documento` | Documentos del rango de cualquier estado |
| `rep.fn_ingresos(p_sucursal_id, p_desde, p_hasta, p_tipo, p_agrupar)` | **REP-01.** 51804 tipo, 51805 agrupación. `resumen` (documentos, facturas, recibos, ingresos por tipo, exento, gravado 15 y 18, ISV de facturas y de recibos, cobrado), `anulados {cantidad, total}` y `grupos`: `DIA`, `TIPO` o `MEDICO` (ingresos, ISV y cobrado; "Sin médico" al final); `FORMA_PAGO` (lo cobrado); `SERVICIO` (clave `S#`/`A#`, cantidad, subtotal, descuento e ingresos, solo las líneas cobradas) |
| `rep.fn_egresos_base(...)`, `rep.fn_egresos(p_sucursal_id, p_desde, p_hasta, p_origen, p_categoria_gasto_id, p_proveedor_id, p_agrupar, p_limite)` | **REP-02.** 51805, 51806. `resumen {cantidad, total, porOrigen[MANUAL, COMPRA, CONSUMO, DOCUMENTO]}`, `grupos` por `FECHA`, `CATEGORIA`, `PROVEEDOR` ("Sin proveedor" al final) u `ORIGEN` (etiqueta = código; el frontend la traduce) y `detalle {items, totalFilas, limite, truncado}` |
| `rep.fn_utilidad_dias(desde, hasta, corte DEFAULT NULL)` | **La única consulta de REP-03** (V056): una fila por **día** y sucursal. Con `corte` (hora), solo los documentos emitidos hasta esa hora de cada día; los egresos no guardan hora y van completos |
| `rep.fn_utilidad_filas(desde, hasta)` | La suma de `rep.fn_utilidad_dias` por mes (desde V056; mismo resultado que en V040): una fila por mes y sucursal con ingresos, ISV, gastos manuales, compras, consumo interno e insumos no cobrados |
| `rep.fn_utilidad_cifras(...)` | Cifras de un mes o del total: `utilidad = ingresos − gastos manuales − compras`; `consumoInterno`, `insumosNoCobrados` y `consumoInsumos` informativos |
| `rep.fn_utilidad(p_sucursal_id, p_desde_mes, p_hasta_mes)` | **REP-03:** `{meses[], total}`, con los meses vacíos en cero. 51807 si el rango no es válido o pasa de 60 meses |
| `rep.fn_utilidad_mes_json(anio, mes)` | **Para la foto del cierre (Fase 9):** `{anio, mes, generado, consolidado, sucursales[]}`, de `rep.fn_utilidad_filas` |
| `rep.fn_cai_saltos(cai, desde, hasta)` | Números del rango del CAI no emitidos entre el primero y el último del mes |
| `rep.fn_contador_sar(p_sucursal_id, p_anio, p_mes)` | **REP-04:** `cais[]` (CAI, rango, fecha límite, primer y último número, emitidas, vigentes, anuladas, montos y `saltos[{desde, hasta, cantidad}]` con números SAR), `facturas[]` (las anuladas en cero) y `totales`. Sin tope |
| `rep.fn_recibo_saltos(tipo, desde, hasta)` | Saltos de la serie completa del tipo de recibo; `cambio {fecha, usuario, valorAnterior, valorNuevo}` cuando un cambio del correlativo en CFG-03 lo cubre (anterior ≤ desde y nuevo > hasta) |
| `rep.fn_recibos(p_sucursal_id, p_anio, p_mes)` | **REP-05:** `tipos[]` (primer y último número, emitidos, vigentes, anulados, ingresos, ISV, total y `saltos[{desde, hasta, cantidad, coincideCambio, cambio}]`), `recibos[]` y `totales`. Sin tope |
| `rep.fn_historial_financiero(p_sucursal_id, p_paciente_id, p_desde, p_hasta, p_limite)` | **REP-06:** paciente (51301 si no existe), `documentos` con sus pagos y `consumos` con sus líneas (cada uno con tope) y `totales` (documentos, anulados, facturas, recibos, total, pagos por forma e insumos al costo) |
| `rep.fn_historial_financiero_imprimir(suc, paciente, desde, hasta, usuario, ip)` | Tope de 5000 y bitácora REP-06 · `IMPRIMIR` sobre `pac.paciente`, con detalle `{desde, hasta, sucursalId}` (sin montos) |
| `seg.pantalla` | V040 habilita REP-01 a REP-06 |

API de la Fase 8A (`api/rep`; filtros comunes `sucursalId` y `todas`; sin ellos, la sucursal de la sesión):
- `GET opciones`: VER en cualquiera de REP-01 a REP-06 (`PermisoEnAlguna`).
- `GET ingresos` (REP-01 · `VER`; desde, hasta, tipo, agrupar) e `ingresos/impresion` (`IMPRIMIR`).
- `GET egresos/opciones` (categorías y proveedores), `egresos` (desde, hasta, origen, categoriaGastoId, proveedorId, agrupar; detalle con tope de 200) y `egresos/impresion` (tope de 5000). REP-02.
- `GET utilidad` y `utilidad/impresion` (desde y hasta: primer día de cada mes). REP-03.
- `GET contador`, `contador/impresion` y `contador/excel` (anio, mes). REP-04. El Excel exige `IMPRIMIR`: ClosedXML, hojas "Resumen", "Facturas" y "Saltos", nombre `REP-04_yyyy-MM.xlsx` y `Cache-Control: no-store`.
- `GET recibos` y `recibos/impresion` (anio, mes). REP-05.
- `GET pacientes?texto` (REP-06 · `VER`), `GET historial/{pacienteId}` (`VER`; desde, hasta; tope de 200, sin bitácora) y `POST historial/{pacienteId}/impresion` (`IMPRIMIR`; queda en la bitácora).
- Las impresiones devuelven `{encabezado, reporte}`.

#### Fase 8B: REP-07 a REP-10 y DSH-01 (V041)

**Decisiones del usuario (2026-12-11):** REP-07 solo con la existencia actual, sin los artículos en cero (incluye los inactivos con existencia distinta de cero, como INV-01; los que no controlan inventario no salen); REP-09 solo con los consumos de EGR-02; en REP-10, "consumidos" suma el consumo interno y las líneas no cobradas, con un ranking de 10, 20 (por omisión) o 50; DSH-01 con un permiso por bloque (ingresos REP-01 · `VER`, citas PAC-02 · `VER`, existencias INV-05 · `VER`, CAI FAC-01 · `VER` o CFG-02 · `VER`), en Inicio (sin exigir DSH-01) y en su ruta; las citas del día son las de toda la sucursal, y si el usuario está ligado a un médico, la casilla "Solo mis citas" viene marcada por omisión.

| Objeto | Descripción |
|---|---|
| `ix_movimiento_fecha`, `ix_consumo_fecha` | Índices por fecha sin sucursal (filtro "Todas") |
| `rep.fn_existencias_base(suc, categoria, texto)` | Existencias distintas de cero de artículos con control de inventario (una fila por sucursal con "Todas"), con `valor` = round(cantidad × costo promedio, 2) solo si es positiva, y el `item` en JSON |
| `rep.fn_existencias_valorizadas(p_sucursal_id, p_categoria_articulo_id, p_texto, p_limite)` | **REP-07:** `resumen {articulos, unidades, valor, negativas, unidadesNegativas}`, `categorias[]` (solo las positivas), `existencias` y `negativas` (cada una `{items, totalFilas, limite, truncado}`; las negativas sin valor) |
| `rep.fn_movimientos_base(...)`, `rep.fn_movimientos_inventario(p_sucursal_id, p_desde, p_hasta, p_tipo, p_articulo_id, p_limite)` | **REP-08:** 51803, 51809 tipo, 51811 artículo. `resumen {movimientos, entradas, salidas, valorEntradas, valorSalidas}`, `tipos[]` (los seis, en orden fijo, aunque estén en cero), `articulo` del filtro y `detalle` cronológico con documento (`inv.fn_movimiento_documento`), entrada o salida, costo guardado, valor, existencia resultante y usuario |
| `rep.fn_consumos_base(...)`, `rep.fn_consumo_interno(p_sucursal_id, p_desde, p_hasta, p_agrupar, p_limite)` | **REP-09:** 51803, 51805. Líneas de `egr.consumo` vigentes (no las no cobradas de documentos). `resumen {consumos, lineas, unidades, valor}`, `anulados {cantidad, total}`, `grupos` por `ARTICULO` (de mayor a menor valor) o `PACIENTE` (por nombre, "Sin paciente" al final) y `detalle` de líneas con tope |
| `rep.fn_articulos_mas_movidos(p_sucursal_id, p_desde, p_hasta, p_top)` | **REP-10:** 51803, 51810. `vendidos {resumen {articulos, unidades, ingresos}, items[]}`: líneas cobradas de artículos en documentos vigentes, por cantidad e ingresos (sin ISV). `consumidos {resumen {articulos, unidades, valor}, items[]}`: consumo interno vigente + líneas no cobradas de documentos vigentes, con `cantidadConsumo`, `cantidadNoCobrada` y valor al costo guardado. Cada item con su `posicion`; el resumen cuenta todos |
| `rep.fn_dashboard(p_sucursal_id, p_usuario_id, p_ingresos, p_citas, p_existencias, p_cai, p_solo_mis_citas, p_limite_citas, p_limite_existencias)` | **DSH-01**, de la sucursal de la sesión. Cada bloque en `NULL` si su parámetro es `false`. `ingresos {dia, mes}` (documentos, ingresos sin ISV y cobrado; vigentes; el mes hasta hoy); `citas {medicoUsuario, soloMias, total, programadas, atendidas, canceladas, items, limite, truncado}` de hoy (con `p_solo_mis_citas` y el usuario ligado a un médico, solo las de ese médico); `existencias {agotados, bajoMinimo, items, limite, truncado}` (como INV-05 · `ALERTA`: desde V042, solo cuenta como agotado lo que tuvo movimientos en la sucursal); `cai {alertaDias, alertaNumeros, activo}` con el CAI de factura activo de la sucursal en crudo (`NULL` si no hay) |
| `seg.pantalla` | V041 habilita REP-07 a REP-10 y DSH-01 |

API de la Fase 8B:
- `api/rep` (mismo filtro de sucursal): `GET existencias/opciones` (categorías de artículo), `existencias` y `existencias/impresion` (categoriaArticuloId, texto). REP-07.
- `GET articulos?texto` (artículos con control de inventario, activos o no, con tope), `movimientos` y `movimientos/impresion` (desde, hasta, tipo, articuloId). REP-08.
- `GET consumo` y `consumo/impresion` (desde, hasta, agrupar). REP-09.
- `GET mas-movidos` y `mas-movidos/impresion` (desde, hasta, top; 20 por omisión). REP-10.
- `GET opciones` acepta también REP-07 a REP-10 · `VER`.
- En pantalla, las listas llevan un tope de 200; en la impresión, de 5000. Las impresiones de la 8B no quedan en la bitácora.
- `GET api/dsh?soloMisCitas` (por omisión `true`): entra quien tenga DSH-01 · `VER` o el permiso de algún bloque (`PermisoEnAlguna`); sin ninguno, 403. `DashboardService` decide los bloques con los permisos del rol, y calcula el estado y las alertas del CAI con `EstadoCai`, la misma regla que CFG-02 y FAC-01: `{tieneCai, estado, proximoNumero, fechaLimite, numerosRestantes, diasRestantes, alertas[]}`. Sin CAI activo, `tieneCai = false` con un aviso.

#### Indicadores y gráficas del dashboard (V056)

**Decisiones del usuario (2026-12-12):** semana de lunes a domingo; se compara el **mismo tramo** del período anterior; los pacientes nuevos son de todo el consultorio (el paciente no tiene sucursal); los atendidos son personas distintas. **Hoy** se compara hasta la hora actual contra ayer hasta la misma hora, salvo los gastos (ayer completo).

| Objeto | Descripción |
|---|---|
| `ix_atencion_sucursal_fecha`, `ix_paciente_fecha_creacion` | Índices por fecha para las series |
| `rep.fn_dashboard_cifras(sucursal, desde, hasta, corte)` | `{documentos, ingresos, gastos, utilidad}` con `rep.fn_utilidad_dias` y `rep.fn_utilidad_cifras`; gastos = manuales + compras |
| `rep.fn_dashboard_atendidos(sucursal, desde, hasta, corte)` | Personas distintas con atención en el rango |
| `rep.fn_dashboard_periodos(periodo, hoy)` | Los 30 días, 12 semanas o 12 meses de la gráfica, con el actual hasta hoy. 51812 |
| `rep.fn_dashboard_indicadores(sucursal, pacientes, ingresos, utilidad, ahora)` | `{hoy, hora, sucursal, periodos {dia, semana, mes}}`; cada período con sus fechas, las del anterior y `{actual, anterior}` de `pacientes`, `ingresos` (más `documentos`), `gastos` y `utilidad`. `NULL` lo que el rol no puede ver. Si el mes anterior no tiene ese día, llega a su último día |
| `rep.fn_dashboard_pacientes(sucursal, periodo, ahora)` | Serie `{desde, hasta, atenciones, nuevos}` |
| `rep.fn_dashboard_ingresos(sucursal, periodo, gastos, ahora)` | Serie `{desde, hasta, documentos, ingresos}`; con `gastos`, también `gastos` y `utilidad` |

`ahora` es solo para las pruebas (por omisión `cfg.fn_ahora()`). Con `sucursal` en `NULL`, todas.

API (filtro de sucursal de los reportes: `sucursalId` o `todas`):
- `GET api/dsh/opciones` y `GET api/dsh/indicadores`: `VER` en PAC-01, CLI-05, REP-01 o REP-03.
- `GET api/dsh/graficas/pacientes?periodo` (PAC-01 o CLI-05 · `VER`), `graficas/ingresos` (REP-01 · `VER`) y `graficas/utilidad` (REP-03 · `VER`). `periodo`: `DIA` (por omisión), `SEMANA` o `MES`.
- `GET api/dsh` ya no trae el bloque de ingresos (lo reemplaza el indicador) ni se abre con REP-01: pide `p_ingresos = false` a `rep.fn_dashboard`.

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
| `seg.fn_sesion_validar(p_usuario_id, p_version_sesion) → boolean` | Usuario y rol activos y versión de sesión vigente (Fase 1; desde la Fase 2 la API usa `fn_sesion_obtener`) |
| `seg.fn_usuario_obtener_actual(p_usuario_id)` | Datos del usuario de la sesión, con `es_administrador` |

#### Fase 2: pantallas y permisos (V006)

| Objeto | Descripción |
|---|---|
| `seg.modulo` | 10 módulos (`codigo` de 3 letras minúsculas, `nombre`, `orden` del menú) |
| `seg.pantalla` | 46 pantallas (47 desde V028, con CFG-06): `codigo` (`^[A-Z]{3}-[0-9]{2}$`), `modulo_id`, `nombre`, `ruta` (`/<módulo>/<código>`), `orden`, `habilitada`. Solo SEG-02, SEG-03, SEG-04 y SEG-06 están habilitadas; cada fase habilita las suyas. SEG-01 y SEG-05 no llevan permisos (login y cambio de contraseña son de cualquier usuario). IMP-01 a IMP-04 y FAC-02 usan el permiso de su pantalla de origen |
| `seg.pantalla_accion` | 118 pares pantalla–acción aplicables (122 hoy, §11). `accion IN ('VER','CREAR','EDITAR','ANULAR','IMPRIMIR','RECIBO','SIN_STOCK')` |
| `seg.rol_permiso` | `(rol_id, pantalla_id, accion)` → `permitido`, fecha y usuario de modificación. FK a `pantalla_accion`: solo acciones aplicables. Quitar un permiso pone `permitido = false` (nada se borra) |
| `ix_bitacora_pantalla_codigo_fecha`, `ix_bitacora_accion_fecha` | Filtros de SEG-06 |
| `seg.fn_permisos_rol(p_rol_id)` | Permisos **efectivos**: el rol `es_sistema` tiene todos (F2-1); un rol inactivo, ninguno. La usa la autorización de la API |
| `seg.fn_permiso_tiene(p_rol_id, p_pantalla_codigo, p_accion)` | Un permiso puntual, sin caché (la API la usa para `ANULAR`) |
| `seg.fn_menu(p_rol_id)` | Pantallas **habilitadas** con `VER`, con su módulo, ruta y acciones |

#### Fase 2: usuarios (V007)

| Objeto | Descripción |
|---|---|
| `seg.fn_administradores_bloquear()` | `pg_advisory_xact_lock(hashtext('seg.administradores'))`: serializa las reglas sobre el conjunto de administradores |
| `seg.fn_hay_otro_administrador(p_usuario_id)` | Otro usuario activo con rol de sistema activo |
| `seg.fn_rol_verificar_asignable(p_rol_id)` | `FOR SHARE`; 51006 si no existe, 51008 si está inactivo |
| `seg.fn_usuario_json(p_usuario_id)` | Foto del usuario para la bitácora (sin hash) |
| `seg.fn_sesion_obtener(p_usuario_id, p_version_sesion)` | `valida`, `rol_id`, `debe_cambiar_contrasena`, `es_administrador`. La API la llama en cada petición con token; el rol sale de la base, no del token |
| `seg.fn_usuario_obtener_hash(p_usuario_id)` | Hash para verificar la contraseña actual en SEG-05 |
| `seg.fn_usuario_listar(p_texto, p_rol_id, p_activo, p_limite)` | Búsqueda sin tildes (`unaccent`) por usuario, nombre o correo; `total_filas` con `count(*) OVER ()` para el tope |
| `seg.fn_usuario_obtener(p_usuario_id)` | Un usuario |
| `seg.fn_usuario_crear(...)` | `debe_cambiar_contrasena = true`; 51008 con rol inactivo. Bitácora SEG-02 `CREAR` |
| `seg.fn_usuario_editar(...)` | Nombre, correo, rol. Cambiar el rol sube `version_sesion`. 51005 si se le quita el rol de sistema al último administrador. Bitácora `EDITAR` con `{antes, despues}` |
| `seg.fn_usuario_cambiar_estado(...)` | 51004 autodesactivación; 51005 último administrador; 51008 activar con rol inactivo. Bitácora `ACTIVAR` / `DESACTIVAR` |
| `seg.fn_usuario_resetear_contrasena(...)` | Hash temporal, `debe_cambiar_contrasena = true`, `version_sesion + 1`, desbloquea. Bitácora `RESETEAR_CONTRASENA` (sin la contraseña) |
| `seg.fn_usuario_cambiar_contrasena(...) → integer` | Hash nuevo, quita la marca, `version_sesion + 1`; devuelve la versión nueva. Bitácora SEG-05 |

#### Fase 2: roles, permisos y bitácora (V008)

| Objeto | Descripción |
|---|---|
| `seg.fn_rol_json`, `seg.fn_rol_listar()` | Roles con usuarios activos y totales |
| `seg.fn_rol_crear(...)` | `es_sistema` siempre `false` |
| `seg.fn_rol_editar(...)` | Nombre y descripción |
| `seg.fn_rol_cambiar_estado(...)` | 51007 si tiene usuarios activos (por eso el rol de sistema nunca se desactiva: siempre tiene al menos un administrador activo) |
| `seg.fn_pantalla_listar()` | Pantallas con sus acciones aplicables en orden canónico (matriz de SEG-04) |
| `seg.fn_permisos_guardar(p_rol_id, p_permisos jsonb, ...)` | Guarda la matriz completa del rol: 51009 rol de sistema; 51010 formato o acción no aplicable. Lo que no viene queda `permitido = false`. Bitácora SEG-04 `EDITAR` con listas `antes`/`despues`, solo si algo cambió |
| `seg.fn_bitacora_listar(p_desde, p_hasta, p_usuario_id, p_pantalla, p_accion, p_pagina, p_tamano)` | Página de la bitácora con `total_filas` |
| `seg.fn_bitacora_acciones()` | Acciones distintas registradas (filtro de SEG-06) |

La matriz de SEG-04 lee los permisos **guardados** (`seg.rol_permiso` con `permitido`), no los efectivos, para no perder los de un rol inactivo al guardarlo.

**Nota:** V002 se aplicó sin el trigger contra `TRUNCATE` porque el candado del MCP confundía `BEFORE TRUNCATE` con una sentencia. Se corrigió el candado y V005 agregó el trigger.

## 10. Catálogo de códigos de error

Cada código: esquema, regla, `HINT` y función que lo lanza. Los errores del login que decide la API (credenciales, inactivo) no tienen código: son `ReglaNegocioException`.

| Código | HINT | Mensaje | Lanzado por |
|---|---|---|---|
| 51001 | — (422) | La bitácora no se modifica ni se borra. | `seg.fn_bitacora_proteger` (trigger de `seg.bitacora`) |
| 51002 | `BLOQUEADO` (423) | La cuenta está bloqueada por intentos fallidos. Intente de nuevo después de las HH:MI. | `seg.fn_login_registrar_exito` |
| 51003 | `NO_ENCONTRADO` (404) | El usuario no existe. | `seg.fn_login_registrar_fallo`, `seg.fn_login_registrar_exito`, funciones de usuario de V007 |
| 51004 | — (422) | No puede desactivar su propio usuario. | `seg.fn_usuario_cambiar_estado` |
| 51005 | — (422) | No se puede desactivar al último administrador activo. / No se puede quitar el rol de administrador al último administrador activo. | `seg.fn_usuario_cambiar_estado`, `seg.fn_usuario_editar` |
| 51006 | `NO_ENCONTRADO` (404) | El rol no existe. | `seg.fn_rol_verificar_asignable`, funciones de rol y permisos |
| 51007 | — (422) | No se puede desactivar el rol "X": tiene N usuario(s) activo(s). | `seg.fn_rol_cambiar_estado` |
| 51008 | — (422) | El rol "X" está inactivo y no se puede asignar. / … active el rol o asigne otro antes de activar el usuario. | `seg.fn_rol_verificar_asignable`, `seg.fn_usuario_cambiar_estado` |
| 51009 | — (422) | Los permisos del rol administrador no se editan: tiene todos los permisos. | `seg.fn_permisos_guardar` |
| 51010 | — (422) | La lista de permisos no tiene el formato esperado. / La acción X no aplica a esa pantalla. | `seg.fn_permisos_guardar` |
| 51011 | — (422) | El médico "X" está inactivo y no se puede ligar. | `seg.fn_usuario_medico_ligar` |
| 51012 | — (422) | El médico "X" ya está ligado al usuario Y. | `seg.fn_usuario_medico_ligar` (y `uq_usuario_medico_id` en el middleware) |
| 51013 | — (422) | Elija al menos una sucursal para el usuario. | `seg.fn_usuario_sucursales_guardar` |
| 51014 | — (422) | Una de las sucursales elegidas no existe o está inactiva. | `seg.fn_usuario_sucursales_guardar` |
| 51015 | — (422) | No tiene acceso a esa sucursal o está inactiva. | `seg.fn_login_sucursal_resolver`, `seg.fn_login_registrar_exito`, `seg.fn_sesion_cambiar_sucursal` |
| 51016 | — (422) | No tiene una sucursal activa asignada. Consulte con el administrador. | `seg.fn_login_sucursal_resolver` |

Errores de la API sin código (Fase 2): contraseña actual incorrecta, política de contraseñas (con la lista en `errors`) y contraseña igual a la actual → 422; sin permiso o con cambio de contraseña pendiente → 403. Los duplicados `uq_usuario_nombre_usuario` y `uq_rol_nombre` (23505) se traducen a mensaje de negocio.

| 51101 | — (422) | El nombre del consultorio es obligatorio. | `cfg.fn_consultorio_editar` |
| 51102 | — (422) | El RTN debe tener 14 dígitos, sin guiones. | `cfg.fn_consultorio_editar` |
| 51103 | — (422) | El logo debe ser el de login o el de factura. / … PNG o JPEG. / … más de 512 KB. | `cfg.fn_consultorio_logo_guardar` |
| 51104 | — (422) | El color primario/secundario debe tener el formato #RRGGBB. | `cfg.fn_consultorio_colores_guardar` |
| 51105 | — (422) | El CAI debe tener el formato XXXXXX-…-XX (hexadecimal). | `cfg.fn_cai_validar` |
| 51106 | — (422) | El establecimiento y el punto de emisión llevan 3 dígitos, y el tipo 2. | `cfg.fn_cai_validar` |
| 51107 | — (422) | El rango debe ir de 1 a 99999999 y el final no puede ser menor que el inicial. | `cfg.fn_cai_validar` |
| 51108 | — (422) | El número siguiente debe estar dentro del rango. | `cfg.fn_cai_validar` |
| 51109 | — (422) | La fecha límite de emisión debe ser hoy o una fecha posterior. | `cfg.fn_cai_validar` |
| 51110 | `NO_ENCONTRADO` (404) | El tipo de documento no existe. | `cfg.fn_tipo_documento_editar` |
| 51111 | — (422) | El nombre del tipo de documento es obligatorio. | `cfg.fn_tipo_documento_editar` |
| 51112 | — (422) | La factura SAR toma su numeración del CAI (Parámetros SAR). | `cfg.fn_tipo_documento_editar` |
| 51113 | — (422) | El prefijo admite de 1 a 10 letras, números o guiones. | `cfg.fn_tipo_documento_editar` |
| 51114 | — (422) | El correlativo del recibo solo puede subir… / no puede pasar de 999999. | `cfg.fn_tipo_documento_editar` |
| 51115 | — (422) | El rango se cruza con el del CAI X (desde–hasta). | `cfg.fn_cai_validar` |
| 51116 | — (422) | Ese CAI ya está registrado. | `cfg.fn_cai_validar` (y `uq_cai_cai` en el middleware) |
| 51117 | `NO_ENCONTRADO` (404) | El CAI no existe. | `cfg.fn_cai_corregir` |
| 51118 | — (422) | Solo se corrige el CAI activo. | `cfg.fn_cai_corregir` |
| 51119 | — (422) | El CAI ya tiene facturas emitidas y no se puede corregir. | `cfg.fn_cai_corregir` |
| 51120 | `NO_ENCONTRADO` (404) | El parámetro X no existe. | `cfg.fn_parametro_valor`, `cfg.fn_parametros_guardar` |
| 51121 | — (422) | Valor no válido para el parámetro (opción, entero fuera de rango, hora) o lista mal formada. | `cfg.fn_parametro_normalizar`, `cfg.fn_parametros_guardar` |
| 51122 | — (422) | La hora de inicio de la agenda debe ser anterior a la hora de fin. | `cfg.fn_parametros_guardar` |
| 51123 | — (422) | El mes MM/YYYY está cerrado. | `cfg.fn_periodo_verificar_abierto` |
| 51124 | — (422) | El establecimiento del CAI debe ser el de la sucursal (X). | `cfg.fn_cai_establecimiento_validar` |
| 51130 | — (422) | El código lleva de 2 a 10 letras o números, sin espacios. | `cfg.fn_sucursal_validar` |
| 51131 | — (422) | El nombre es obligatorio. | `cfg.fn_sucursal_validar` |
| 51132 | — (422) | El establecimiento SAR lleva 3 dígitos. | `cfg.fn_sucursal_validar` |
| 51133 | — (422) | Ya existe una sucursal con el código X. | `cfg.fn_sucursal_validar` |
| 51134 | — (422) | Ya existe una sucursal con ese nombre. | `cfg.fn_sucursal_validar` |
| 51135 | — (422) | Ya existe una sucursal con el establecimiento X. | `cfg.fn_sucursal_validar` |
| 51136 | `NO_ENCONTRADO` (404) | La sucursal no existe. | `cfg.fn_sucursal_editar`, `cfg.fn_sucursal_cambiar_estado` |
| 51137 | — (422) | La sucursal ya tiene CAI registrados: su establecimiento no se puede cambiar. | `cfg.fn_sucursal_editar` |
| 51138 | — (422) | Es la única sucursal activa: no se puede desactivar. | `cfg.fn_sucursal_cambiar_estado` |
| 51139 | — (422) | La sucursal no existe o está inactiva. | `cfg.fn_sucursal_verificar_activa` |
| 51140 | — (422) | La sucursal tiene una caja abierta: ciérrela antes de desactivar la sucursal. | `cfg.fn_sucursal_cambiar_estado` |
| 51141 | — (422) | Los meses se cierran en orden: el siguiente por cerrar es MM/YYYY. | `cfg.fn_mes_cerrar` |
| 51142 | — (422) | El mes MM/YYYY todavía no termina: se podrá cerrar desde el DD/MM/YYYY. | `cfg.fn_mes_cerrar` |
| 51143 | — (422) | El motivo de la reapertura es obligatorio (hasta 500 caracteres). | `cfg.fn_mes_reabrir` |
| 51144 | — (422) | Solo se reabre el último mes cerrado: MM/YYYY. / No hay un mes cerrado que se pueda reabrir. | `cfg.fn_mes_reabrir` |
| 51145 | — (422) | Los cierres de mes y su historial no se modifican ni se borran. | `cfg.fn_cierre_mes_proteger` |
| 51146 | `NO_ENCONTRADO` (404) | El cierre no existe. | `cfg.fn_cierre_foto` |
| 51147 | — (422) | Indique un mes válido (mes de 1 a 12 y año de 2000 a 2100). | `cfg.fn_cierre_mes_validar` |

| 51201 | `NO_ENCONTRADO` (404) | El impuesto no existe. | `cat.fn_impuesto_editar`, `cat.fn_impuesto_verificar` |
| 51202 | — (422) | El nombre es obligatorio. | Funciones de crear y editar de `cat` |
| 51203 | — (422) | Ya existe un(a) X con ese nombre. | Funciones de crear y editar de `cat` (y los `uq_*_nombre` en el middleware) |
| 51204 | — (422) | El porcentaje debe ser mayor que 0 y hasta 100, con dos decimales como máximo. | `cat.fn_impuesto_editar` |
| 51205 | — (422) | El porcentaje del impuesto exento es 0 % y no se edita. | `cat.fn_impuesto_editar` |
| 51206 | `NO_ENCONTRADO` (404) | La categoría de artículos no existe. | Funciones de `cat.categoria_articulo`, `cat.fn_categoria_articulo_verificar` |
| 51207 | — (422) | No se puede desactivar la categoría "X": tiene N artículo(s) activo(s). | `cat.fn_categoria_articulo_cambiar_estado` |
| 51208 | `NO_ENCONTRADO` (404) | El servicio no existe. | Funciones de `cat.servicio` |
| 51209 | — (422) | El precio sin ISV debe ser mayor que 0, con dos decimales como máximo. | `cat.fn_servicio_validar`, `cat.fn_articulo_validar` |
| 51210 | — (422) | La categoría "X" está inactiva: actívela o elija otra. | `cat.fn_categoria_articulo_verificar` (crear, activar o cambiar de categoría un artículo) |
| 51211 | `NO_ENCONTRADO` (404) | El artículo no existe. | Funciones de `cat.articulo` |
| 51212 | — (422) | El costo promedio no puede ser negativo (use 0 para muestras médicas). | `cat.fn_articulo_validar` |
| 51213 | — (422) | Existencia mínima no válida, o con mínima sin controlar inventario. | `cat.fn_articulo_validar` |
| 51214 | — (422) | El costo promedio y el control de inventario solo se editan mientras el artículo no tiene movimientos. | `cat.fn_articulo_editar` |
| 51215 | — (422) | Ya existe un artículo con el código X. | `cat.fn_articulo_validar` (y `uq_articulo_codigo`) |
| 51216 | `NO_ENCONTRADO` (404) | El médico no existe. | Funciones de `cat.medico`, `seg.fn_usuario_medico_ligar` |
| 51217 | — (422) | Ya existe un médico con el número de colegiación X. | `cat.fn_medico_validar` (y `uq_medico_numero_colegiacion`) |
| 51218 | — (422) | La imagen debe ser la firma o el sello / PNG o JPEG / de hasta 512 KB. | `cat.fn_medico_imagen_guardar` |
| 51219 | `NO_ENCONTRADO` (404) | La forma de pago no existe. | Funciones de `cat.forma_pago` |
| 51220 | — (422) | La forma de pago en efectivo no se desactiva: es la que cuenta en la caja. | `cat.fn_forma_pago_cambiar_estado` |
| 51221 | — (422) | Debe quedar al menos una forma de pago activa. | `cat.fn_forma_pago_cambiar_estado` |
| 51222 | `NO_ENCONTRADO` (404) | La categoría de gasto no existe. | `cat.fn_categoria_gasto_bloquear_editable` |
| 51223 | — (422) | La categoría "X" es del sistema y no se edita ni se desactiva. | `cat.fn_categoria_gasto_bloquear_editable` |
| 51224 | `NO_ENCONTRADO` (404) | El proveedor no existe. | Funciones de `cat.proveedor` |
| 51225 | — (422) | El RTN debe tener 14 dígitos, sin guiones. | `cat.fn_proveedor_validar` |
| 51226 | — (422) | Ya existe un proveedor con el RTN X. | `cat.fn_proveedor_validar` (y `uq_proveedor_rtn`) |
| 51301 | `NO_ENCONTRADO` (404) | El paciente no existe. | `pac.fn_paciente_editar`, `pac.fn_cita_validar` |
| 51302 | — (422) | Identificación incompleta o con formato inválido (identidad 13 dígitos; pasaporte letras y números, hasta 20). | `pac.fn_identificacion_normalizar` |
| 51303 | — (422) | Los nombres y los apellidos son obligatorios. | `pac.fn_paciente_validar` |
| 51304 | `CONFIRMAR:DUPLICADO` (409) | Ya existe un paciente con los mismos nombres, apellidos y fecha de nacimiento: … ¿Guardar de todos modos? | `pac.fn_paciente_validar` |
| 51305 | — (422) | Fecha de nacimiento obligatoria, no futura y desde 1900. | `pac.fn_paciente_validar` |
| 51306 | — (422) | El RTN debe tener 14 dígitos, sin guiones. | `pac.fn_paciente_validar` |
| 51307 | — (422) | Sexo, tipo de sangre o correo con un valor no válido. | `pac.fn_paciente_validar` |
| 51308 | — (422) | Ya existe un paciente con la identidad/pasaporte X. | `pac.fn_paciente_validar` (y `uq_paciente_identificacion`) |
| 51310 | `NO_ENCONTRADO` (404) | La cita no existe. | `pac.fn_cita_bloquear_programada` |
| 51311 | — (422) | El médico no existe / está inactivo. | `pac.fn_cita_validar` |
| 51312 | — (422) | La fecha y la hora de la cita son obligatorias. | `pac.fn_cita_validar` |
| 51313 | — (422) | La duración de la cita debe estar entre 5 y 240 minutos. | `pac.fn_cita_validar` |
| 51314 | — (422) | No se puede agendar una cita en una fecha u hora que ya pasó. | `pac.fn_cita_validar` |
| 51315 | — (422) | No se atiende los <día>: elija otro día. | `pac.fn_cita_validar` |
| 51316 | — (422) | La cita debe quedar dentro del horario de la agenda, de HH:MM a HH:MM. | `pac.fn_cita_validar` |
| 51317 | — (422) | El médico ya tiene una cita de HH:MM a HH:MM ese día. | `pac.fn_cita_validar`, `pac.fn_cita_error_cruce` (`ex_cita_medico`) |
| 51318 | — (422) | El paciente ya tiene una cita de HH:MM a HH:MM ese día con <médico>. | `pac.fn_cita_validar`, `pac.fn_cita_error_cruce` (`ex_cita_paciente`) |
| 51319 | — (422) | La cita ya está atendida/cancelada: no se puede cambiar. | `pac.fn_cita_bloquear_programada` |
| 51320 | — (422) | El motivo de la cancelación es obligatorio. | `pac.fn_cita_cancelar` |
| 51321 | — (422) | Una cita de un día futuro no se puede marcar como atendida. | `pac.fn_cita_atender` |
| 51322 | — (422) | El motivo es obligatorio (hasta 500 caracteres). | `pac.fn_paciente_cambiar_estado` |
| 51323 | — (422) | El paciente tiene N citas programadas a futuro: cancélelas o atiéndalas antes de desactivarlo. | `pac.fn_paciente_cambiar_estado` |
| 51324 | — (422) | El paciente está inactivo: reactívelo en Pacientes para registrarle citas, atenciones, recetas, incapacidades, antecedentes, documentos o consumos. | `pac.fn_paciente_exigir_activo` (triggers) |
| 51325 | — (422) | El paciente ya está activo/inactivo. | `pac.fn_paciente_cambiar_estado` |
| 51401 | `NO_ENCONTRADO` (404) | El antecedente no existe. | `cli.fn_antecedente_editar` |
| 51402 | — (422) | El tipo de antecedente debe ser alergia, enfermedad crónica, cirugía o medicamento. | `cli.fn_antecedente_validar` |
| 51403 | — (422) | La descripción del antecedente es obligatoria. | `cli.fn_antecedente_validar` |
| 51405 | — (422) | <Signo> debe ser un número / debe estar entre X y Y <unidad> / va sin decimales / admite hasta N decimales. | `cli.fn_signos_validar` |
| 51406 | — (422) | Elija el médico que atiende. / El médico no existe o está inactivo. | `cli.fn_atencion_crear` |
| 51407 | — (422) | Su usuario está ligado a un médico: la atención queda a su nombre. | `cli.fn_atencion_crear` |
| 51408 | — (422) | La cita es de otro paciente. | `cli.fn_atencion_crear` |
| 51409 | — (422) | El motivo de la consulta es obligatorio. | `cli.fn_atencion_validar_textos` |
| 51410 | `NO_ENCONTRADO` (404) | La atención no existe. | `cli.fn_atencion_editar`, `cli.fn_receta_crear`, `cli.fn_atencion_imprimir` |
| 51411 | — (422) | La atención solo se edita el mismo día. Para aclarar algo, use una nota aclaratoria. | `cli.fn_atencion_editar` |
| 51412 | `NO_AUTORIZADO` (403) | Solo el médico que hizo la atención o el administrador pueden editarla. | `cli.fn_atencion_editar` |
| 51413 | — (422) | La presión arterial lleva los dos valores: sistólica y diastólica. | `cli.fn_signos_validar` |
| 51420 | — (422) | La receta debe tener al menos un medicamento. | `cli.fn_receta_crear` |
| 51421 | — (422) | Línea N: escriba el medicamento o elíjalo de los artículos. / el texto es demasiado largo. | `cli.fn_receta_crear` |
| 51422 | — (422) | Línea N: el artículo no existe o está inactivo. | `cli.fn_receta_crear` |
| 51423 | — (422) | Línea N: escriba la dosis o las indicaciones. | `cli.fn_receta_crear` |
| 51424 | `NO_ENCONTRADO` (404) | La receta no existe. | `cli.fn_receta_anular`, `cli.fn_receta_imprimir` |
| 51425 | — (422) | La receta ya está anulada. | `cli.fn_receta_anular` |
| 51426 | — (422) | El motivo de la anulación es obligatorio. | `cli.fn_receta_anular` |
| 51427 | — (422) | La receta no se edita ni se borra; si tiene un error, anúlela y haga otra. | `cli.fn_receta_proteger` (triggers) |
| 51428 | — (422) | La receta está anulada: no se imprime. | `cli.fn_receta_imprimir` |
| 51429 | — (422) | Línea N: la cantidad debe ser un número entero de 1 a 9999. | `cli.fn_receta_crear` |
| 51430 | `NO_ENCONTRADO` (404) | El adjunto no existe. | `cli.fn_adjunto_anular`, `cli.fn_adjunto_descargar` |
| 51431 | — (422) | La atención no existe o es de otro paciente. | `cli.fn_adjunto_crear` |
| 51432 | — (422) | El archivo debe ser PDF, JPG o PNG. / El archivo no tiene nombre. | `cli.fn_adjunto_crear` |
| 51433 | — (422) | El archivo no puede estar vacío ni pesar más de 10 MB. | `cli.fn_adjunto_crear` |
| 51434 | — (422) | El adjunto ya está anulado. | `cli.fn_adjunto_anular` |
| 51435 | — (422) | El motivo de la anulación es obligatorio. | `cli.fn_adjunto_anular` |
| 51440 | — (422) | Indique un rango de fechas válido (desde no puede ser posterior a hasta). | `cli.fn_expediente_imprimir` |
| 51441 | — (422) | El motivo de la eliminación es obligatorio (hasta 500 caracteres). | `cli.fn_historial_eliminar` |
| 51442 | — (422) | Para confirmar, escriba el nombre completo del paciente tal como aparece en el expediente. | `cli.fn_historial_eliminar` |
| 51450 | — (422) | La nota aclaratoria es para atenciones de días anteriores; la de hoy se edita directamente. | `cli.fn_nota_crear` |
| 51451 | `NO_AUTORIZADO` (403) | Solo el médico que hizo la atención o el administrador pueden agregar notas aclaratorias. | `cli.fn_nota_crear` |
| 51452 | — (422) | Escriba la nota aclaratoria (hasta 2000 caracteres). | `cli.fn_nota_crear` |
| 51453 | — (422) | La nota aclaratoria no se edita ni se borra; si hace falta, agregue otra nota. | `cli.fn_nota_aclaratoria_proteger` (trigger) |
| 51455 | `NO_AUTORIZADO` (403) | Solo un médico ligado a su usuario y activo emite constancias e incapacidades. | `cli.fn_constancia_crear` |
| 51456 | `NO_AUTORIZADO` (403) | La incapacidad la emite solo el médico que hizo la atención. | `cli.fn_constancia_crear` |
| 51457 | — (422) | El tipo debe ser constancia o incapacidad. | `cli.fn_constancia_crear` |
| 51458 | — (422) | Escriba el texto de la constancia. / El texto no puede tener más de 2000 caracteres. | `cli.fn_constancia_crear` |
| 51459 | — (422) | La incapacidad se emite solo para atenciones de los últimos 7 días. | `cli.fn_constancia_crear` |
| 51460 | — (422) | Los días de reposo deben ser de 1 a 90. | `cli.fn_constancia_crear` |
| 51461 | — (422) | La fecha de inicio va desde la fecha de la atención hasta 7 días después (dd/mm/aaaa a dd/mm/aaaa). | `cli.fn_constancia_crear` |
| 51462 | `NO_ENCONTRADO` (404) | La constancia no existe. | `cli.fn_constancia_anular`, `cli.fn_constancia_imprimir` |
| 51463 | — (422) | La constancia ya está anulada. | `cli.fn_constancia_anular` |
| 51464 | — (422) | El motivo de la anulación es obligatorio (hasta 500 caracteres). | `cli.fn_constancia_anular` |
| 51465 | `NO_AUTORIZADO` (403) | Solo quien emitió la constancia o el administrador pueden anularla. | `cli.fn_constancia_anular` |
| 51466 | — (422) | La constancia está anulada: no se imprime. | `cli.fn_constancia_imprimir` |
| 51467 | — (422) | La constancia no se edita ni se borra; si tiene un error, anúlela y emita otra. | `cli.fn_constancia_proteger` (trigger) |
| 51501 | — (422) | Los movimientos y los ajustes de inventario no se modifican ni se borran. | `inv.fn_inmutable_proteger` (triggers de `inv.movimiento`, `inv.ajuste`, `inv.ajuste_linea`) |
| 51502 | — (422) | Elija el motivo del ajuste. | `inv.fn_ajuste_registrar` |
| 51503 | — (422) | La observación admite hasta 500 caracteres. | `inv.fn_ajuste_registrar` |
| 51504 | — (422) | El ajuste debe tener al menos un artículo. / Línea N: formato no válido. | `inv.fn_ajuste_registrar` |
| 51505 | — (422) | Línea N: la cantidad debe ser un número entero distinto de 0 (positivo suma, negativo resta), hasta 999999. | `inv.fn_ajuste_registrar` |
| 51506 | — (422) | Línea N: el artículo ya está en otra línea del ajuste. | `inv.fn_ajuste_registrar` |
| 51507 | — (422) | Un ajuste admite hasta 500 artículos. | `inv.fn_ajuste_registrar` |
| 51508 | — (422) | Línea N: elija el artículo. / Línea N: el artículo no existe o está inactivo. | `inv.fn_ajuste_registrar` |
| 51509 | — (422) | Línea N: X no controla inventario. | `inv.fn_ajuste_registrar` |
| 51510 | — (422) | Línea N: el inventario inicial solo suma. | `inv.fn_ajuste_registrar` |
| 51511 | — (422) | Línea N: X ya tiene movimientos en esta sucursal; el inventario inicial es solo para artículos sin movimientos. | `inv.fn_ajuste_registrar` |
| 51512 | — (422) | No hay existencia suficiente de X: hay N y se necesitan M. | `inv.fn_movimiento_aplicar` |
| 51513 | `NO_ENCONTRADO` (404) | El ajuste no existe en esta sucursal. | `inv.fn_ajuste_imprimir` |
| 51514 | — (422) | Indique un rango de fechas válido (desde no puede ser posterior a hasta). | `inv.fn_kardex_validar` |
| 51515 | `NO_ENCONTRADO` (404) | El artículo no existe. | `inv.fn_kardex_validar` |
| 51516 | — (422) | Elija el proveedor. / El proveedor no existe o está inactivo. | `inv.fn_compra_registrar` |
| 51517 | — (422) | Escriba el número de factura del proveedor (hasta 30 caracteres). | `inv.fn_compra_registrar` |
| 51518 | — (422) | Indique la fecha de la factura. / La fecha de la factura no puede ser futura. | `inv.fn_compra_registrar` |
| 51519 | — (422) | La compra debe tener al menos un artículo. / Línea N: formato no válido. | `inv.fn_compra_registrar` |
| 51520 | — (422) | Línea N: la cantidad debe ser un número entero de 1 a 999999. | `inv.fn_compra_registrar` |
| 51521 | — (422) | Línea N: el total de la línea debe ser un monto de 0 o más, con hasta 2 decimales y hasta 99999999.99. | `inv.fn_compra_registrar` |
| 51522 | — (422) | Línea N: el artículo ya está en otra línea de la compra. | `inv.fn_compra_registrar` |
| 51523 | — (422) | Una compra admite hasta 500 artículos. | `inv.fn_compra_registrar` |
| 51524 | — (422) | Ya hay una compra vigente de X con la factura N. | `inv.fn_compra_registrar` |
| 51525 | `NO_ENCONTRADO` (404) | La compra no existe en esta sucursal. | `inv.fn_compra_anular` |
| 51526 | — (422) | La compra ya está anulada. | `inv.fn_compra_anular` |
| 51527 | — (422) | El motivo de la anulación es obligatorio (hasta 500 caracteres). | `inv.fn_compra_anular` |
| 51528 | — (422) | Las compras no se modifican ni se borran; solo se anulan. | `inv.fn_compra_proteger` (triggers de `inv.compra`, `inv.compra_linea`) |
| 51601 | — (422) | Elija si emite una factura o un recibo interno. | `fac.fn_documento_emitir` |
| 51602 | `NO_AUTORIZADO` (403) | No tiene permiso para emitir recibos internos. | `fac.fn_documento_emitir` |
| 51603 | — (422) | Escriba el nombre del cliente (por ejemplo, Consumidor final), hasta 150 caracteres. | `fac.fn_documento_emitir` |
| 51604 | — (422) | El RTN del cliente debe tener 14 dígitos, sin guiones. | `fac.fn_documento_emitir` |
| 51605 | — (422) | La caja es obligatoria: abra su caja para emitir documentos. / … y su caja está abierta en la sucursal X: … (V045) | `fac.fn_documento_emitir` |
| 51606 | — (422) | Agregue al menos un servicio o artículo. / Un documento admite hasta 100 líneas. / Línea N: formato no válido. | `fac.fn_documento_emitir` |
| 51607 | — (422) | Línea N: elija un servicio o un artículo. | `fac.fn_documento_emitir` |
| 51608 | — (422) | Línea N: la cantidad debe ser un número entero de 1 a 9999. | `fac.fn_documento_emitir` |
| 51609 | — (422) | Línea N: el descuento debe ser un monto de 0 o más… / no puede ser mayor que el subtotal. | `fac.fn_documento_emitir` |
| 51610 | — (422) | Línea N: solo los artículos pueden ir como no cobrados. / una línea no cobrada no lleva descuento. | `fac.fn_documento_emitir` |
| 51611 | — (422) | Línea N: el servicio (o el artículo, con la misma marca de no cobrado) ya está en otra línea: aumente la cantidad de esa línea. | `fac.fn_documento_emitir` |
| 51612 | — (422) | Los pagos no tienen el formato esperado. / Pago N: elija la forma de pago. / la forma de pago ya está en otra fila. | `fac.fn_documento_emitir` |
| 51613 | — (422) | Pago N: el monto debe ser mayor que 0, con hasta 2 decimales. | `fac.fn_documento_emitir` |
| 51614 | `NO_ENCONTRADO` (404) / — (422) | La atención no existe. / La atención es de otro paciente. | `fac.fn_documento_emitir` |
| 51615 | — (422) | El médico no existe o está inactivo. / La atención es de otro médico… | `fac.fn_documento_emitir` |
| 51616 | `NO_ENCONTRADO` (404) | El paciente no existe. | `fac.fn_documento_emitir` |
| 51617 | — (422) | Pago N: la forma de pago no existe o está inactiva. | `fac.fn_documento_emitir` |
| 51618 | — (422) | Esta sucursal no tiene un CAI activo: solo se pueden emitir recibos internos. | `fac.fn_documento_emitir` |
| 51619 | — (422) | El CAI venció el dd/mm/aaaa… | `fac.fn_documento_emitir` |
| 51620 | — (422) | El rango del CAI está agotado: registre un CAI nuevo para emitir facturas. | `fac.fn_documento_emitir` |
| 51621 | — (422) | La serie de recibos internos llegó a su último número (999999). | `fac.fn_documento_emitir` |
| 51622 | — (422) | Línea N: el servicio no existe o está inactivo. | `fac.fn_documento_emitir` |
| 51623 | — (422) | Línea N: el artículo no existe o está inactivo. | `fac.fn_documento_emitir` |
| 51624 | — (422) | No hay existencia suficiente: X (hay N, se necesitan M). (`BLOQUEAR`) | `fac.fn_documento_emitir` |
| 51625 | `CONFIRMAR:SIN_STOCK` (409) | No hay existencia suficiente: … ¿Emitir de todos modos? (`ADVERTIR`) | `fac.fn_documento_emitir` |
| 51626 | `NO_AUTORIZADO` (403) | No tiene permiso para emitir sin existencia. | `fac.fn_documento_emitir` |
| 51627 | — (422) | El total del documento es 0: no se emite… | `fac.fn_documento_emitir` |
| 51628 | — (422) | Los pagos deben sumar exactamente el total: suman X y el total es Y. | `fac.fn_documento_emitir` |
| 51629 | — (422) | Las facturas y los recibos no se modifican ni se borran… | `fac.fn_documento_proteger` |
| 51630 | `NO_ENCONTRADO` (404) | El documento no está disponible para imprimir desde la emisión… | `fac.fn_documento_hoja_emision` |
| 51631 | `NO_ENCONTRADO` (404) | El documento no existe en esta sucursal. | `fac.fn_documento_detalle`, `fac.fn_documento_reimprimir`, `fac.fn_documento_anular` |
| 51632 | — (422) | Factura N se emitió en la sucursal X: solo se anula desde esa sucursal. | `fac.fn_documento_anular` |
| 51633 | — (422) | El motivo de la anulación es obligatorio (hasta 500 caracteres). | `fac.fn_documento_anular` |
| 51634 | — (422) | El documento ya está anulado. | `fac.fn_documento_anular` |
| 51635 | — (422) | La factura N es de MM/AAAA: una factura SAR solo se anula en su mes de emisión. | `fac.fn_documento_anular` |
| 51636 | — (422) | Elija el formato de la impresión: matricial o carta. | `fac.fn_documento_reimprimir` |
| 51640 | — (422) | El fondo de apertura debe ser 0 o más, con hasta 2 decimales. | `fac.fn_caja_abrir` |
| 51641 | — (422) | Ya tiene una caja abierta en la sucursal X: ciérrela antes de abrir otra. | `fac.fn_caja_abrir` |
| 51642 | — (422) | No tiene una caja abierta: ábrala para registrar salidas. / Su caja abierta es de la sucursal X… | `fac.fn_caja_salida_registrar` |
| 51643 | — (422) | El monto de la salida debe ser mayor que 0, con hasta 2 decimales. | `fac.fn_caja_salida_registrar` |
| 51644 | — (422) | Escriba el concepto de la salida (hasta 500 caracteres). | `fac.fn_caja_salida_registrar` |
| 51645 | — (422) | La salida deja el efectivo esperado en negativo: en la caja hay L N. | `fac.fn_caja_salida_registrar` |
| 51646 | `NO_ENCONTRADO` (404) | La salida no existe en esta sucursal. | `fac.fn_caja_salida_anular` |
| 51647 | — (422) | La salida ya está anulada. | `fac.fn_caja_salida_anular` |
| 51648 | — (422) | El motivo de la anulación es obligatorio (hasta 500 caracteres). | `fac.fn_caja_salida_anular` |
| 51649 | `NO_AUTORIZADO` (403) | Solo el dueño de la caja o el administrador anulan sus salidas. | `fac.fn_caja_salida_anular` |
| 51650 | — (422) | La caja ya está cerrada: sus salidas no se anulan. | `fac.fn_caja_salida_anular` |
| 51651 | `NO_ENCONTRADO` (404) | La caja no existe en esta sucursal. | `fac.fn_caja_obtener`, `fac.fn_caja_cerrar` |
| 51652 | `NO_AUTORIZADO` (403) | Solo el dueño de la caja o el administrador la cierran. | `fac.fn_caja_cerrar` |
| 51653 | — (422) | La caja ya está cerrada. | `fac.fn_caja_cerrar` |
| 51654 | — (422) | Lo contado no tiene el formato esperado. / Indique lo contado en X. / … incluye una forma de pago sin cobros en esta caja. / … debe ser 0 o más. | `fac.fn_caja_cerrar` |
| 51655 | — (422) | Lo contado no coincide con lo esperado: escriba una observación… / La observación admite hasta 500 caracteres. | `fac.fn_caja_cerrar` |
| 51656 | `NO_AUTORIZADO` (403) | Solo el dueño de la caja o el administrador la consultan. | `fac.fn_caja_obtener` |
| 51657 | — (422) | La caja es obligatoria: abra su caja en esta sucursal para devolver el efectivo (L N). | `fac.fn_documento_devolucion`, `fac.fn_documento_anular` |
| 51658 | — (422) | Hay que devolver L N en efectivo y su caja solo tiene L M. | `fac.fn_documento_devolucion`, `fac.fn_documento_anular` |
| 51659 | — (422) | El documento cobró L N en efectivo y su caja (N.º X) solo tiene L M: anularlo dejaría el efectivo esperado en negativo. | `fac.fn_documento_devolucion`, `fac.fn_documento_anular` |
| 51660 | — (422) | Las cajas, sus salidas y sus cuadres no se modifican ni se borran… | `fac.fn_caja_proteger` |
| 51661 | — (422) | La devolución de un documento anulado no se anula: el efectivo ya se entregó. | `fac.fn_caja_salida_anular` |
| 51701 | — (422) | Elija la categoría del gasto. / La categoría de gasto no existe o está inactiva. | `egr.fn_gasto_validar`, `egr.fn_gasto_categoria_verificar` |
| 51702 | — (422) | La categoría "X" es del sistema: no se usa en gastos manuales. | `egr.fn_gasto_categoria_verificar` |
| 51703 | — (422) | Indique la fecha del gasto. / La fecha del gasto no puede ser futura. | `egr.fn_gasto_validar` |
| 51704 | — (422) | El monto debe ser mayor que 0, con hasta 2 decimales y hasta 99999999.99. | `egr.fn_gasto_validar` |
| 51705 | — (422) | Escriba la descripción del gasto (hasta 500 caracteres). | `egr.fn_gasto_validar` |
| 51706 | — (422) | El número de documento admite hasta 30 caracteres. / Para registrar el número de documento, elija el proveedor. | `egr.fn_gasto_validar` |
| 51707 | — (422) | El proveedor no existe o está inactivo. | `egr.fn_gasto_proveedor_verificar` |
| 51708 | — (422) | Ya hay un gasto vigente de X con el documento N. | `egr.fn_documento_par_verificar`, `inv.fn_compra_registrar` |
| 51709 | — (422) | Ya hay una compra vigente de X con la factura N. | `egr.fn_documento_par_verificar` |
| 51710 | `NO_ENCONTRADO` (404) | El gasto no existe en esta sucursal. | `egr.fn_gasto_obtener` |
| 51711 | — (422) | Solo los gastos manuales se editan o se anulan en Gastos… | `egr.fn_gasto_obtener` |
| 51712 | — (422) | El gasto está anulado: no se modifica. / El gasto ya está anulado. | `egr.fn_gasto_editar`, `egr.fn_gasto_anular`, `egr.fn_gasto_comprobante_guardar` |
| 51713 | — (422) | La fecha y el monto solo se editan en un gasto del mes en curso, y la fecha nueva también debe ser del mes en curso. | `egr.fn_gasto_editar` |
| 51714 | — (422) | El motivo de la anulación es obligatorio (hasta 500 caracteres). | `egr.fn_gasto_anular` |
| 51715 | — (422) | Los egresos y sus comprobantes no se borran: los gastos se editan o se anulan. | `egr.fn_egreso_proteger` |
| 51716 | — (422) | El comprobante debe ser un archivo PDF, JPG o PNG. / … no puede estar vacío ni pesar más de 10 MB. | `egr.fn_comprobante_validar` |
| 51717 | `NO_ENCONTRADO` (404) | El comprobante no existe en esta sucursal. | `egr.fn_gasto_comprobante_abrir` |
| 51718 | — (422) | El gasto cambió mientras se guardaba: vuelva a abrirlo e intente de nuevo. | `egr.fn_gasto_editar` |
| 51719 | — | Reservado (sin uso). | — |
| 51720 | — (422) | El consumo debe tener al menos un artículo. / Un consumo admite hasta 100 artículos. / Línea N: formato no válido. | `egr.fn_consumo_registrar` |
| 51721 | — (422) | Línea N: la cantidad debe ser un número entero de 1 a 9999. | `egr.fn_consumo_registrar` |
| 51722 | — (422) | Línea N: el artículo ya está en otra línea del consumo. | `egr.fn_consumo_registrar` |
| 51723 | — (422) | Línea N: elija el artículo. / Línea N: el artículo no existe o está inactivo. | `egr.fn_consumo_registrar` |
| 51724 | — (422) | Línea N: X no controla inventario. | `egr.fn_consumo_registrar` |
| 51725 | `NO_ENCONTRADO` (404) o — (422) | La atención no existe. / El paciente no existe. (404) · La atención es de otro paciente. (422) | `egr.fn_consumo_registrar` |
| 51726 | — (422) | La observación admite hasta 500 caracteres. | `egr.fn_consumo_registrar` |
| 51727 | `NO_ENCONTRADO` (404) | El consumo no existe en esta sucursal. | `egr.fn_consumo_anular` |
| 51728 | — (422) | El consumo ya está anulado. | `egr.fn_consumo_anular` |
| 51729 | — (422) | El motivo de la anulación es obligatorio (hasta 500 caracteres). | `egr.fn_consumo_anular` |
| 51730 | — (422) | Los consumos internos no se modifican ni se borran; solo se anulan. | `egr.fn_consumo_proteger` |
| 51731 | — (422) | Este gasto es de la salida de caja N.º X: la fecha y el monto no cambian. | `egr.fn_gasto_editar` |
| 51732 | — (422) | Este gasto es de la salida de caja N.º X: se anula anulando la salida en Caja. | `egr.fn_gasto_anular` |
| 51801 | `NO_AUTORIZADO` (403) | Solo quien tiene todas las sucursales puede ver los reportes de todas. | `rep.fn_sucursal_resolver` |
| 51802 | `NO_AUTORIZADO` (403) | No tiene acceso a esa sucursal o está inactiva. | `rep.fn_sucursal_resolver` |
| 51803 | — (422) | Indique un rango de fechas válido (desde no puede ser posterior a hasta). | `rep.fn_rango_validar` |
| 51804 | — (422) | El tipo de documento debe ser factura o recibo. | `rep.fn_ingresos` |
| 51805 | — (422) | Elija cómo agrupar el reporte. | `rep.fn_ingresos`, `rep.fn_egresos`, `rep.fn_consumo_interno` |
| 51806 | — (422) | El origen debe ser manual, compra, consumo o documento. | `rep.fn_egresos` |
| 51807 | — (422) | Indique un rango de meses válido, de hasta 60 meses. | `rep.fn_utilidad` |
| 51808 | — (422) | Indique un mes válido (mes de 1 a 12 y año de cuatro dígitos). | `rep.fn_periodo_validar` |
| 51809 | — (422) | El tipo de movimiento no es válido. | `rep.fn_movimientos_inventario` |
| 51810 | — (422) | El ranking debe ser de 10, 20 o 50 artículos. | `rep.fn_articulos_mas_movidos` |
| 51811 | `NO_ENCONTRADO` (404) | El artículo no existe. | `rep.fn_movimientos_inventario` |
| 51812 | — (422) | Elija ver la gráfica por día, semana o mes. | `rep.fn_dashboard_periodos` |

REP-06 usa también 51301 (`NO_ENCONTRADO`, 404) si el paciente no existe.

El consumo usa también 51512 (existencia insuficiente) y 51123 (mes cerrado). API sin código (Fase 7): `uq_egreso_documento` → "Ya hay un gasto vigente de ese proveedor con ese número de documento." y `uq_egreso_comprobante_vigente` → "El comprobante cambió mientras se guardaba. Intente de nuevo." (23505); el archivo del comprobante se valida en la API por su contenido (vacío, tipo, más de 10 MB) → 422 antes de guardarlo; filtros de origen o estado no válidos y rango de fechas invertido → 400; formatos del cuerpo (DTO) → 400.

API sin código (Fase 6A): `uq_documento_cai_numero` y `uq_documento_recibo_numero` (23505) se traducen a mensaje de negocio; el formato del cuerpo de la emisión (tipo, nombre, RTN) se valida en el DTO → 400. La API agrega `totales.totalEnLetras` a la hoja.

51508 y 51509 (artículo inexistente, inactivo o sin control de inventario) y 51512 (existencia insuficiente al anular) los usa también la compra. API sin código (Fase 5B): `uq_compra_factura` y `uq_egreso_origen` (23505) se traducen a mensaje de negocio; filtro de estado distinto de `VIGENTE`/`ANULADA` y rango de fechas invertido → 400.

API de la revisión 2 de la 4B: `POST /api/cli/historial/eliminar` (`[Permiso("CLI-05","ELIMINAR")]`, sin caché) y `GET /api/cli/adjuntos/{id}/ver` (CLI-04 · `VER`; `Content-Disposition: inline`, `nosniff`, `no-store`). Si un archivo no se puede borrar del almacén, la respuesta lo cuenta en `archivosNoBorrados` y el log guarda solo la clave.

API del paciente en el expediente (revisión de la 4B): `GET /api/cli/pacientes?texto` y `GET /api/cli/pacientes/{id}`, solo lectura, con `[PermisoEnAlguna]`: VER en PAC-01 o en cualquier pantalla CLI; si no, 403.

Errores de la API sin código (Fase 4B): el archivo del adjunto se valida en la API por su contenido (vacío, tipo, más de 10 MB) → 422, antes de guardarlo; la petición multipart tiene un tope de 12 MB. Un adjunto registrado cuyo archivo falta en el almacén → 404. Recetas sin `pacienteId` ni `atencionId`, e historial con `hasta` anterior a `desde` → 400. `uq_atencion_cita` (23505) se traduce a "Esa cita ya tiene una atención.".

Errores de la API sin código (Fase 4A): el listado de citas exige `desde` y `hasta` (máximo 31 días) y la hora de la cita va sin zona horaria (hora de Honduras); si no, 400. `uq_paciente_identificacion` (23505) se traduce a mensaje de negocio.

Errores de la API sin código (Fase 3B): la firma y el sello se validan en la API por sus bytes (PNG o JPEG, ≤ 512 KB) → 422; los formatos (longitudes, RTN, precio, rangos) se validan en los DTOs → 400 con la lista en `errors`.

Errores de la API sin código (Fase 3A): el logo se valida también en la API por sus bytes (PNG o JPEG, ≤ 512 KB) antes de llegar a la base → 422. `uq_cai_activo` (23505) se traduce a mensaje de negocio.

## 11. Acciones por pantalla (F2-5)

Fuente: `seg.pantalla_accion` (V006), verificada con el MCP. 47 pantallas, 122 acciones (V027 agrega `ELIMINAR` en CLI-05; V028 agrega CFG-06 con `VER`, `CREAR`, `EDITAR`). `VER` muestra la pantalla en el menú; el rol de sistema las tiene todas. `ANULAR` y `ELIMINAR` se verifican siempre en la base, sin caché. Habilitadas en la Fase 2: SEG-02, SEG-03, SEG-04 y SEG-06. En la Fase 3A (V011): CFG-01 a CFG-04. En la Fase 3B (V016): MNT-01 a MNT-08. En la Fase 4A (V020): PAC-01 y PAC-02. En la Fase 4B (V025): CLI-01 a CLI-05. En la Fase 4C (V028): CFG-06. En la Fase 5A (V032): INV-01, INV-03, INV-04 e INV-05. En la Fase 5B (V033): INV-02. En la Fase 6A (V035): FAC-01. En la Fase 6B (V037): FAC-03 y FAC-04. En la Fase 7: EGR-01 (V038) y EGR-02 (V039). En la Fase 8A (V040): REP-01 a REP-06. En la Fase 9B (V045): FAC-05. En la Fase 9C (V048): CFG-05, con lo que todas las pantallas quedan habilitadas. CLI-05 muestra los insumos del paciente con EGR-02 · `VER`.

| Módulo | Pantalla | Acciones |
|---|---|---|
| Dashboard | DSH-01 Dashboard | VER |
| Pacientes y agenda | PAC-01 Pacientes | VER, CREAR, EDITAR |
| Pacientes y agenda | PAC-02 Agenda | VER, CREAR, EDITAR |
| Expediente clínico | CLI-01 Antecedentes | VER, CREAR, EDITAR |
| Expediente clínico | CLI-02 Atención | VER, CREAR, EDITAR, ANULAR, IMPRIMIR |
| Expediente clínico | CLI-03 Recetas | VER, CREAR, ANULAR, IMPRIMIR |
| Expediente clínico | CLI-04 Adjuntos | VER, CREAR, ANULAR |
| Expediente clínico | CLI-05 Historial | VER, IMPRIMIR, ELIMINAR (borrar el historial clínico) |
| Facturación y caja | FAC-01 Facturación | VER, CREAR, RECIBO, SIN_STOCK |
| Facturación y caja | FAC-03 Consulta y reimpresión | VER, IMPRIMIR |
| Facturación y caja | FAC-04 Anulación | VER, ANULAR |
| Facturación y caja | FAC-05 Caja | VER, CREAR, EDITAR, ANULAR (salidas de caja), IMPRIMIR |
| Inventario | INV-01 Existencias | VER |
| Inventario | INV-02 Compras | VER, CREAR, ANULAR |
| Inventario | INV-03 Ajustes | VER, CREAR, IMPRIMIR |
| Inventario | INV-04 Kárdex | VER, IMPRIMIR |
| Inventario | INV-05 Alertas | VER |
| Egresos | EGR-01 Gastos | VER, CREAR, EDITAR, ANULAR |
| Egresos | EGR-02 Consumo interno | VER, CREAR, ANULAR |
| Reportes | REP-01 a REP-10 | VER, IMPRIMIR (cada uno) |
| Mantenimientos | MNT-01 Médicos, MNT-02 Servicios, MNT-03 Artículos, MNT-04 Categorías de artículos, MNT-06 Formas de pago, MNT-07 Categorías de gasto, MNT-08 Proveedores | VER, CREAR, EDITAR |
| Mantenimientos | MNT-05 Impuestos | VER, EDITAR |
| Configuración | CFG-01 Datos del consultorio | VER, EDITAR |
| Configuración | CFG-02 Parámetros SAR (CAI) | VER, CREAR, EDITAR |
| Configuración | CFG-03 Tipos de documento | VER, EDITAR |
| Configuración | CFG-04 Parámetros generales | VER, EDITAR |
| Configuración | CFG-05 Cierre de mes | VER, EDITAR (cerrar el mes), ANULAR (reabrir) |
| Configuración | CFG-06 Sucursales | VER, CREAR, EDITAR |
| Seguridad | SEG-02 Usuarios | VER, CREAR, EDITAR (editar, activar o desactivar, resetear contraseña) |
| Seguridad | SEG-03 Roles | VER, CREAR, EDITAR (editar, activar o desactivar) |
| Seguridad | SEG-04 Permisos | VER, EDITAR |
| Seguridad | SEG-06 Bitácora | VER |

Sin fila propia: SEG-01 (login) y SEG-05 (cambio de contraseña), de cualquier usuario; FAC-02 (hoja matricial) e IMP-01 a IMP-04, que usan el permiso de su pantalla de origen.
