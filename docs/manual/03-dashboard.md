<!-- parte: Parte III. Las pantallas del sistema -->
# 3. Dashboard

## Dashboard (DSH-01)

**Para qué sirve:** muestra de un vistazo cómo va el consultorio: los números del día, la semana y el mes, tres gráficas y los avisos de hoy. Lo mismo aparece en la página de inicio.

**Quién la usa normalmente:** todos. Cada quien ve solo lo que le permite su puesto.

[Captura: dashboard con los indicadores y las gráficas]

### Los indicadores

Arriba hay cuatro tarjetas. Cada una trae tres cifras: **Hoy**, **Esta semana** (desde el lunes) y **Este mes**.

| Indicador | Qué le dice |
|---|---|
| Pacientes atendidos | Cuántas personas distintas se atendieron. Quien vino dos veces en la semana cuenta una sola vez. |
| Ingresos | Lo facturado, sin el impuesto y sin los documentos anulados, y cuántos documentos fueron. |
| Gastos | Los gastos que usted registra más las compras. |
| Utilidad | Los ingresos menos los gastos. |

### Cómo leer la flecha y el porcentaje

Junto a cada cifra se ve cuánto subió o bajó. Se compara siempre **el mismo tramo** del período anterior:

- **Hoy** se compara con ayer **hasta la misma hora**. Si son las 10:00, se compara con lo de ayer hasta las 10:00.
- **Esta semana** se compara con los mismos días de la semana pasada.
- **Este mes** se compara con los mismos días del mes pasado. Por ejemplo, del 1 al 12 de diciembre contra el 1 al 12 de noviembre.

El color verde indica un cambio favorable y el rojo uno desfavorable. En los gastos es al revés que en lo demás: si suben, sale en rojo.

Deje el mouse sobre el porcentaje para ver la cifra anterior y sus fechas.

> **Los gastos de hoy** se comparan con **todo** el día de ayer, porque los gastos no guardan la hora. Por eso, la utilidad de hoy puede verse distinta al final del día. La tarjeta lo recuerda con una nota.

### Las gráficas

| Gráfica | Qué muestra |
|---|---|
| Pacientes | Las barras son las atenciones. La línea son los pacientes nuevos registrados. |
| Ingresos | Los ingresos sin impuesto ni documentos anulados. |
| Ingresos contra gastos | Dos barras, una de ingresos y otra de gastos y compras, y una línea con la utilidad. Si la línea baja de cero, se gastó más de lo que entró. |

**Para cambiar el período:**

1. Busque los botones **Día**, **Semana** y **Mes** en la esquina de la gráfica.
2. Pulse el que necesite. Verá los últimos 30 días, las últimas 12 semanas o los últimos 12 meses.
3. Pase el mouse sobre la gráfica para ver las cifras exactas de ese período.

El último punto es el período actual, que todavía no termina: es normal que se vea más bajo.

### Cómo ver otra sucursal

Si el consultorio tiene varias sucursales y usted trabaja en más de una, arriba aparece el selector **Sucursal**. Cambia los indicadores y las gráficas. **Todas las sucursales** solo aparece si usted las tiene todas.

### Qué muestra cada bloque

Debajo de las gráficas:

| Bloque | Qué le dice | Botón |
|---|---|---|
| CAI de facturas | Si puede emitir facturas SAR: próximo número, números que quedan y días para el vencimiento. | **Ver CAI** o **Ir a facturación** |
| Citas de hoy | Cuántas citas hay programadas, atendidas y canceladas. | **Ir a la agenda** |
| Existencias bajo mínimo | Los artículos agotados o por debajo del mínimo. | **Ver alertas** |

### Cómo ver solo sus citas

Si usted es médico y su usuario está ligado a su nombre, la casilla **Solo mis citas** viene marcada. Desmárquela para ver las de todos los médicos.

### Reglas importantes

- Al entrar, todo es de la sucursal activa. El selector **Sucursal** cambia los indicadores y las gráficas; los bloques de abajo siguen con la sucursal activa, que se cambia en la barra superior.
- Los **pacientes nuevos** son los de todo el consultorio, aunque elija una sucursal: un paciente no pertenece a ninguna.
- Las cifras son las mismas de los reportes de Ingresos (REP-01) y Utilidad (REP-03).
- Un artículo que nunca ha tenido movimientos en la sucursal no aparece como agotado.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "Su rol no tiene permiso para ninguno de los bloques del dashboard." | Pida al administrador los permisos que necesita para su trabajo. |
| "Sin comparación" | El período anterior estuvo en cero, así que no hay porcentaje que calcular. No es un error. |
| "Sin datos en este período." | No hay nada registrado en ese rango. Pruebe con **Semana** o **Mes**. |
| Aviso de CAI por vencer o por agotarse | Avise al administrador para que gestione un CAI nuevo a tiempo. Sin CAI vigente no se emiten facturas SAR. |
