# Especificación del Sistema de Gestión de Consultorio Médico

> Especificación funcional y plan de construcción para Claude Code.
> **Proyecto nuevo, construido desde cero.** No existe un sistema anterior
> ni hay nada que migrar.
>
> - Backend: .NET 10 Web API + Dapper + Npgsql.
> - Frontend: React + Vite.
> - Base de datos: PostgreSQL en Render, base `clinica_kw1m`.
> - Todo se publica en Render y se construye directamente sobre esa base.
>   El servicio es de producción, pero el sistema todavía no está en uso.

## 1. Fases de construcción

Cada fase se construye en su propia sesión de Claude Code y se cierra
con pruebas en verde, documentación al día y un commit. El avance se
registra en `docs/progreso.md`.

| Fase | Contenido | Estado |
|---|---|---|
| 0 | Revisión de los repos y de la base; `docs/plan.md`, `docs/database.md` y `docs/progreso.md`; decisiones técnicas | Pendiente |
| 1 | Base del proyecto (backend y frontend), migraciones, hora de Honduras, manejo de errores, login (SEG-01) y JWT | Pendiente |
| 2 | Seguridad: SEG-02 a SEG-06, permisos y menú dinámico | Pendiente |
| 3 | Configuración (CFG-01 a CFG-04) y mantenimientos (MNT-01 a MNT-08) | Pendiente |
| 4 | Pacientes, agenda y expediente (PAC-01, PAC-02, CLI-01 a CLI-05, IMP-01 a IMP-03) | Pendiente |
| 4C | Varias sucursales (CFG-06), operando con una (ver la sección 4.10) | Pendiente |
| 5 | Inventario (INV-01 a INV-05): 5A y 5B | Pendiente |
| 6 | Facturación (FAC-01 a FAC-04) y hoja matricial: 6A (emisión y hoja) y 6B (consulta, reimpresión y anulación) | Pendiente |
| 7 | Egresos (EGR-01, EGR-02) | Pendiente |
| 8 | Reportes (REP-01 a REP-10) y dashboard (DSH-01) | Pendiente |
| 9 | Cierre de mes (CFG-05), notas aclaratorias, constancias (IMP-04) y caja (FAC-05) | Pendiente |
| 10 | Puesta en producción en Render (ver la sección 10) | Pendiente |

Los listados con tope se aplican desde la primera pantalla que tenga un
listado, no en una fase aparte.

## 2. Visión general

Aplicación web para administrar un consultorio médico en Honduras. El
paciente es el eje: cada cita, consulta, receta, factura, consumo de
insumos y constancia queda ligado a él.

  -----------------------------------------------------------------------
  \#                      Módulo                  Pantallas
  ----------------------- ----------------------- -----------------------
  1                       Seguridad               SEG-01 a SEG-06

  2                       Configuración general   CFG-01 a CFG-06

  3                       Mantenimientos          MNT-01 a MNT-08
                          (catálogos)             

  4                       Pacientes y agenda      PAC-01, PAC-02

  5                       Expediente clínico e    CLI-01 a CLI-05, IMP-01
                          impresiones             a IMP-04

  6                       Inventario              INV-01 a INV-05

  7                       Facturación y caja      FAC-01 a FAC-05

  8                       Egresos                 EGR-01, EGR-02

  9                       Reportes                REP-01 a REP-10

  10                      Dashboard               DSH-01
  -----------------------------------------------------------------------

El menú lateral izquierdo muestra solo las pantallas que el rol del
usuario tiene permitidas, y la API vuelve a validar el permiso en cada
endpoint. El encabezado del grupo abierto va en negrita y sus opciones,
con sangría, sobre un fondo un tono más oscuro que el menú, calculado
del color primario (Fase 9D).

## 3. Arquitectura

| Capa | Tecnología | Cómo se usa |
|---|---|---|
| Frontend | React (Vite) y React Router | Una carpeta por módulo; un chunk por módulo cargado con `React.lazy`; rutas `/<módulo>/<código>`; URL de la API en `VITE_API_URL` |
| Backend | .NET 10 Web API | Controladores delgados → servicios → repositorios Dapper; JWT; `[Permiso("PANTALLA","ACCION")]` en cada endpoint |
| Datos | Dapper + Npgsql | Consultas parametrizadas; las operaciones críticas se ejecutan en transacción y llaman a funciones PL/pgSQL |
| Base | PostgreSQL en Render (`clinica_kw1m`) | Esquemas `seg`, `cfg`, `cat`, `pac`, `cli`, `inv`, `fac`, `egr`, `rep`; nombres en `snake_case`. Nada se borra: los registros cambian de estado |
| Migraciones | Archivos SQL versionados en `db/migrations/` | `V001__descripcion.sql`, `V002__...`; tabla de control de migraciones aplicadas; primero se hace commit y luego se aplica en la base |
| Impresión | HTML + CSS `@page` | Carta o media carta para lo clínico y los reportes; hoja matricial de 80 columnas para la factura |

