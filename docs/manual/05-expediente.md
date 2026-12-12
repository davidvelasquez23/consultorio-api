# 5. Expediente clínico

El expediente reúne toda la información clínica de un paciente en cinco pestañas: **Antecedentes**, **Atenciones**, **Recetas**, **Adjuntos** e **Historial**.

## Abrir el expediente de un paciente

Puede llegar de tres formas:

- desde Pacientes (PAC-01), con el botón **Expediente**;
- desde una cita de la agenda, con el botón **Expediente**;
- desde el menú, en cualquier pantalla del expediente: busque al paciente y pulse **Abrir expediente**.

Arriba siempre verá los datos del paciente. Si tiene alergias vigentes, aparecen en un aviso rojo. Para ver a otra persona, pulse **Cambiar paciente**.

[Captura: encabezado del expediente con el aviso de alergias]

> **Importante:** antes de escribir, confirme el nombre del paciente en el encabezado.

## Antecedentes (CLI-01)

**Para qué sirve:** registrar alergias, enfermedades crónicas, cirugías y medicamentos de uso habitual.

**Quién la usa normalmente:** los médicos.

### Cómo agregar un antecedente

1. Pulse **Nuevo antecedente**.
2. Elija el **Tipo**: Alergia, Enfermedad crónica, Cirugía o Medicamento.
3. Escriba la **Descripción** y, si hace falta, las **Notas**.
4. Guarde.

### Cómo indicar que un antecedente ya no aplica

1. Pulse **Editar** en el antecedente.
2. Desmarque la casilla **Vigente**.
3. Guarde.

### Reglas importantes

- Los antecedentes no se borran: se marcan como no vigentes.
- Solo las alergias **vigentes** aparecen en el aviso rojo del encabezado.
- A un paciente inactivo no se le agregan antecedentes nuevos, pero los que tiene se pueden editar.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "La descripción del antecedente es obligatoria." | Escriba a qué es alérgico, qué enfermedad tiene, etc. |
| "El paciente está inactivo: reactívelo en Pacientes…" | Reactive al paciente si va a atenderse de nuevo. |

## Atención (CLI-02)

**Para qué sirve:** registrar cada consulta. Desde la atención se hacen también las recetas, las notas aclaratorias, las constancias y las incapacidades.

**Quién la usa normalmente:** los médicos.

[Captura: formulario de nueva atención]

### Cómo registrar una atención

1. Pulse **Nueva atención**, o **Atender** desde la cita.
2. Revise el **Médico**. Si su usuario está ligado a un médico, la atención queda a su nombre.
3. Escriba el **Motivo** de la consulta. Es el único campo clínico obligatorio.
4. Llene los signos vitales que haya tomado. El índice de masa corporal se calcula solo con el peso y la talla.
5. Escriba el examen físico, el diagnóstico y el tratamiento. En el diagnóstico puede incluir el código CIE-10.
6. Pulse **Guardar atención**.

### Cómo corregir una atención de hoy

1. Pulse **Editar** en la atención.
2. Cambie lo necesario y guarde.

Solo puede hacerlo el médico que atendió o el administrador, y solo el mismo día.

### Cómo aclarar una atención de otro día

1. Pulse **Ver** en la atención.
2. Pulse **Nota aclaratoria**.
3. Escriba la aclaración (hasta 2000 caracteres) y pulse **Guardar nota**.

La agrega el médico que atendió o el administrador. La nota queda junto a la atención, con fecha y autor. No se edita ni se anula: revísela antes de guardar. Si hace falta corregirla, agregue otra.

### Cómo emitir una constancia

1. Pulse **Ver** en la atención y luego **Constancia**.
2. Elija una **Plantilla**: En blanco, Asistencia a consulta, Buena salud o Para centro educativo.
3. Revise y complete el texto. Puede cambiarlo todo.
4. Pulse **Emitir constancia** e imprímala.

Puede emitirla cualquier médico activo con usuario ligado. Sale a su nombre, aunque la atención la haya hecho otro médico.

### Cómo emitir una incapacidad

1. Pulse **Ver** en la atención y luego **Incapacidad**.
2. Escriba los **Días de reposo** (de 1 a 90).
3. Elija la fecha **Desde**. La fecha final se calcula sola.
4. Agregue un texto si lo necesita. El botón **Copiar diagnóstico** trae el de la atención.
5. Pulse **Emitir incapacidad** e imprímala.

> **Importante:** el diagnóstico es información privada del paciente. Inclúyalo en la incapacidad solo cuando corresponda.

### Cómo anular una constancia o una incapacidad

1. Abra la atención y busque el documento.
2. Pulse **Anular**, escriba el motivo y confirme.
3. Emita la correcta.

La anula quien la emitió o el administrador.

### Otros botones de cada atención

| Botón | Para qué sirve |
|---|---|
| **Receta** | Hacer una receta de esa consulta. |
| **Facturar** | Abrir la facturación con el paciente y el médico ya puestos. |
| **Insumos usados** | Registrar los materiales que se gastaron en la consulta (capítulo 8). |
| **Imprimir atención** | Imprimir la consulta en carta o media carta. Con la casilla **Solo la nota** sale sin las recetas ni los adjuntos. |

### Reglas importantes

