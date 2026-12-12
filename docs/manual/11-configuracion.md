<!-- parte: Parte IV. Administración del sistema -->
# 11. Configuración

Estas pantallas definen cómo trabaja todo el sistema. Un cambio aquí afecta a todos los usuarios.

**Quién las usa normalmente:** solo el administrador.

## Datos del consultorio (CFG-01)

**Para qué sirve:** definir el nombre, los datos, los logos y los colores que se ven en el sistema y en las hojas impresas.

[Captura: datos del consultorio, con los logos y los colores]

### Cómo cambiar los datos generales

1. Escriba el nombre, la dirección, los teléfonos, el correo y el RTN.
2. Escriba la **Leyenda de la factura** y la **Leyenda del recibo interno**: el texto que sale al pie de cada hoja.
3. Pulse **Guardar datos**. Con **Descartar cambios** vuelve a lo que estaba guardado.

### Cómo cambiar los logos

1. Elija cuál va a cambiar: el de ingreso y menú, o el de la factura.
2. Suba la imagen: PNG o JPEG, de hasta 512 KB.

### Cómo cambiar los colores

1. Elija el color primario (menú y botones) y el secundario (encabezados).
2. Mire la vista previa.
3. Pulse **Guardar colores**.
4. Pulse **Recargar ahora** para verlos aplicados.

Con **Restaurar colores predeterminados** vuelven los originales.

### Reglas importantes

- El RTN lleva 14 dígitos, sin guiones.
- Consulte con el contador el texto de la leyenda de la factura.

## Parámetros SAR (CFG-02)

**Para qué sirve:** registrar el CAI que autoriza la SAR para emitir facturas.

[Captura: CAI activo con los números restantes y la fecha límite]

### Cómo registrar un CAI nuevo

Tenga a mano la autorización de la SAR.

1. Revise en la barra superior que esté en la sucursal correcta. Cada sucursal tiene su propio CAI.
2. Pulse **Registrar CAI nuevo**.
3. Copie los datos de la autorización: CAI, punto de emisión, tipo, rango inicial, rango final y fecha límite.
4. Compare cada número con el documento.
5. Pulse **Registrar CAI**.

El CAI anterior queda inactivo desde ese momento.

> **Importante:** registre el CAI nuevo solo cuando vaya a empezar a usarlo. Las facturas siguientes tomarán la numeración nueva de inmediato.

### Cómo corregir un CAI

Pulse **Corregir**. Solo se puede mientras no se haya emitido ninguna factura con él.

### Qué significa cada estado

| Estado | Significado |
|---|---|
| Activo | Se puede facturar con normalidad. |
| Por vencer | Se acerca la fecha límite. Gestione uno nuevo. |
| Por agotarse | Quedan pocos números. Gestione uno nuevo. |
| Vencido | Pasó la fecha límite. No se emiten facturas. |
| Agotado | Se usaron todos los números. No se emiten facturas. |
| Inactivo | Fue reemplazado por otro. Se conserva para las reimpresiones. |

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "El CAI debe tener el formato…" | Cópielo otra vez, con sus guiones. |
| "La fecha límite de emisión debe ser hoy o una fecha posterior." | Revise la fecha. Un CAI vencido no se puede registrar. |
| "El rango se cruza con el del CAI…" | Esos números ya pertenecen a otro CAI. Revise el rango. |
| "Ese CAI ya está registrado." | Búsquelo en la lista. |
| "El CAI ya tiene facturas emitidas y no se puede corregir. Registre un CAI nuevo." | Consulte con el contador antes de seguir. |

## Tipos de documento (CFG-03)

**Para qué sirve:** cambiar el nombre de los documentos y la numeración de los recibos internos.

### Cómo cambiar la numeración del recibo

1. Pulse **Editar** en el recibo.
2. Cambie el prefijo o el número siguiente.
3. Guarde.

### Reglas importantes

- El número siguiente del recibo **solo puede subir**. Si lo sube, quedarán números sin usar, y el reporte de recibos los señalará.
- La factura toma su numeración del CAI. Aquí solo se cambia su nombre.

## Parámetros generales (CFG-04)

