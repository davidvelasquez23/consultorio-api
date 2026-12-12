# 6. Facturación y caja

## Facturación (FAC-01)

**Para qué sirve:** emitir facturas SAR y recibos internos.

**Quién la usa normalmente:** caja, o recepción si también cobra.

[Captura: pantalla de facturación con líneas y pagos]

### Antes de empezar

Mire los avisos de la parte superior. Le dicen si tiene la caja abierta y si la sucursal puede emitir facturas.

### Cómo emitir una factura o un recibo

1. Elija el tipo: **Factura SAR** o **Recibo interno**. Verá el próximo número.
2. Busque al paciente, si corresponde. Es opcional.
3. Escriba el **Nombre del cliente**. Es obligatorio. Si el cliente no da su nombre, escriba "Consumidor final".
4. Si pide la factura con RTN, escriba los 14 dígitos en **RTN del cliente**.
5. Elija el médico, si corresponde.
6. Busque cada servicio o artículo y pulse **Agregar**.
7. Revise las cantidades y los descuentos.
8. Registre los pagos (vea más abajo).
9. Pulse **Emitir factura** o **Emitir recibo**.
10. La hoja se abre en otra pestaña. Imprímala y entréguela.

Después puede usar **Imprimir original**, **Imprimir copia** o **Nuevo documento**.

> **Importante:** revise todo antes de emitir. Un documento emitido no se modifica: solo se anula.

### Cómo facturar una atención

1. En el expediente del paciente, pulse **Facturar** en la atención.
2. El paciente y el médico vienen puestos. Siga desde el paso 3 anterior.

Si no quiere que el documento quede unido a la consulta, pulse **No ligar a la atención**.

### Cómo registrar los pagos

1. Elija la **Forma de pago**.
2. Escriba el **Monto**, o pulse **Completar** para poner lo que falta.
3. Si paga de dos maneras, pulse **Agregar forma de pago**.

Los pagos deben sumar exactamente el total. Si el cliente paga con un billete mayor, escriba el total del documento, no el valor del billete. El cambio que entrega no se anota.

### Cómo hacer un descuento

Escriba el **monto** del descuento en la línea, en lempiras. Se resta antes del impuesto. El precio no se puede cambiar.

### Cómo entregar un artículo sin cobrarlo

1. Busque el artículo y pulse **No cobrado** (o marque la casilla en su línea).
2. Siga con la venta.

El artículo no suma al total, pero sí baja del inventario y se registra como gasto al costo. El documento debe tener al menos algo cobrado. Si no va a cobrar nada, use Consumo interno (EGR-02).

### Qué hacer si no hay existencia

Depende de lo que haya definido el administrador:

- **El sistema avisa y pregunta.** Si está seguro de que tiene el artículo, pulse **Emitir de todos modos**. Necesita un permiso especial. La existencia quedará en negativo hasta que se registre la compra o un ajuste.
- **El sistema no lo permite.** Quite el artículo o registre primero la entrada.

### Reglas importantes

- La numeración la pone el sistema. Usted no la escribe.
- Para emitir recibos internos se necesita un permiso aparte.
- Un documento admite hasta 100 líneas. La cantidad va de 1 a 9999.
- No se emite un documento con total 0.
- Cada forma de pago se usa una sola vez por documento.
- El documento queda en la sucursal en que está trabajando.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "No tiene una caja abierta: lo que emita queda sin caja." | Abra su caja antes de cobrar. Si sigue así, el cobro no saldrá en su cuadre. |
| "La caja es obligatoria: abra su caja en esta sucursal (Caja, FAC-05) para emitir." | Vaya a Caja y ábrala. |
| "Su caja está abierta en la sucursal…" | Cambie a esa sucursal, o cierre esa caja y abra una aquí. |
| "La sucursal no tiene un CAI activo: no se pueden emitir facturas SAR." | Avise al administrador. Mientras tanto, solo se pueden emitir recibos internos. |
| "El CAI venció el…" | Avise al administrador: debe registrar un CAI nuevo. |
| "El rango del CAI está agotado: registre un CAI nuevo para emitir facturas." | Avise al administrador. |
| "Los pagos (L…) deben sumar exactamente el total (L…)." | Corrija los montos o use **Completar**. |
| "El total debe ser mayor que 0." | Agregue algo cobrado, o use Consumo interno. |
| "No hay existencia suficiente: … ¿Emitir de todos modos?" | Compruebe el artículo en el estante antes de confirmar. |
| "No tiene permiso para emitir sin existencia." | Pida ayuda a quien tenga ese permiso. |
| "El RTN del cliente debe tener 14 dígitos, sin guiones." | Revise el RTN con el cliente. |

## Consulta y reimpresión (FAC-03)

**Para qué sirve:** buscar documentos emitidos, ver su detalle y reimprimirlos.

**Quién la usa normalmente:** caja y administración.

### Cómo buscar un documento

1. Escriba el número, o elija las fechas, el cliente, el tipo o el estado. Al abrir se muestra el mes en curso.
2. Pulse **Buscar**.
3. Pulse **Ver** en el documento.

### Cómo reimprimir

1. Abra el detalle.
2. Pulse **Copia matricial** (para la impresora de matriz de puntos) o **Copia carta** (para una impresora común).

### Reglas importantes

- Desde aquí siempre sale como **COPIA**, y queda registrado quién la imprimió.
- Solo aparecen los documentos de la sucursal en que está. Si no encuentra uno, revise la sucursal y las fechas.