- Una atención no se anula ni se borra. Tampoco se cambian el paciente ni el médico.
- La nota aclaratoria es para atenciones de días anteriores. La de hoy se edita.
- La incapacidad la emite solo el médico que hizo la atención, dentro de los últimos 7 días.
- La fecha de inicio del reposo va desde el día de la atención hasta 7 días después.
- Las impresiones clínicas no muestran precios. Cada impresión queda registrada.
- El cierre de mes no bloquea las atenciones.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "La atención solo se edita el mismo día. Para aclarar algo, use una nota aclaratoria." | Agregue una nota aclaratoria. |
| "Solo el médico que hizo la atención o el administrador pueden editarla." | Pida la corrección al médico que atendió. |
| "La presión arterial lleva los dos valores: sistólica y diastólica." | Complete el valor que falta o deje los dos vacíos. |
| "Solo un médico ligado a su usuario y activo emite constancias e incapacidades." | Pida al administrador que ligue su usuario a su nombre de médico en Usuarios (SEG-02). |
| "La incapacidad la emite solo el médico que hizo la atención." | Debe emitirla ese médico, con su propio usuario. |
| "La incapacidad se emite solo para atenciones de los últimos 7 días." | La atención es muy antigua. Hace falta una atención nueva. |
| "La constancia está anulada: no se imprime." | Emita otra. |

## Recetas (CLI-03)

**Para qué sirve:** hacer, consultar, imprimir y anular recetas.

**Quién la usa normalmente:** los médicos.

[Captura: receta nueva con dos medicamentos]

### Cómo hacer una receta

1. Abra la atención y pulse **Nueva receta** (o **Receta** en la lista de atenciones).
2. Escriba el **Medicamento**. Si el consultorio lo tiene en su lista de artículos, puede buscarlo y elegirlo.
3. Escriba la presentación, la **Dosis e indicaciones**, la duración y la cantidad. El medicamento y las indicaciones son obligatorios.
4. Para otro medicamento, pulse **Agregar medicamento**.
5. Revise todo y pulse **Guardar receta**.
6. Pulse **Imprimir receta**.

### Cómo reimprimir una receta

1. Busque la receta en la pestaña Recetas.
2. Pulse **Imprimir** y elija el papel: **Media carta** o **Carta**.

### Cómo anular una receta

1. Pulse **Anular** en la receta.
2. Escriba el motivo y confirme.
3. Haga una nueva desde la atención.

### Reglas importantes

- La receta siempre sale de una atención.
- Una receta guardada no se edita. Una receta anulada no se imprime.
- La receta **no descuenta inventario**. La existencia baja cuando el medicamento se factura.
- Si el médico tiene su firma cargada en el sistema, aparece en la hoja. Si no, sale una línea para firmar a mano.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "La receta debe tener al menos un medicamento." | Agregue un medicamento con sus indicaciones. |
| "La receta no se edita ni se borra; si tiene un error, anúlela y haga otra." | Anúlela y haga una nueva. |
| "La receta está anulada: no se imprime." | Imprima la receta vigente. |

## Adjuntos (CLI-04)

**Para qué sirve:** guardar en el expediente exámenes de laboratorio, imágenes y otros documentos.

**Quién la usa normalmente:** los médicos. También recepción, si el administrador lo permite.

### Cómo subir un archivo

1. Pulse **Subir archivo**.
2. Elija el archivo: PDF, JPG o PNG, de hasta 10 MB.
3. Escriba una descripción, por ejemplo "Hemograma".
4. Si corresponde a una consulta, elija la atención.
5. Pulse **Subir**.

### Cómo ver, descargar o anular un archivo

- **Ver** abre el archivo en el navegador.
- **Descargar** lo guarda en su computadora. Cada descarga queda registrada.
- **Anular** lo marca como anulado, con un motivo. El archivo se conserva.

### Reglas importantes

- Compruebe que el archivo sea del paciente correcto antes de subirlo.
- También se pueden subir archivos al expediente de un paciente inactivo.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "El archivo debe ser PDF, JPG o PNG." | Conviértalo a uno de esos formatos. |
| "El archivo no puede estar vacío ni pesar más de 10 MB." | Escanéelo con menor calidad o divídalo. |

## Historial (CLI-05)

**Para qué sirve:** ver en una sola línea de tiempo lo que se ha hecho con el paciente, e imprimir su expediente.

**Quién la usa normalmente:** los médicos.

[Captura: línea de tiempo del historial]

### Cómo consultar el historial

1. Elija las fechas **Desde** y **Hasta**. Al abrir, se muestra el último año.
2. Pulse **Consultar**.

Verá atenciones, recetas, notas y constancias. Según sus permisos, también facturas, recibos e insumos usados.

### Cómo imprimir el expediente

1. Elija el rango de fechas y pulse **Consultar**.
2. Pulse **Imprimir expediente**.

### Cómo eliminar el historial clínico de un paciente

Es la única acción del sistema que borra información. Normalmente está reservada al administrador. Úsela solo con autorización.

1. Abra el expediente del paciente.
2. Pulse **Eliminar historial clínico**.
3. Escriba el motivo.
4. Escriba el nombre completo del paciente, tal como aparece en el expediente.
5. Confirme.

> **Atención:** esta acción **no se puede deshacer**. Borra antecedentes, atenciones, recetas, notas, constancias, incapacidades y archivos. Se conservan los datos generales, las citas, las facturas y los consumos. Si hay dudas, imprima antes el expediente.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "Indique un rango de fechas válido (desde no puede ser posterior a hasta)." | Corrija las fechas. |
| "Para confirmar, escriba el nombre completo del paciente tal como aparece en el expediente." | Copie el nombre igual que en el encabezado. |
