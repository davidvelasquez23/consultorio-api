# 4. Pacientes y agenda

## Pacientes (PAC-01)

**Para qué sirve:** registrar a los pacientes y mantener al día sus datos generales.

**Quién la usa normalmente:** recepción. También los médicos, para consultar.

[Captura: lista de pacientes con el buscador]

### Cómo buscar un paciente

1. Escriba parte del nombre, la identidad, el pasaporte o el teléfono.
2. Elija el **Estado** si busca a un paciente inactivo.
3. Pulse **Buscar**.

### Cómo registrar un paciente

1. Búsquelo primero, para no registrarlo dos veces.
2. Pulse **Nuevo paciente**.
3. Llene los datos obligatorios: **Nombres**, **Apellidos**, **Fecha de nacimiento** y **Sexo**.
4. Agregue los demás datos que tenga: identidad o pasaporte, teléfono, correo, dirección, tipo de sangre, contacto de emergencia y RTN.
5. Pulse **Guardar**.

Si ya existe un paciente con los mismos nombres, apellidos y fecha de nacimiento, el sistema le avisa. Pulse **Revisar** para comprobar si es la misma persona. Use **Guardar de todos modos** solo si está seguro de que es otra.

### Cómo corregir los datos de un paciente

1. Pulse **Editar** en su fila.
2. Cambie lo necesario y guarde.

### Cómo abrir su expediente

Pulse **Expediente** en la fila del paciente. Se abre el expediente clínico (capítulo 5).

### Cómo desactivar o reactivar un paciente

Desactive a un paciente cuando ya no se atiende en el consultorio.

1. Pulse **Desactivar** en su fila.
2. Escriba el motivo y confirme.

Para que vuelva a atenderse, búsquelo con el estado **Inactivos**, pulse **Reactivar** y escriba el motivo.

### Reglas importantes

- La identidad lleva 13 dígitos, por ejemplo 0000-0000-00000. El pasaporte lleva solo letras y números, hasta 20.
- No puede haber dos pacientes con la misma identidad o el mismo pasaporte.
- La identificación es opcional: un niño sin documento se puede registrar.
- El RTN es solo para facturar y lleva 14 dígitos. Puede ser el de un familiar.
- No se desactiva a un paciente con citas programadas a futuro.

Esto es lo que se puede hacer con un paciente **inactivo**:

| Se puede | No se puede |
|---|---|
| Ver e imprimir su expediente | Agendarle citas |
| Corregir sus datos generales | Registrarle atenciones, recetas o incapacidades |
| Ver, reimprimir y anular sus recetas | Agregarle antecedentes |
| Editar los antecedentes que ya tiene | Facturarle |
| Agregar notas aclaratorias y emitir constancias | Registrarle consumos de insumos |

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "La identidad debe tener 13 dígitos…" | Revise el número en el documento del paciente. |
| "El RTN debe tener 14 dígitos, sin guiones." | Escriba solo los números. |
| Aviso de que ya existe un paciente con esa identidad o pasaporte | Búsquelo por ese número: ya está registrado. |
| "El paciente tiene … citas programadas a futuro: cancélelas o atiéndalas antes de desactivarlo." | Cancele esas citas en la agenda y vuelva a intentarlo. |
| "El paciente está inactivo: reactívelo en Pacientes…" | Si va a atenderse de nuevo, reactívelo primero. |

## Agenda (PAC-02)

**Para qué sirve:** programar y dar seguimiento a las citas.

**Quién la usa normalmente:** recepción, para agendar; los médicos, para ver su día y atender.

[Captura: agenda en vista Día, con una columna por médico]

### Cómo ver las citas

1. En **Vista**, elija **Día** para ver una columna por médico, o **Semana** para ver la semana de un solo médico.
2. Elija el **Médico** y la **Fecha**.
3. Use los botones para ir al período anterior o siguiente. **Hoy** lo regresa a la fecha actual.

Debajo está la lista de citas del período. Pulse **Ver** para abrir una.

### Cómo agendar una cita

1. Pulse un espacio libre de la agenda, o el botón **Nueva cita**.
2. Busque al paciente. Si es nuevo, pulse **Nuevo paciente** y regístrelo ahí mismo.
3. Revise el médico, la fecha, la hora y la duración.
4. Escriba el motivo, si lo desea.
5. Pulse **Agendar**.

### Cómo reprogramar una cita

1. Pulse la cita y luego **Reprogramar**.
2. Cambie la fecha, la hora, el médico o la duración.
3. Pulse **Guardar cambios**.

El paciente no se cambia. Si la cita es para otra persona, cancélela y cree una nueva.

### Cómo cancelar una cita

1. Pulse la cita y luego **Cancelar cita**.
2. Escriba el motivo.
3. Pulse **Cancelar la cita**.

El horario queda libre de inmediato.

### Cómo atender desde la cita

1. Pulse la cita y luego **Atender**. El botón aparece en las citas de hoy o de días anteriores.
2. Llene y guarde la atención. La cita queda como atendida.

Use **Marcar atendida** solo si el paciente llegó y no se va a registrar una atención en el sistema.

### Reglas importantes

- Una cita está **Programada**, **Atendida** o **Cancelada**. Una cita atendida o cancelada ya no cambia.
- Un médico no puede tener dos citas a la misma hora. Un paciente tampoco, aunque sea con otro médico o en otra sucursal.
- No se agendan citas en una fecha u hora que ya pasó.
- La duración va de 5 a 240 minutos.
- Los días y el horario de atención los define el administrador en Parámetros generales (CFG-04).

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "El médico ya tiene una cita de … a … ese día." | Elija otra hora u otro médico. |
| "El paciente ya tiene una cita de … a … ese día con…" | Confirme con el paciente cuál de las dos citas necesita. |
| "…(se acaba de agendar). Recargue la agenda." | Otra persona tomó ese espacio en el mismo momento. Recargue y elija otro. |
| "No se atiende los…" | Ese día no está entre los días de atención. Elija otro. |
| "Terminaría después de las…" | La cita se sale del horario. Elija una hora más temprana o una duración menor. |
| "Esa fecha y hora ya pasaron." | Elija una hora futura. |
| "No hay médicos activos. Agréguelos en Mantenimientos → Médicos." | Pida al administrador que registre a los médicos. |