## Anulación (FAC-04)

**Para qué sirve:** dejar sin efecto una factura o un recibo emitido por error.

**Quién la usa normalmente:** el administrador o la persona autorizada.

[Captura: detalle del documento con los avisos antes de anular]

### Cómo anular un documento

1. Escriba el **Número del documento** y pulse **Buscar**. Si aparecen varios, pulse **Elegir** en el correcto.
2. Revise el cliente, la fecha, el total y los avisos.
3. Pulse **Anular factura** o **Anular recibo**.
4. Escriba el **Motivo** y confirme con **Anular**.

### Qué pasa al anular

- El documento queda marcado como anulado. Su número no se vuelve a usar.
- Los artículos vuelven al inventario.
- Se anula también el gasto de los artículos no cobrados.
- Con el efectivo cobrado pasa lo siguiente:

| Situación | Qué hace el sistema |
|---|---|
| La caja donde se cobró sigue abierta | Baja el efectivo esperado de esa caja. |
| Esa caja ya se cerró, o el documento se emitió sin caja | Registra una salida por devolución en la caja abierta de quien anula. |
| Igual que el anterior, pero quien anula no tiene caja abierta | La devolución no queda en ninguna caja. Si la caja es obligatoria, el sistema no permite anular. |

> **Consejo:** tenga su caja abierta antes de anular un documento pagado en efectivo. Así la devolución queda registrada.

### Reglas importantes

- Una **factura SAR** solo se anula en el mes en que se emitió.
- Un **recibo interno** se puede anular después, siempre que su mes no esté cerrado.
- Solo se anula desde la sucursal que emitió el documento.
- Una anulación **no se puede deshacer**.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "…una factura SAR solo se anula en su mes de emisión." | Consulte con el contador. El sistema no emite notas de crédito. |
| "El mes … está cerrado: no se registran, editan ni anulan operaciones con fecha en ese mes." | Hable con el administrador: él decide si el mes se reabre. |
| "El documento ya está anulado." | No hay que hacer nada más. |
| "El documento no existe en esta sucursal." | Revise el número y la sucursal. |

## Caja (FAC-05)

**Para qué sirve:** controlar el dinero que recibe y entrega cada persona que cobra.

**Quién la usa normalmente:** caja. El administrador revisa las cajas de todos.

[Captura: caja abierta con el efectivo esperado]

### Cómo abrir la caja

1. Escriba el **Fondo de apertura**: el efectivo con que empieza. Puede ser 0.
2. Pulse **Abrir caja**.

### Cómo registrar una salida de efectivo

1. Pulse **Registrar salida**.
2. Escriba el **Monto** y el **Concepto**.
3. Si es un gasto del consultorio, elija la **Categoría del gasto**. El gasto se crea solo en Gastos (EGR-01). Si tiene factura, agregue el proveedor y el número. El comprobante se adjunta después, en Gastos.
4. Guarde.

Si el dinero sale por otra razón, por ejemplo un depósito al banco, deje la categoría vacía.

> **Importante:** un gasto registrado desde la caja no se registra otra vez en Gastos. Quedaría duplicado.

### Cómo anular una salida

1. En la lista de salidas, pulse **Anular**.
2. Escriba el motivo y confirme.

Solo se puede mientras la caja esté abierta. Si la salida creó un gasto, también se anula.

### Cómo hacer un corte parcial

Pulse **Corte parcial**. Imprime una hoja con lo que lleva la caja hasta el momento. No la cierra y no sustituye el cuadre.

### Cómo cerrar la caja

1. Cuente el efectivo, incluido el fondo de apertura.
2. Sume los comprobantes de las otras formas de pago.
3. Pulse **Cerrar caja**.
4. Escriba lo **Contado** en cada forma de pago.
5. Si hay diferencia, explique la razón en **Observación**. Es obligatorio.
6. Confirme el cierre.
7. Pulse **Imprimir cuadre**. Firman quien entrega y quien recibe.

### Cómo calcula el sistema el efectivo esperado

**Efectivo esperado = fondo de apertura + cobrado en efectivo − salidas**

### Cómo consultar cajas anteriores

1. En el historial, elija las fechas y el estado.
2. Pulse **Buscar** y abra la caja.

Cada persona ve sus propias cajas. El administrador ve todas las de la sucursal.

### Reglas importantes

- Cada persona tiene una sola caja abierta a la vez, aunque trabaje en varias sucursales.
- Una salida no puede ser mayor que el efectivo esperado en la caja.
- La caja la cierra su dueño o el administrador.
- Una caja cerrada no cambia. Lo que se anule después no modifica su cuadre.
- La salida por devolución de un documento anulado no se puede anular.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "Ya tiene una caja abierta en la sucursal…: ciérrela antes de abrir otra." | Cambie a esa sucursal y cierre la caja. |
| "La salida deja el efectivo esperado en negativo: en la caja hay L…" | Revise el monto. No puede sacar más de lo que hay. |
| "Lo contado no coincide con lo esperado: escriba una observación que explique la diferencia." | Cuente de nuevo. Si la diferencia es real, explíquela. |
| "Indique lo contado en…" | Escriba el monto de esa forma de pago. Si no hay nada, escriba 0. |
| "La caja ya está cerrada: sus salidas no se anulan." | Avise al administrador. |
| "Solo el dueño de la caja o el administrador la cierran." | Pida a quien la abrió que la cierre. |
