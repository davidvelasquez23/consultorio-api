# 12. Seguridad

Aquí se decide quién entra al sistema y qué puede hacer.

**Quién las usa normalmente:** solo el administrador.

## Cómo se relacionan usuarios, roles y permisos

- Un **usuario** es una persona. Cada quien tiene el suyo.
- Un **rol** es un puesto: Recepción, Médico, Cajero.
- Los **permisos** se dan al rol, no a la persona. Todos los usuarios con el mismo rol pueden hacer lo mismo.

Para dar acceso a alguien nuevo, siga este orden:

1. Revise que exista el rol (SEG-03).
2. Revise los permisos de ese rol (SEG-04).
3. Cree el usuario con ese rol (SEG-02).

## Usuarios (SEG-02)

**Para qué sirve:** crear y administrar los accesos de las personas.

[Captura: lista de usuarios]

### Cómo crear un usuario

1. Pulse **Nuevo usuario**.
2. Escriba el **Usuario**: de 3 a 50 caracteres, con letras sin tildes, números, puntos o guiones. No se puede cambiar después.
3. Escriba el **Nombre completo** y el correo.
4. Elija el **Rol**.
5. Si la persona es médico, elija su nombre en **Médico ligado**.
6. Si hay varias sucursales, marque en cuáles trabaja.
7. Guarde. El sistema muestra una contraseña temporal.
8. Anótela y entréguela a la persona en privado. Después pulse **Ya la anoté**.

> **Importante:** la contraseña temporal se muestra **una sola vez**. Si la pierde, restablézcala de nuevo.

### Cómo restablecer una contraseña

1. Busque al usuario y pulse **Resetear contraseña**.
2. Confirme, anote la contraseña temporal y entréguela.

La persona deberá cambiarla al entrar. Úselo también si alguien se bloqueó y no recuerda su contraseña.

### Cómo desactivar un usuario

Hágalo el mismo día en que la persona deja de trabajar en el consultorio.

1. Pulse **Desactivar** en su fila y confirme.

Sus sesiones abiertas se cierran. Lo que hizo en el sistema se conserva a su nombre.

### Reglas importantes

- Cada persona usa su propio usuario. No cree usuarios compartidos.
- Un médico se liga a un solo usuario, y un usuario a un solo médico.
- Sin médico ligado, la persona no puede emitir constancias ni incapacidades.
- No puede desactivar su propio usuario.
- Siempre debe quedar al menos un administrador activo.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "El médico … ya está ligado al usuario…" | Cada médico tiene un solo usuario. Revise cuál es el correcto. |
| "Elija al menos una sucursal para el usuario." | Marque una o más sucursales. |
| "El rol … está inactivo y no se puede asignar." | Active el rol o elija otro. |
| "No se puede desactivar al último administrador activo." | Cree o active antes a otro administrador. |

## Roles (SEG-03)

**Para qué sirve:** definir los puestos del consultorio.

### Cómo crear un rol

1. Pulse **Nuevo rol**.
2. Escriba el **Nombre** y la **Descripción** y guarde.
3. Dele permisos en Permisos (SEG-04). Un rol nuevo empieza sin ninguno.

### Reglas importantes

- No se desactiva un rol que tenga usuarios activos. Asígneles antes otro rol.
- El rol de administrador es del sistema: siempre tiene todos los permisos y no se desactiva.

## Permisos (SEG-04)

**Para qué sirve:** decidir qué pantallas ve cada rol y qué puede hacer en ellas.

[Captura: tabla de permisos de un rol]

### Cómo cambiar los permisos de un rol

1. Elija el **Rol**.
2. Marque o desmarque las casillas.
3. Pulse **Guardar**. Los cambios se aplican de inmediato.

### Qué significa cada permiso

| Permiso | Qué permite |
|---|---|
| Ver | Entrar a la pantalla y consultar. |
| Crear | Agregar registros nuevos. En Caja: abrir la caja y registrar salidas. |
| Editar | Modificar, activar y desactivar. En Caja: cerrarla. En Cierre de mes: cerrar el mes. |
| Anular | Anular documentos con un motivo. En Cierre de mes: reabrir el mes. |
| Imprimir | Imprimir y descargar. |
| Recibo | Emitir recibos internos. |
| Sin stock | Facturar un artículo sin existencia. |
| Eliminar | Eliminar el historial clínico de un paciente. No se puede deshacer. |