**Para qué sirve:** definir reglas de facturación, avisos y horario de la agenda.

[Captura: parámetros generales agrupados]

### Cómo cambiar un parámetro

1. Busque el grupo: Facturación, Alertas del CAI o Agenda.
2. Cambie el valor.
3. Pulse **Guardar parámetros**.

### Qué hace cada parámetro

| Parámetro | Qué define |
|---|---|
| Facturar sin existencia | Si el sistema pregunta y permite seguir (ADVERTIR), o si lo impide (BLOQUEAR). |
| Logo en la factura | Si el logo sale en la hoja matricial. |
| Formato de la factura | Si la hoja sale para impresora matricial o en tamaño carta. |
| ISV en recibos internos | Si los recibos internos calculan el impuesto. |
| Caja obligatoria | Si se exige una caja abierta para facturar. |
| Alertas del CAI | Con cuántos días y con cuántos números de anticipación avisa el sistema. |
| Agenda | Días de atención, hora de inicio, hora de fin y duración normal de una cita. |

### Reglas importantes

- Consulte con el contador antes de cambiar el impuesto en los recibos internos o el formato de la factura.
- Se recomienda activar **Caja obligatoria** cuando todos los que cobran ya sepan usar la caja. Así ningún cobro queda fuera de un cuadre.

## Cierre de mes (CFG-05)

**Para qué sirve:** bloquear un mes terminado para que sus cifras ya no cambien.

[Captura: vista previa del cierre con sus avisos]

### Cómo cerrar un mes

1. Revise la vista previa: ingresos, egresos y utilidad.
2. Lea los avisos, por ejemplo cajas abiertas o existencias negativas. No impiden cerrar, pero conviene resolverlos antes.
3. Pulse **Cerrar** con el mes indicado.
4. Confirme con **Cerrar mes**.

### Cómo reabrir un mes

1. Pulse **Reabrir**. Solo aparece para el último mes cerrado.
2. Escriba el motivo.
3. Confirme con **Reabrir mes**.
4. Haga la corrección y cierre el mes otra vez.

### Cómo ver un cierre anterior

En el historial, pulse **Ver foto**. Muestra las cifras tal como quedaron al cerrar.

### Reglas importantes

- El cierre es para **todo el consultorio**, con todas sus sucursales.
- Los meses se cierran en orden, y solo después de que terminan.
- Con el primer cierre quedan cerrados también todos los meses anteriores.
- Un mes cerrado bloquea facturas, anulaciones, caja, compras, ajustes, consumos y gastos con fecha de ese mes. No bloquea los datos clínicos.
- Acuerde con el contador cuándo se cierra cada mes y quién autoriza reabrirlo.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "Los meses se cierran en orden: el siguiente por cerrar es…" | Cierre primero el mes indicado. |
| "El mes … todavía no termina: se podrá cerrar desde el…" | Espere a esa fecha. |
| "El motivo de la reapertura es obligatorio…" | Explique por qué se reabre. |

## Sucursales (CFG-06)

**Para qué sirve:** registrar los locales del consultorio.

### Cómo agregar una sucursal

1. Pulse **Nueva sucursal**.
2. Escriba el código, el nombre, la dirección y el teléfono.
3. Escriba el **establecimiento SAR**: los 3 dígitos que asigna la SAR a ese local.
4. Guarde.
5. Asigne la sucursal a sus usuarios en Usuarios (SEG-02).
6. Cámbiese a esa sucursal y registre su CAI en Parámetros SAR (CFG-02).

### Reglas importantes

- El código lleva de 2 a 10 letras o números, sin espacios.
- El establecimiento no se cambia cuando la sucursal ya tiene un CAI.
- No se desactiva la única sucursal activa ni una que tenga una caja abierta.
- La dirección y el teléfono de la sucursal salen en sus facturas.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "La sucursal tiene una caja abierta: ciérrela antes de desactivar la sucursal." | Cierre esa caja en Caja (FAC-05). |
| "Es la única sucursal activa: no se puede desactivar." | Siempre debe quedar una sucursal activa. |
| "La sucursal ya tiene CAI registrados: su establecimiento no se puede cambiar." | Consulte con el contador. |