Recorrido de una petición:

    Pantalla React ─► services/*.js (api(), token) ─► Controller ─► [Permiso] ─► Service ─► Repository (Dapper)
          ▲                                                                                     │
          └──────────── { success, data, message, errors } ◄── middleware de errores ◄── PostgreSQL (transacción / función PL/pgSQL)

-   **Respuesta uniforme:** `{ success, data, message, errors }`.
-   **Errores de negocio:** las funciones de la base lanzan el error con
    su código de negocio (rangos 510xx--518xx, ver la sección 7) y un
    mensaje para el usuario. El middleware de la API lo reconoce y lo
    devuelve en la respuesta uniforme. Cualquier otro error de la base
    se registra y se responde con un mensaje genérico: nunca se exponen
    excepciones ni detalles internos.
-   **Confirmaciones:** un error que se resuelve confirmando (por
    ejemplo, facturar sin existencia) responde 409. La pantalla pide la
    confirmación y reenvía la petición.
-   **Hora de Honduras:**
    -   en la base, una sola función `cfg.fn_ahora()` que devuelve la
        hora en la zona `America/Tegucigalpa`; todas las fechas de
        negocio salen de ahí;
    -   en el backend, `TimeProvider` con la zona `America/Tegucigalpa`
        (identificador IANA, porque Render corre en Linux);
    -   el frontend toma "hoy" y el último mes cerrado de
        `GET /api/sistema/fecha`, no del reloj del navegador.
-   **Listados con tope:** devuelven un máximo de N filas (`LIMIT`) y el
    total, con el contrato `{ items, totalFilas, limite, truncado }`; la
    pantalla avisa "Mostrando N de M; ajusta los filtros".
-   **Lógica transaccional en la base:** correlativos, inventario, caja y
    bloqueo de meses cerrados se resuelven en funciones PL/pgSQL dentro
    de la transacción, con bloqueos (`SELECT ... FOR UPDATE` o
    advisory locks) en un orden global fijo (ver la sección 6).

## 4. Módulos y pantallas

### 4.1 Seguridad

  -----------------------------------------------------------------------
  Código                  Pantalla                Qué hace
  ----------------------- ----------------------- -----------------------
  SEG-01                  Login                   Nombre, logo y colores
                                                  del consultorio desde
                                                  la base; mensaje
                                                  genérico
                                                  ante usuario o
                                                  contraseña incorrectos

  SEG-02                  Usuarios                Crear, editar, activar
                                                  o desactivar, asignar
                                                  rol, contraseña
                                                  temporal, ligar a un
                                                  médico

  SEG-03                  Roles                   Administrador (de
                                                  sistema), Médico,
                                                  Recepción, Cajero y los
                                                  que se agreguen

  SEG-04                  Permisos                Matriz rol × pantalla ×
                                                  acción, solo con las
                                                  acciones aplicables a
                                                  cada pantalla

  SEG-05                  Cambio de contraseña    Obligatorio en el
                                                  primer ingreso y tras
                                                  un reseteo; devuelve un
                                                  token nuevo y cierra
                                                  las demás sesiones

  SEG-06                  Bitácora                Paginada; quién hizo
                                                  qué, cuándo y desde qué
                                                  IP, con el detalle
                                                  antes y después
  -----------------------------------------------------------------------

Reglas: - 5 contraseñas incorrectas seguidas bloquean la cuenta 15
minutos (423). Un login exitoso reinicia el contador. - Política de
contraseñas: 8 o más caracteres, con mayúscula, minúscula y número, y
distinta de la actual. Se guardan con BCrypt. - El token lleva
`VersionSesion`. En cada petición se verifica que el usuario y el rol
sigan activos. - Los permisos se cachean 5 minutos. `ANULAR` siempre se
valida sin caché. - Acciones: `VER`, `CREAR`, `EDITAR`, `ANULAR` e
`IMPRIMIR`. Hay dos acciones especiales en FAC-01: `RECIBO` (recibo
interno) y `SIN_STOCK` (confirmar la venta sin existencia). - No se
puede desactivar al último administrador, desactivarse a sí mismo ni
desactivar un rol con usuarios activos.

### 4.2 Configuración general

  -----------------------------------------------------------------------
  Código                  Pantalla                Qué hace
  ----------------------- ----------------------- -----------------------
  CFG-01                  Datos del consultorio   Nombre, logos (login y
                                                  factura), dirección,
                                                  teléfonos, correo, RTN,
                                                  leyendas; PNG o JPEG de
                                                  hasta 512 KB. Colores
                                                  empresariales (primario
                                                  y secundario)

  CFG-02                  Parámetros SAR (CAI)    CAI, rango, fecha
                                                  límite,
                                                  establecimiento, punto
                                                  de emisión, tipo y
                                                  correlativo; por
                                                  sucursal

  CFG-03                  Tipos de documento      Factura SAR y recibo
                                                  interno, con prefijo y
                                                  correlativo propios

  CFG-04                  Parámetros generales    Facturar sin stock,
                                                  alertas del CAI, logo
                                                  en la factura, agenda,
                                                  ISV en recibos y caja
                                                  obligatoria

  CFG-05                  Cierre de mes           Estado, vista previa de
                                                  REP-03, cerrar, reabrir
                                                  el último con motivo e
                                                  historial con su foto

  CFG-06                  Sucursales              Código, nombre,
                                                  dirección, teléfono,
                                                  establecimiento SAR y
                                                  estado (sección 4.10)
  -----------------------------------------------------------------------

Reglas: - Número SAR `000-001-01-00000001`. El recibo interno usa su
propia serie (`RI-000001`) y nunca consume números del rango SAR. - Un
CAI nuevo deja inactivo al anterior, que se conserva para reimprimir.
Solo se corrige el CAI activo y sin facturas emitidas. Los rangos no se
cruzan. - El correlativo del recibo solo sube, y cada cambio queda en la
bitácora. REP-05 indica cuando un salto coincide con uno de esos
cambios. - Parámetros (CFG-04): - `FACTURAR_SIN_STOCK` (`ADVERTIR` o
`BLOQUEAR`); - las alertas del CAI; - `MOSTRAR_LOGO_FACTURA` (`NO` por
defecto, por la impresora matricial); - `AGENDA_HORA_INICIO`,
`AGENDA_HORA_FIN` y `CITA_DURACION_MINUTOS`; - `RECIBO_CALCULA_ISV`
(`SI`); - `CAJA_OBLIGATORIA` (`NO`); - `FORMATO_FACTURA` (`MATRICIAL`
por defecto, o `CARTA`): el formato de la factura y del recibo que se
abre al emitir (Fase 6B). - **Colores empresariales (CFG-01):** -
el consultorio puede cambiar su imagen con dos colores: el **primario**
(menú y botones principales) y el **secundario** (encabezados y
acentos); - se guardan en hexadecimal `#RRGGBB` y se eligen con un
selector de color, con vista previa antes de guardar; - el color del
texto sobre cada uno (blanco o negro) lo calcula el sistema, el de
mayor contraste, para que siempre se lea bien; no se configura; - botón
"Restaurar colores predeterminados" (primario `#1F5F8B`, secundario
`#2A9D8F`); - el cambio queda en la bitácora y se aplica al recargar la
página, también en el login (SEG-01), que los toma sin token junto con
el nombre y el logo; - se usan en toda la aplicación y en los
encabezados de las impresiones carta y media carta (IMP-01 a IMP-04 y
reportes); la factura matricial (FAC-02) no usa colores; - permiso:
CFG-01 · `EDITAR`; - en el frontend todos los colores salen de
variables CSS (`--color-primario`, `--color-secundario`,
`--color-texto-primario`, `--color-texto-secundario` y las neutras);
ningún componente usa colores fijos. - **Cierre de mes (simple):** - La
pantalla permite cerrar un mes terminado y permitido con una acción
confirmada. - Los meses se cierran en orden cronológico; no se pueden
saltar períodos. - Solo se puede reabrir el último mes cerrado y siempre
se exige un motivo. - Al cerrar se guarda la fecha/hora, el usuario, la
versión y una fotografía de REP-03. - Al reabrir se registra fecha/hora,
usuario y motivo. No se borra ni modifica el cierre histórico. - Si se
vuelve a cerrar el mes, se crea una nueva versión y una nueva
fotografía; las anteriores se conservan. - En un mes cerrado no se
registra, edita ni anula ninguna operación fechada dentro de ese mes,
con una sola excepción: en un gasto manual se pueden cambiar siempre
el comprobante adjunto y la descripción. - No agregar conciliaciones, aprobaciones, etapas de
cierre ni validaciones contables complejas. - EGR-01, INV-02, FAC-04,
EGR-02 y cualquier otra función que modifique operaciones fechadas
deben respetar el bloqueo en la base de datos; el frontend también puede
deshabilitar acciones como ayuda visual.

**Diseño de datos del cierre de mes:**


-   `cfg.cierre_mes`: estado actual por año/mes, versión actual, fecha
    del último cierre y usuario.
-   `cfg.cierre_mes_historial`: una fila inmutable por acción. En
    acciones `CIERRE` guardar la fotografía de REP-03 en una columna
    `JSONB`; en `REAPERTURA` guardar el motivo.
-   No crear tablas separadas para validaciones, aprobaciones o
    indicadores.
-   No agregar conciliaciones ni controles contables complejos.
-   Guardar cierre y fotografía en una transacción atómica.
-   Reutilizar la misma consulta de REP-03 para la fotografía; no
    duplicar el cálculo.
-   Consultar la fotografía histórica guardada, no recalcular meses
    cerrados con la lógica vigente.


### 4.3 Mantenimientos

  -----------------------------------------------------------------------
  Código                  Catálogo                Notas
  ----------------------- ----------------------- -----------------------
  MNT-01                  Médicos                 Especialidad,
                                                  colegiación, firma y
                                                  sello (imágenes); un
                                                  usuario puede estar
                                                  ligado a un médico

  MNT-02                  Servicios               Precio sin ISV e
                                                  impuesto; nunca
                                                  controlan inventario

  MNT-03                  Artículos               Precio, costo promedio,
                                                  impuesto, control de
                                                  inventario y mínima. El
                                                  costo y el control se
                                                  editan solo sin
                                                  movimientos; la
                                                  existencia nunca se
                                                  edita aquí

  MNT-04                  Categorías de artículos No se desactiva con
                                                  artículos activos

  MNT-05                  Impuestos               Exento, ISV 15 % e ISV
                                                  18 %; no se crean. El
                                                  nombre y el porcentaje
                                                  se editan, con
                                                  bitácora, y afectan
                                                  solo documentos nuevos

  MNT-06                  Formas de pago          La forma "Efectivo"
                                                  (`EsEfectivo`) es la
                                                  que cuenta en la caja;
                                                  debe quedar al menos
                                                  una activa

  MNT-07                  Categorías de gasto     Las de sistema (compras
                                                  e insumos) no se usan
                                                  en gastos manuales

  MNT-08                  Proveedores             RTN, teléfono y
                                                  contacto
  -----------------------------------------------------------------------

Desactivar un registro usa la acción `EDITAR`. No se activa un servicio
o artículo si su impuesto o categoría están inactivos.

### 4.4 Pacientes y agenda

  -----------------------------------------------------------------------
  Código                  Pantalla                Qué hace
  ----------------------- ----------------------- -----------------------
  PAC-01                  Pacientes               Identidad o pasaporte
                                                  (únicos por tipo),
                                                  datos generales, RTN
                                                  opcional y búsqueda
                                                  rápida sin tildes

  PAC-02                  Agenda                  Vista por día o semana
                                                  y por médico; citas
                                                  programada, atendida o
                                                  cancelada (con motivo)
  -----------------------------------------------------------------------

Una cita no se cruza con otra programada del mismo médico ni del mismo
paciente, y queda dentro del horario de la agenda.

**Pacientes activos e inactivos (cambio de la Fase 9D, 2026-12-12):** -
un paciente se desactiva y se reactiva con **motivo obligatorio** en los
dos casos (PAC-01 · `EDITAR`), y el cambio queda en la bitácora; - no se
desactiva un paciente con citas programadas a futuro (estado programada
y fecha y hora posteriores a ahora, hora de Honduras); - un paciente
inactivo no aparece en las búsquedas para crear citas, facturas ni
consumos, "Nueva atención", "Nueva receta", "Facturar" e "Insumos
usados" quedan deshabilitados con un aviso en sus atenciones (CLI-02) y
la base rechaza cualquier cita, atención, receta, documento o consumo
nuevo suyo; - tampoco recibe **incapacidades** ni **antecedentes**
nuevos, con el mismo aviso y el mismo rechazo; las notas aclaratorias y
las constancias comunes se siguen permitiendo; - sus recetas existentes
se ven, se reimprimen y se anulan, y sus antecedentes existentes se
editan o se marcan como no vigentes; - su
expediente y su historial se siguen consultando e imprimiendo, con la
etiqueta "Inactivo" en las búsquedas de consulta; - sus datos se pueden
corregir.

**Filtro de estado (Fase 9D):** las pantallas con registros activables
(MNT-01 a MNT-08, SEG-02, SEG-03, CFG-06 y PAC-01) tienen un selector
"Activos / Inactivos / Todos", con Activos por omisión. MNT-05
(impuestos) no lo lleva porque sus registros no se desactivan.

### 4.5 Expediente clínico e impresiones

  -----------------------------------------------------------------------
  Código                  Pantalla                Qué hace
  ----------------------- ----------------------- -----------------------
  CLI-01                  Antecedentes            Alergias (alerta
                                                  visible al abrir el
                                                  expediente), crónicas,
                                                  cirugías y medicamentos

  CLI-02                  Atención                Motivo, signos vitales,
                                                  examen, diagnóstico
                                                  (CIE-10 en texto libre)
                                                  y tratamiento. Desde
                                                  aquí se crean recetas,
                                                  notas aclaratorias y
                                                  constancias, y se va a
                                                  "Facturar" o a "Insumos
                                                  usados"

  CLI-03                  Recetas                 Lista, reimprime y
                                                  anula con motivo; la
                                                  receta no se edita

  CLI-04                  Adjuntos                PDF, JPG o PNG de hasta
                                                  10 MB en disco; se
                                                  anulan con motivo y el
                                                  archivo se conserva

  CLI-05                  Historial               Línea de tiempo:
                                                  consultas, notas,
                                                  constancias, recetas,
                                                  facturas, pagos e
                                                  insumos
  -----------------------------------------------------------------------

  -----------------------------------------------------------------------
  Código                  Impresión               Permiso
  ----------------------- ----------------------- -----------------------
  IMP-01                  Receta (carta o media   CLI-03 · `IMPRIMIR`
                          carta)                  

  IMP-02                  Atención: nota de       CLI-02 · `IMPRIMIR`
                          consulta con sus notas  
                          aclaratorias, sus       
                          recetas y la lista de   
                          adjuntos; con "Solo la  
                          nota", sin recetas ni   
                          adjuntos                

  IMP-03                  Expediente completo por CLI-05 · `IMPRIMIR`
                          rango de fechas         

  IMP-04                  Constancia o            CLI-02 · `IMPRIMIR`
                          incapacidad, con la     
                          firma y el sello del    
                          médico                  
  -----------------------------------------------------------------------

Reglas: - La atención se edita solo el mismo día. Si el usuario está
ligado a un médico, ese médico queda fijo. - **Notas aclaratorias:** -
solo para atenciones de días anteriores, con CLI-02 · `EDITAR`; - las
crean el médico de la atención y el administrador (decisión de la Fase
9A); - no se editan ni se anulan. - **Constancias e incapacidades:** - las emite solo un médico
ligado y activo, a su nombre; - la incapacidad solo para atenciones de
los últimos 7 días, con 1 a 90 días de reposo; - se anulan con motivo,
por el emisor o el administrador; - una anulada no se imprime. -
Decisiones de la Fase 9A: - la incapacidad la emite solo el médico que
hizo la atención; la constancia común, cualquier médico ligado y
activo, a su nombre, sin límite de fecha; - permisos CLI-02 · `CREAR`
(emitir), `ANULAR` e `IMPRIMIR`; - la constancia lleva texto libre
obligatorio; al crearla se elige una plantilla del frontend ("Asistencia
a consulta" con paciente, identidad, fecha y hora de la atención,
"Buena salud", "Para centro educativo" o "En blanco"), editable antes de
guardar; la base guarda solo el texto final; - la incapacidad lleva días
de reposo, fecha de inicio y texto opcional; el diagnóstico no se copia
solo: el botón "Copiar diagnóstico" lo pega en el texto si el médico lo
pulsa; - la fecha de inicio es por omisión la de la atención, no antes
de ella ni más de 7 días después; fin = inicio + días − 1; - una sola
serie de números para constancias e incapacidades; - IMP-03 incluye las
notas bajo cada atención y las constancias, una línea cada una, las
anuladas con su motivo. - Las
impresiones clínicas quedan en la bitácora y no muestran montos. - En
IMP-02 e IMP-03, una receta anulada es una sola línea ("Receta n.º X
anulada: motivo"); en IMP-02 los adjuntos anulados no se listan. - Los
adjuntos se ven en otra pestaña con la sesión (nunca un enlace público),
con CLI-04 · `VER`; verlos y descargarlos queda en la bitácora. - La
bitácora de antecedentes, atenciones, recetas y adjuntos guarda solo
ids, estado y motivo, nunca el contenido clínico (desde V027).

**Eliminar historial clínico (excepción a "nada se borra"):** - acción
CLI-05 · `ELIMINAR`, validada siempre en la base, sin caché; por
omisión solo la tiene el administrador y se asigna en SEG-04; - pide
motivo obligatorio y el nombre completo del paciente escrito para
confirmar; - borra de verdad, en una transacción con el paciente
bloqueado, sus antecedentes, atenciones, recetas con sus líneas y
adjuntos, y los archivos de los adjuntos (después de confirmar); - las
notas aclaratorias y constancias (Fase 9) son clínicas y se borran con
el historial; - no borra los datos generales del paciente ni sus citas
(las atendidas quedan sin atención ligada), ni nada fiscal o de
inventario: las facturas (Fase 7) y consumos (Fase 6) ligados a una
atención se conservan y pierden el vínculo; - la bitácora guarda quién,
cuándo, el motivo y cuántos registros de cada tipo se borraron, nunca
el contenido borrado.

### 4.6 Inventario

  -----------------------------------------------------------------------
  Código                  Pantalla                Qué hace
  ----------------------- ----------------------- -----------------------
  INV-01                  Existencias             Stock, costo y estado
                                                  (normal, bajo mínimo,
                                                  agotado)

  INV-02                  Compras                 Proveedor, factura del
                                                  proveedor y líneas con
                                                  costo; generan su
                                                  egreso; se anulan con
                                                  motivo

  INV-03                  Ajustes                 Número propio, motivo y
                                                  varias líneas (suman o
                                                  restan); se imprimen;
                                                  no se anulan

  INV-04                  Kárdex                  Movimientos por
                                                  artículo con su
                                                  documento de origen; se
                                                  imprime

  INV-05                  Alertas                 Artículos bajo mínimo o
                                                  agotados, también en el
                                                  dashboard
  -----------------------------------------------------------------------

Reglas: - Todo cambio de existencia es un movimiento inmutable ligado a
su origen: `COMPRA`, `ANULA_COMPRA`, `VENTA`, `CONSUMO`, `AJUSTE`,
o `DEV_ANULACION`. - La existencia es por sucursal y el costo promedio
es global (sección 4.10). - Las cantidades son enteras. - Solo entran
al inventario (compras y ajustes) los artículos activos con control de
inventario. La existencia mínima del artículo es la misma en todas las
sucursales. - **No hay traspasos entre sucursales** (quedan para una
versión futura, sección 8): si se mueve mercadería de una a otra, se
registra un ajuste que resta en la de origen y otro que suma en la de
destino, con el motivo "Movimiento entre sucursales". - **Ajustes
(INV-03):** fecha de hoy (no se edita), número propio en una sola serie
para todas las sucursales y sin huecos, motivo de una lista fija
(Inventario inicial, Conteo físico, Merma o vencimiento, Movimiento
entre sucursales, Otro) y observación libre; cada línea suma o resta y
se valora al costo promedio del artículo. - El costo es promedio ponderado: lo recalcula la
compra y no lo cambian ni el ajuste ni el consumo. - El costo 0 se
permite para las muestras médicas, y en ese caso no hay egreso. - Anular
una compra exige existencia suficiente. - **Compras (INV-02):** fecha
de la factura del proveedor; en cada línea se captura el total pagado,
ISV incluido, y el costo unitario es total / cantidad; un artículo va
una sola vez y hasta 500 por compra; sin número propio (se identifica
por proveedor + factura); se anula con motivo, solo desde su sucursal
(las demás reglas de compras son provisionales: sección 9, punto 12). -
Ningún ajuste deja la
existencia en negativo. - El inventario inicial se carga con un ajuste
"Inventario inicial": solo suma, solo para artículos sin movimientos en
esa sucursal, al costo promedio actual del artículo.

### 4.7 Facturación y caja

  -----------------------------------------------------------------------
  Código                  Pantalla                Qué hace
  ----------------------- ----------------------- -----------------------
  FAC-01                  Facturación             Paciente opcional,
                                                  médico y atención;
                                                  servicios y artículos;
                                                  descuento por línea;
                                                  "no cobrado" en
                                                  artículos; varios
                                                  pagos; factura SAR o
                                                  recibo interno

  FAC-02                  Hoja matricial          Se abre al emitir:
                                                  carta, 80 columnas,
                                                  CAI, rango, fecha
                                                  límite y total en
                                                  letras; original o
                                                  copia, y reimpresión
                                                  desde FAC-03. También
                                                  en carta o media carta
                                                  (FORMATO_FACTURA)

  FAC-03                  Consulta y reimpresión  Búsqueda por número,
                                                  fecha, paciente y
                                                  estado, con tope;
                                                  reimpresión siempre
                                                  COPIA, en matricial o
                                                  carta

  FAC-04                  Anulación               Con motivo. Devuelve
                                                  los artículos al
                                                  inventario y, si
                                                  corresponde, el
                                                  efectivo desde la caja

  FAC-05                  Caja                    Abrir con fondo,
                                                  salidas (con gasto
                                                  opcional), cierre con
                                                  lo contado, cuadre
                                                  impreso y corte parcial
  -----------------------------------------------------------------------

Reglas: - El correlativo, SAR o del recibo, se asigna dentro de la
transacción de emisión: sin duplicados ni saltos. - No se emite factura
SAR con el CAI vencido o el rango agotado. FAC-01 y el dashboard avisan
antes. - **Cálculo:** - descuento en monto por línea, antes del ISV; -
ISV por servicio o artículo; - totales: exento, gravado 15 y 18 %, ISV
15 y 18 % y total; - los pagos deben sumar exactamente el total. -
Facturar sin existencia: con `ADVERTIR` pide confirmación (409) y
requiere `SIN_STOCK`; con `BLOQUEAR` se rechaza. - El recibo interno
requiere `RECIBO`. Con `RECIBO_CALCULA_ISV = SI` calcula como la factura
e imprime solo el total. - **Anulación:** - una factura SAR solo en el
mismo mes (después iría una nota de crédito, que está fuera de alcance); un
recibo, sin límite de fecha; - devuelve los artículos (`DEV_ANULACION`)
y anula los consumos y egresos de las líneas no cobradas. - **Formato
carta (Fase 6B, agregado del usuario):** la factura y el recibo también
se imprimen en carta o media carta, con el logo (el de factura; si no
hay, el del login) y los colores del consultorio, y los mismos datos
fiscales que la hoja matricial (tipo y número, CAI, rango, fecha límite,
cliente y RTN, desglose, total en letras, pagos, leyenda, ORIGINAL o
COPIA, y ANULADO con el motivo). `FORMATO_FACTURA` decide qué formato se
abre al emitir; en la reimpresión desde FAC-03 el usuario elige, y las
dos quedan en la bitácora como COPIA. - **Caja
(FAC-05):** - Una caja abierta por usuario, y los documentos que emite
quedan en su sesión. - Con `CAJA_OBLIGATORIA = SI` no se factura sin
caja; con `NO` se permite, y el cuadre advierte esos documentos. -
Efectivo esperado = apertura + cobros en efectivo vigentes − salidas
vigentes. Una salida no deja el esperado en negativo. - **Salidas:** -
una salida puede crear su gasto en EGR-01 con solo FAC-05 · `CREAR`; -
ese gasto no cambia fecha ni monto ni se anula desde EGR-01; - la salida
se anula solo con la caja abierta, y anula su gasto. - **Cierre:** - lo
hace el dueño o el administrador, con lo contado por forma de pago; -
cualquier diferencia exige observación; - el cuadre guardado no cambia
aunque después se anule un documento. - Con la caja abierta se imprime
"CORTE PARCIAL -- NO ES CIERRE". - **Devolución al anular:** - si el
documento es de una caja cerrada o sin caja, la salida se registra en la
caja abierta de quien anula; - si es de una caja todavía abierta, no se
ofrece, porque el esperado de esa caja ya baja solo.

### 4.8 Egresos

  -----------------------------------------------------------------------
  Código                  Pantalla                Qué hace
  ----------------------- ----------------------- -----------------------
  EGR-01                  Gastos                  Lista los tres orígenes
                                                  (manual, compra y
                                                  consumo). Solo los
                                                  manuales se crean,
                                                  editan y anulan aquí,
                                                  con comprobante adjunto

  EGR-02                  Consumo interno         Insumos usados y no
                                                  cobrados, con paciente
                                                  y atención opcionales;
                                                  valorado al costo
                                                  promedio
  -----------------------------------------------------------------------

Reglas: - **Gasto manual:** - fecha no futura, monto mayor que 0 y una
categoría que no sea de sistema; - el proveedor y su número de documento
no repiten otro gasto ni una compra vigente; - la fecha y el monto se
editan solo dentro del mes en curso; los demás datos y el comprobante,
siempre; - el comprobante reemplazado se conserva en disco. - **Consumo
interno:** - fecha de hoy, hasta 100 artículos y sin existencia se
rechaza; - sin egreso si el costo es 0; - se anula con motivo,
devolviendo la existencia.

**Decisiones del usuario (Fase 7, 2026-12-08):** - el proveedor y el
número de documento del gasto son opcionales; el número exige proveedor;
la regla de no repetir aplica solo cuando vienen los dos, y en los dos
sentidos: una compra también se rechaza si un gasto manual vigente tiene
el mismo proveedor y número; - el comprobante es opcional al crear y se
agrega o reemplaza después; - el consumo se identifica por su número
interno ("Consumo N.º 15"), con huecos posibles, y lleva una observación
opcional de hasta 500 caracteres; - CLI-05 muestra los consumos del
paciente, de todas las sucursales, con artículos, cantidades y valor al
costo, solo con EGR-02 · `VER` y sin acciones; IMP-03 sigue sin montos;
- EGR-01 lista también los egresos de las líneas no cobradas de facturas
y recibos (origen documento); - todos los listados con tope llevan el
aviso "Mostrando N de M".

### 4.9 Reportes y dashboard

  -----------------------------------------------------------------------
  Código                  Reporte                 Contenido
  ----------------------- ----------------------- -----------------------
  REP-01                  Ingresos                Por fecha, tipo de
                                                  documento, forma de
                                                  pago, médico o
                                                  servicio; ingresos sin
                                                  ISV y el ISV aparte

  REP-02                  Egresos                 Por fecha, categoría,
                                                  proveedor y origen

  REP-03                  Utilidad (flujo de      Por mes: ingresos sin
                          caja)                   ISV − gastos manuales −
                                                  compras; el consumo de
                                                  insumos es informativo

  REP-04                  Reporte para el         Facturas SAR del mes
                          contador                por CAI: rango,
                                                  conteos, totales,
                                                  anuladas en cero,
                                                  saltos y Excel

  REP-05                  Recibos internos        Igual que REP-04 por
                                                  tipo de recibo; indica
                                                  si un salto coincide
                                                  con un cambio de
                                                  correlativo de CFG-03

  REP-06                  Historial financiero    Facturas, recibos,
                          del paciente            pagos e insumos; la
                                                  impresión queda en la
                                                  bitácora

  REP-07                  Existencias valorizadas Cantidad × costo; las
                                                  existencias negativas
                                                  salen aparte, sin valor

  REP-08                  Movimientos de          Por fecha, tipo y
                          inventario              artículo

  REP-09                  Consumo interno         Por artículo y por
                                                  paciente

  REP-10                  Artículos más vendidos  Por rango de fechas
                          y consumidos            

  DSH-01                  Dashboard               Indicadores con
                                                  comparación, tres
                                                  gráficas, citas del día,
                                                  existencias bajo mínimo
                                                  y alerta de CAI; cada
                                                  bloque según los
                                                  permisos del rol
  -----------------------------------------------------------------------

**Decisiones del usuario (Fase 8, 2026-12-11):**
- **"Todas las sucursales"** es para el administrador o para un usuario
  asignado a todas las sucursales activas, e incluye el historial de
  las inactivas.
- **REP-01** por forma de pago muestra lo cobrado con ISV, en la columna
  "Cobrado (ISV incluido)".
- **REP-03:** los insumos entregados sin cobrar en una factura o recibo
  van con el consumo interno, como dato informativo, sin restarse.
- **REP-04 y REP-05** no tienen tope. Los saltos de REP-05 se calculan
  sobre la serie completa del tipo de recibo (todas las sucursales).
- **REP-06** sigue la regla general de sucursal.
- **Bitácora:** solo queda la impresión de REP-06. El Excel de REP-04
  exige REP-04 · IMPRIMIR.
- **REP-07** muestra solo la existencia actual, sin los artículos en
  cero.
- **REP-09** muestra solo los consumos de EGR-02.
- **REP-10:** "consumidos" suma el consumo interno y las líneas no
  cobradas.
- **DSH-01**, permisos por bloque: ingresos con REP-01 · VER (desde el
  2026-12-12 es un indicador, ver abajo), citas con
  PAC-02 · VER, existencias con INV-05 · VER y CAI con FAC-01 · VER o
  CFG-02 · VER. Los bloques van en Inicio y en su ruta.

**Decisiones del usuario (Fase 8B, 2026-12-11):**
- En **Inicio**, cada bloque depende solo de su permiso; DSH-01 · VER es
  para la ruta `/dsh/DSH-01` y su entrada del menú.
- **REP-10:** ranking de 10, 20 (por omisión) o 50 artículos.
- **REP-07** incluye los artículos inactivos con existencia distinta de
  cero (como INV-01); los que no controlan inventario no salen.
- **DSH-01, citas del día:** las de toda la sucursal. Si el usuario está
  ligado a un médico, el bloque trae la casilla "Solo mis citas", marcada
  por omisión; al desmarcarla ve todas las de la sucursal.
- **Agotados (revisión de la 8B, 2026-12-12):** en INV-05 y en el bloque
  de existencias de DSH-01, un artículo cuenta como agotado solo si
  alguna vez tuvo movimientos en esa sucursal. Los que nunca tuvieron
  existencia ahí no aparecen como agotados. "Bajo mínimo" sigue igual.

**Indicadores y gráficas de DSH-01 e Inicio (decisión del usuario, 2026-12-12):**
- **Indicadores** del día, la semana y el mes, con flecha y porcentaje:
  pacientes atendidos (personas distintas), ingresos sin ISV, gastos
  (manuales + compras) y utilidad. Reemplazan el bloque de ingresos.
- **Comparación:** el mismo tramo del período anterior. Hoy, hasta la
  hora actual contra ayer hasta la misma hora; los gastos, que no
  guardan hora, contra ayer completo, con una nota. Si el período
  anterior fue cero: "Sin comparación". En gastos, subir es desfavorable.
- **Gráficas** con selector Día (30), Semana (12) y Mes (12): Pacientes
  (atenciones y pacientes nuevos), Ingresos (como REP-01) e Ingresos
  contra gastos, con la utilidad (como REP-03).
- **Semanas** de lunes a domingo, con la hora de Honduras.
- **Pacientes nuevos:** los de todo el consultorio; el paciente no tiene
  sucursal.
- **Permisos:** pacientes con PAC-01 · VER o CLI-05 · VER; ingresos con
  REP-01 · VER; gastos, utilidad e Ingresos contra gastos con
  REP-03 · VER. Sin permiso, no aparecen.
- **Sucursal:** un solo filtro para indicadores y gráficas, con "Todas"
  solo para quien las tiene todas. Los demás bloques siguen con la activa.

Los reportes de ingresos excluyen los documentos anulados. El ISV
cobrado en recibos internos se informa aparte y no se suma a los
ingresos. Cada reporte se imprime con el encabezado del consultorio y
los filtros aplicados.

### 4.10 Sucursales (Fase 4C)

El sistema queda listo para varias sucursales, pero opera con una
("Principal", código `PRI`). **Mientras haya una sola sucursal activa,
la interfaz no muestra nada nuevo** (ni selector, ni columnas, ni
filtros); solo existe la pantalla CFG-06 para quien tenga su permiso.

**Qué se comparte y qué es por sucursal:**

| Área | Alcance |
|---|---|
| Usuarios, roles, permisos | Compartidos. El usuario se asigna a una o varias sucursales; el administrador (rol de sistema) las tiene todas de forma implícita |
| Bitácora | Compartida; cada entrada guarda la sucursal en que se hizo |
| Datos del consultorio (nombre, RTN, logos, colores, leyendas) y parámetros (CFG-04, también horario y días de la agenda) | Compartidos |
| Impresiones | Encabezado con la dirección y el teléfono **de la sucursal**; la factura SAR queda pendiente con el contador (sección 9). Impresiones clínicas (decisión de la revisión de la 9A): la sucursal donde se **emitió** el documento: IMP-04, la de la constancia; IMP-01 e IMP-02, la de la atención; IMP-03, la de quien imprime (abarca varias atenciones). Facturas y reportes, la de la sesión |
| CAI y correlativo SAR | **Por sucursal:** el establecimiento del CAI es el de la sucursal; un CAI activo por sucursal y tipo |
| Recibo interno | Una sola serie para todas |
| Catálogos (médicos, servicios, artículos, impuestos, formas de pago, categorías, proveedores) | Compartidos, con los mismos precios |
| Costo promedio | **Global**, en el artículo, como hasta ahora (por confirmar con el contador) |
| Pacientes y expediente clínico | Compartidos: un expediente por paciente. La atención guarda la sucursal donde se hizo |
| Agenda | Por sucursal. Los médicos atienden en varias; el cruce de citas de un médico o de un paciente es global |
| Inventario (existencias, movimientos, compras, ajustes, consumo) | **Por sucursal.** Sin traspasos (versión futura): la mercadería que se mueve entre sucursales se registra con un ajuste que resta en una y otro que suma en la otra |
| Facturación | Por sucursal, con el CAI de la sucursal activa; **se anula solo desde la sucursal que emitió** |
| Caja | Por sucursal; **una caja abierta por usuario en total** |
| Egresos | Por sucursal |
| Cierre de mes | **General**, con la foto de REP-03 consolidada y por sucursal |
| Reportes y dashboard | Filtro de sucursal (la activa por omisión); "Todas" solo para quien tenga todas las sucursales |

**Sucursal activa:**
- La sesión trabaja en una sucursal, que va en el token y la API
  verifica en la base en cada petición (asignación vigente y sucursal
  activa). Las operaciones toman la sucursal de la sesión, nunca de los
  datos enviados.
- En el login se elige la sucursal solo si el usuario tiene varias, con
  la última usada preseleccionada. Sin ninguna sucursal activa no entra.
- El selector de la barra superior aparece solo si el usuario tiene
  varias; cambiar de sucursal no cierra la sesión y queda en la
  bitácora.
- En SEG-02, las casillas de sucursales por usuario se ven solo si hay
  más de una sucursal activa.

**CFG-06 (`VER`, `CREAR`, `EDITAR`):** código corto único en mayúsculas,
nombre único, dirección, teléfono, establecimiento SAR (3 dígitos,
único) y estado. No se desactiva la última sucursal activa ni una con
una caja abierta. El establecimiento no cambia si la sucursal ya tiene
CAI registrados. Cada cambio queda en la bitácora.

## 5. Cómo se conectan los módulos

  -------------------------------------------------------------------------------
  Operación      Inventario          Egresos        Caja           Reportes
  -------------- ------------------- -------------- -------------- --------------
  Emitir factura Resta los artículos Las líneas no  Queda en la    REP-01,
  o recibo       cobrados (`VENTA`); cobradas       sesión abierta REP-03, REP-04
                 los no cobrados     generan un     del emisor; el o REP-05,
                 generan `CONSUMO`   egreso al      efectivo sube  REP-06 y
                                     costo          el esperado    DSH-01

  Anular         Devuelve            Anula los      Baja el        Sale de los
  documento      (`DEV_ANULACION`)   egresos de las esperado de su ingresos; en
                                     líneas no      caja abierta,  REP-04 y
                                     cobradas       o crea la      REP-05 queda
                                                    salida de      en cero
                                                    devolución     

  Registrar      Suma y recalcula el Egreso         ---            REP-02,
  compra         costo               "Compras de                   REP-03, REP-07
                                     insumos"                      y REP-08

  Consumo        Resta (`CONSUMO`)   Egreso         ---            REP-02 y
  interno                            "Consumo de                   REP-09
                                     insumos"                      (informativo
                                                                   en REP-03)

  Salida de caja ---                 Gasto manual   Baja el        REP-02 y
  con gasto                          ligado a la    esperado       REP-03
                                     salida                        

  Cerrar mes     Advierte            Bloquea        Advierte cajas Guarda la foto
                 existencias         cambios en el  abiertas       de REP-03
                 negativas           mes                           
  -------------------------------------------------------------------------------

              PAC-01 ─► PAC-02 ─► CLI-02 ──► Receta / Notas / Constancias (IMP-01..04)
                                     │
                  "Facturar" ◄───────┤──────► "Insumos usados" ─► EGR-02 ─► inv + egr
                      │
    FAC-01 ──► fac.Documento ──► inv (VENTA / CONSUMO) ──► egr (no cobrado)
       │            │
       └─► FAC-05 (caja)        FAC-04 anula ─► inv (DEV_ANULACION) + egr anulado + devolución de caja
    INV-02 ──► inv (COMPRA) ──► egr (compra)
    Todo lo anterior ──► REP-01..10 / DSH-01        CFG-05 congela el mes (foto de REP-03)

## 6. Reglas de negocio que nunca se rompen

1.  El correlativo SAR se asigna en la base dentro de una transacción:
    sin duplicados ni saltos.
2.  No se emite factura SAR con el CAI vencido o el rango agotado; el
    sistema avisa antes.
3.  El recibo interno tiene su propia serie y nunca consume números del
    rango SAR.
4.  Una factura o recibo emitido no se edita ni se borra; solo se anula,
    con motivo y permiso.
5.  La anulación devuelve los artículos al inventario y excluye el
    documento de los ingresos.
6.  El impuesto se define por servicio o artículo, no por factura.
7.  Las líneas no cobradas no suman al total, pero descuentan inventario
    y generan egreso al costo.
8.  Cada movimiento de inventario guarda el documento que lo originó.
9.  Facturar sin stock es parametrizable; por defecto se permite con
    advertencia.
10. El menú muestra solo las pantallas permitidas y la API valida el
    permiso en cada endpoint.
11. Las acciones sensibles (anulaciones, recibos, ajustes, impresiones
    clínicas, cambios de configuración) quedan en la bitácora.

Además: - **Nada se borra:** documentos, movimientos, egresos, recetas,
adjuntos, constancias y salidas cambian de estado. Única excepción:
eliminar el historial clínico de un paciente (CLI-05 · `ELIMINAR`,
§4.5), que nunca toca datos fiscales ni de inventario. - **Meses cerrados:**
toda operación que inserte, edite o anule datos con fecha debe comprobar
en PostgreSQL que el período está abierto. La comprobación debe ocurrir
dentro de la transacción que modifica los datos. - **Concurrencia del
cierre:** el cierre y las operaciones del período deben coordinarse con
bloqueos transaccionales PostgreSQL para que una operación concurrente
no quede confirmada después del cierre. No depender solo de validaciones
en React o en el backend. - **Orden global de bloqueos:** toda operación
toma sus bloqueos siempre en este orden (cierre de mes → sucursal → sesión de caja →
tipo de documento → CAI → documento → salida de caja → compra, consumo o
ajuste → artículos → egreso), para evitar deadlocks.

## 7. Decisiones principales

-   **Precios y totales:**

    -   los precios se guardan sin ISV, y el precio no se edita al
        facturar;
    -   un servicio gratis lleva 100 % de descuento;
    -   no se emite un documento con total 0 (pendiente con el
        contador).

-   **Cliente:** el paciente es opcional; el nombre es obligatorio
    ("Consumidor final") y el RTN se puede editar.

-   **Imágenes** (logos, firma y sello) en la base, solo PNG o JPEG de
    hasta 512 KB. Los adjuntos clínicos van en disco y se respaldan con
    la base.

-   **Números con huecos posibles:** recetas y constancias salen de
    secuencias. No son documentos fiscales, así que un fallo puede dejar
    un hueco.

-   **Las impresiones se abren en otra pestaña** y la sesión se copia
    por `sessionStorage`.

-   **FAC-05 es opcional:** `CAJA_OBLIGATORIA` empieza en `NO`.

-   **Códigos de errores de negocio por rango (se generan en PostgreSQL y la API los traduce):**

      Rango   Esquema
      ------- ---------
      510xx   `seg`
      511xx   `cfg`
      512xx   `cat`
      513xx   `pac`
      514xx   `cli`
      515xx   `inv`
      516xx   `fac`
      517xx   `egr`
      518xx   `rep`

    Algunas funciones reutilizan códigos de otro esquema cuando
    aplican su misma regla; por ejemplo, la salida de caja con gasto usa
    los `517xx` de egresos. El detalle está en `docs/database.md`.

## 8. Fuera de alcance (versión 2)

-   **Nota de crédito SAR** para facturas de meses anteriores. Depende
    de lo que defina el contador: formato, CAI y correlativo propios,
    total o parcial, y efecto en REP-04.
-   **Catálogo CIE-10:** falta una fuente en español con licencia que
    permita usarlo. Hoy el diagnóstico es texto libre.
-   **Lotes y fechas de vencimiento:** cambian el núcleo del inventario.
-   **Traspasos entre sucursales** (antes INV-06, quitado en la Fase 5):
    mientras tanto se usan dos ajustes, uno que resta en la sucursal de
    origen y otro que suma en la de destino.

## 9. Pendientes con el contador

1.  Confirmar que los precios se guardan sin ISV, y el impuesto de
    consultas, medicamentos e insumos.
2.  Si el recibo interno calcula ISV (`RECIBO_CALCULA_ISV`) y qué hacer
    con el "ISV cobrado en recibos internos".
3.  Hoja de la factura SAR: la leyenda del pie, "Original / Copia" y los
    campos del adquirente exonerado.
4.  El documento con total 0.
5.  La nota de crédito SAR (ver la sección 8).
6.  Revisar REP-04 y su Excel con un mes real.
7.  Cuándo se cierra cada mes y quién autoriza reabrir.
8.  Si los faltantes y sobrantes de caja deben registrarse como gasto o
    ingreso.
9.  Confirmar el egreso al costo promedio para el consumo interno y las
    líneas no cobradas.
10. Con varias sucursales: qué datos del establecimiento lleva la
    factura SAR (dirección, teléfono, nombre de la sucursal) y si
    cambia algo en REP-04.
11. Confirmar el costo promedio **global** (uno por artículo para toda
    la empresa) aunque la existencia sea por sucursal.
12. **Compras (Fase 5B): decisiones provisionales del usuario,
    pendientes de confirmar:**
    -   la fecha de la compra es la de la factura del proveedor (pasada
        o de hoy, nunca futura, en un mes abierto), y el egreso toma
        esa misma fecha;
    -   el costo de la línea incluye el ISV pagado (lo que realmente se
        pagó);
    -   el proveedor y el número de factura son obligatorios, y el par
        no se repite en otra compra vigente;
    -   al anular una compra, el costo promedio **no** se revierte;
    -   si la existencia total está en 0 o en negativo, el costo nuevo
        es el de la compra; las muestras con costo 0 sí entran al
        promedio.
13. **Facturación (Fase 6A): decisiones provisionales del usuario,
    pendientes de confirmar:**
    -   el ISV se redondea **una vez por tasa**, sobre la suma de los
        importes gravados al 15 % y al 18 % (no línea por línea);
    -   el documento con total 0 se rechaza (punto 4);
    -   las líneas no cobradas generan un egreso al costo promedio por
        documento, con la fecha del documento (punto 9);
    -   la hoja matricial lleva el nombre, el RTN y el logo de factura
        (si `MOSTRAR_LOGO_FACTURA = SI`) del consultorio, la dirección y
        el teléfono de la sucursal, y en el pie la leyenda de factura o
        de recibo de CFG-01; sin campos del adquirente exonerado
        (puntos 3 y 10).
14. **Formato carta (Fase 6B):** confirmar si la modalidad del CAI
    permite emitir la factura en formato carta (impresa en una
    impresora común) y cuál formato es el original: la hoja matricial o
    la carta (`FORMATO_FACTURA`).

## 10. Puesta en producción en Render

### 10.1 Ambientes

-   **Base de datos:** PostgreSQL administrado en Render, base
    `clinica_kw1m`. Es la misma base para la construcción y para
    producción.
-   **Backend:** .NET 10 Web API, publicado como Web Service en Render.
-   **Frontend:** React + Vite, publicado como Static Site en Render.
-   **Conexiones:** cadena de conexión, JWT y demás secretos solo en
    variables de entorno de Render. Conexión privada (interna) entre la
    API y la base cuando esté disponible. Nada de credenciales en Git,
    logs ni documentación.
-   **Migraciones al desplegar:** se aplican de forma controlada (una
    sola vez, no por cada instancia que arranca) y nunca son
    destructivas.
-   **Limpieza antes de salir a producción:** los datos de prueba que
    queden de la construcción se identifican y se eliminan con un
    script revisado y autorizado. Después de esto rige "nada se borra".
-   **Plan de Render:** confirmar que la base está en un plan de pago,
    con respaldos, antes de cargar datos reales.

### 10.2 Seguridad y configuración

-   Configurar la cadena de conexión PostgreSQL mediante variable de
    entorno.
-   Configurar JWT y demás secretos únicamente mediante variables
    seguras de Render.
-   Usar un usuario de base con los permisos mínimos necesarios para la
    aplicación.
-   Mantener HTTPS.
-   Configurar CORS para el dominio real del frontend.
-   Configurar `ForwardedHeaders` correctamente detrás del proxy.
-   Mantener límite de peticiones por IP en el login.
-   Verificar permisos por endpoint y estado activo de usuario/rol.
-   No exponer excepciones PostgreSQL, cadenas de conexión ni secretos.

### 10.3 Despliegue en Render

1.  Crear/publicar la API .NET 10 como Web Service.
2.  Publicar React compilado como Static Site.
3.  Configurar variables de entorno para API, JWT, PostgreSQL y CORS.
4.  Configurar rutas SPA para que React Router resuelva correctamente
    las rutas.
5.  Configurar health check del backend.
6.  Verificar conexión privada a PostgreSQL cuando aplique.
7.  Asegurar que las migraciones se ejecuten de forma controlada y no
    simultáneamente por múltiples réplicas de la API.
8.  No ejecutar migraciones destructivas automáticamente al iniciar cada
    instancia.
9.  Probar despliegue y reinicio sin pérdida de datos.
10. Verificar logs y errores sin registrar información clínica sensible.

### 10.4 Archivos y adjuntos clínicos

El diseño original guarda adjuntos en disco. En Render el filesystem del
servicio es efímero por defecto.

-   No guardar archivos clínicos en una carpeta temporal del contenedor.
-   Elegir y documentar almacenamiento persistente o almacenamiento de
    objetos externo.
-   Si se usa disco persistente, considerar que está vinculado al
    servicio y puede limitar escalado y despliegues sin interrupción.
-   Guardar en PostgreSQL metadatos, nombre, tipo, tamaño, ruta/clave y
    estado del adjunto, en `cli`.
-   Aplicar los límites de tamaño y tipos de la sección 4.5 (PDF, JPG o PNG
    de hasta 10 MB).
-   Configurar respaldos de los archivos además de los respaldos de
    PostgreSQL.
-   Probar lectura, descarga, sustitución lógica y conservación de
    adjuntos.

### 10.5 Respaldos y recuperación

-   Activar el mecanismo de backup/PITR que corresponda al plan de
    Render contratado.
-   Confirmar retención y límites reales del plan.
-   Respaldar también los archivos clínicos.
-   Documentar responsable, frecuencia y procedimiento de restauración.
-   Realizar una prueba real de restauración en un entorno separado
    antes de producción.
-   No considerar suficiente un backup sin haber probado su
    restauración.

### 10.6 Datos reales y validación final

Cargar y verificar:

-   Datos del consultorio y logos.
-   CAI real, rango, fecha límite y parámetros SAR.
-   Tipos de documento y parámetros acordados con el contador.
-   Catálogos.
-   Médicos con firma y sello.
-   Usuarios y permisos de Médico, Recepción y Cajero.
-   Cambio de contraseña del administrador inicial.

Pruebas de punta a punta:

-   Login, roles, permisos y cambio de contraseña.
-   Paciente, cita, atención, expediente, receta y constancia.
-   Compras, inventario, kárdex, ajustes y consumo interno.
-   Factura SAR en la impresora matricial real.
-   Recibo interno, caja, corte, cierre y anulación con devolución.
-   Gastos manuales y reportes.
-   REP-01 a REP-10, dashboard y Excel de REP-04.
-   Cierre de mes, reapertura con motivo, nuevo cierre y consulta de
    fotografías.
-   Bloqueo de operaciones en meses cerrados, incluidas solicitudes
    concurrentes.

### 10.7 Seguridad de datos clínicos

-   Limitar el acceso a expedientes según roles y permisos.
-   Usar HTTPS en todas las comunicaciones.
-   Evitar datos clínicos personales en logs, mensajes de error y
    telemetría innecesaria.
-   Proteger adjuntos contra acceso público no autorizado.
-   Definir política de retención y respaldo.
-   Validar que los entornos de desarrollo/pruebas no expongan datos
    reales innecesariamente.

## 11. Pendientes antes de entregar

-   **Pruebas manuales en el navegador** de todos los módulos, incluidas
    las impresiones y la navegación entre módulos con la carga diferida.
-   **Factura SAR en la impresora matricial real.**
-   **Permisos de los roles Médico, Recepción y Cajero**, además del
    Administrador.
-   **Registrar el CAI real:** sin un CAI activo solo se emiten recibos
    internos.
-   **Cambio de contraseña del administrador inicial.**

## 12. Instrucciones de trabajo para Claude Code

### 12.1 Cómo se trabaja

1.  **Una fase por sesión.** Al iniciar, leer `CLAUDE.md`, este
    documento, `docs/plan.md`, `docs/database.md` y `docs/progreso.md`.
2.  **Antes de escribir código**, mostrar en pocas líneas qué se va a
    construir en la fase (tablas, funciones, endpoints, pantallas,
    pruebas) y preguntar si hay alguna decisión ambigua.
3.  **Base de datos:** cada objeto se escribe primero como migración en
    `db/migrations/`, se hace commit y luego se aplica en `clinica_kw1m`
    con el MCP. Actualizar `docs/database.md`.
4.  **Backend:** controller → service → repository; permisos en cada
    endpoint; bitácora en las acciones sensibles.
5.  **Frontend:** pantallas del módulo con su ruta, permisos del menú e
    impresiones cuando apliquen.
6.  **Pruebas:** cada regla de negocio lleva su prueba (unitaria, de
    integración con rollback o HTTP). Las reglas transaccionales
    (correlativos, inventario, caja, cierre) llevan pruebas de
    concurrencia.
7.  **Cierre de la fase:** `dotnet test`, `npm run lint` y
    `npm run build` en verde; actualizar `docs/progreso.md`; commits
    separados por repo en la rama `dav_cambios`; sin push; detenerse
    para revisión.

### 12.2 Uso del MCP

-   Al iniciar cada sesión, confirmar que la conexión es a PostgreSQL,
    base `clinica_kw1m`.
-   El MCP aplica las migraciones ya guardadas en Git y sirve para
    inspeccionar; no sustituye el control de versiones.
-   Prohibido sin autorización explícita: `DROP` de esquemas o tablas
    con datos, `TRUNCATE` y `DELETE` masivo.
-   No imprimir credenciales ni cadenas de conexión.

### 12.3 Criterios de aceptación

-   Todos los módulos de la sección 4 funcionan con sus reglas.
-   Se cumplen las reglas de la sección 6: permisos, bitácora,
    integridad, correlativos sin duplicados ni saltos y transacciones.
-   El cierre mensual es sencillo: cerrar, reabrir con motivo, volver a
    cerrar y consultar historial y fotografía.
-   Los meses cerrados se protegen en la base de datos.
-   Los adjuntos clínicos sobreviven reinicios y despliegues.
-   Los respaldos y la restauración se probaron.
-   Las pruebas automáticas, el lint y el build pasan.
-   La documentación coincide con el código y la base real.

**Regla de alcance:** no agregar funcionalidades que no estén en este
documento. Si una decisión funcional es ambigua, documentarla y pedir
confirmación. No inventar reglas clínicas, fiscales ni contables.