### Reglas importantes

- Al marcar cualquier permiso se marca también **Ver**. Al quitar **Ver** se quitan los demás.
- Dé solo los permisos que cada puesto necesita.
- Los permisos del administrador no se editan.

## Bitácora (SEG-06)

**Para qué sirve:** ver quién hizo cada cosa en el sistema y cuándo. Sirve para aclarar dudas y revisar el buen uso.

[Captura: bitácora filtrada por usuario]

### Cómo consultarla

1. Elija las fechas. Al abrir se muestra el día de hoy.
2. Filtre por usuario, pantalla o acción, si lo necesita.
3. Pulse **Buscar**.
4. Abra el detalle de un renglón para ver cómo estaba el dato antes y cómo quedó después.

### Reglas importantes

- La bitácora no se puede modificar ni borrar. Ni siquiera el administrador puede hacerlo.

## Anexo: Permisos sugeridos por puesto

> **Esto es una sugerencia.** El administrador debe revisarla y adaptarla a la forma de trabajo del consultorio antes de aplicarla. El sistema no trae estos permisos puestos: hay que marcarlos en Permisos (SEG-04).

La tabla indica las pantallas y acciones que cada puesto necesita normalmente según su función. Una raya (—) significa que ese puesto no suele necesitar la pantalla.

| Pantalla | Recepción | Médico | Cajero |
|---|---|---|---|
| Dashboard (DSH-01) | Ver | Ver | Ver |
| Pacientes (PAC-01) | Ver, Crear, Editar | Ver, Crear, Editar | Ver |
| Agenda (PAC-02) | Ver, Crear, Editar | Ver, Crear, Editar | — |
| Antecedentes (CLI-01) | — | Ver, Crear, Editar | — |
| Atención (CLI-02) | — | Ver, Crear, Editar, Anular, Imprimir | — |
| Recetas (CLI-03) | — | Ver, Crear, Anular, Imprimir | — |
| Adjuntos (CLI-04) | — | Ver, Crear, Anular | — |
| Historial (CLI-05) | — | Ver, Imprimir | — |
| Facturación (FAC-01) | — | — | Ver, Crear, Recibo |
| Consulta y reimpresión (FAC-03) | — | — | Ver, Imprimir |
| Caja (FAC-05) | — | — | Ver, Crear, Editar, Anular, Imprimir |
| Existencias (INV-01) | — | Ver | Ver |
| Consumo interno (EGR-02) | — | Ver, Crear | — |

### Por qué se sugiere así

- **Recepción** registra pacientes y maneja la agenda. No necesita ver datos clínicos ni dinero.
- **Médico** lleva el expediente completo y registra los insumos que usa. El permiso **Anular** en Atención es para corregir sus constancias e incapacidades. Con **Crear** en Pacientes puede registrar a quien llega sin cita.
- **Cajero** factura, cobra y maneja su propia caja. El permiso **Anular** en Caja es para corregir sus salidas mientras la caja está abierta.

### Casos que el administrador debe decidir

| Si en su consultorio… | Considere |
|---|---|
| Recepción también cobra | Dar a Recepción los permisos del Cajero, o crear un rol nuevo que junte los dos. |
| Recepción escanea exámenes | Dar Ver y Crear en Adjuntos (CLI-04). Tendrá acceso a los archivos clínicos del paciente. |
| El cajero factura desde la atención | Dar Ver en Atención (CLI-02). Podrá leer las consultas; si no es necesario, es mejor que facture buscando al paciente. |
| El médico quiere ver las facturas en el historial | Dar Ver en Consulta y reimpresión (FAC-03). |
| Alguien lleva el inventario y las compras | Crear un rol aparte, con las pantallas de Inventario (INV-01 a INV-05) y Ver en Artículos y Proveedores. |

### Permisos delicados

Conviene dejarlos solo al administrador, o darlos a una persona de confianza con una razón clara:

- **Anular** en Anulación (FAC-04): deja sin efecto facturas y recibos.
- **Sin stock** en Facturación (FAC-01): permite dejar existencias en negativo.
- **Eliminar** en Historial (CLI-05): borra información clínica para siempre.
- **Anular** en Cierre de mes (CFG-05): reabre un mes ya cerrado.
- Todas las pantallas de Configuración y de Seguridad.
