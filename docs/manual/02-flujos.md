<!-- parte: Parte II. El trabajo diario -->
# 2. Flujos del día a día

Este capítulo muestra los trabajos completos, de principio a fin. El detalle de cada pantalla está en los capítulos siguientes.

## Empezar el día

1. Entre al sistema y revise la sucursal en la barra superior.
2. Quien cobra abre su caja en Caja (FAC-05) con el fondo del día.
3. Recepción revisa las citas del día en Agenda (PAC-02).
4. Revise los avisos de la página de inicio: facturas autorizadas por terminarse o vencer, y artículos bajo el mínimo.

## Paciente con cita: de la agenda a la factura

Es el recorrido más común del consultorio. Cada paso lo hace la persona que corresponde.

1. **Recepción agenda la cita.** En Agenda (PAC-02), pulse un espacio libre, busque al paciente y pulse **Agendar**. Si es nuevo, regístrelo ahí mismo con **Nuevo paciente**.
2. **El médico atiende.** El día de la cita, pulse la cita y luego **Atender**. Se abre la atención con el paciente ya elegido.
3. **El médico guarda la atención.** Escribe el motivo, los signos vitales, el diagnóstico y el tratamiento, y pulsa **Guardar atención**. La cita queda como atendida sin hacer nada más.
4. **El médico hace la receta.** Desde la atención, pulse **Nueva receta**, agregue los medicamentos, guarde e imprima.
5. **Caja factura.** En el expediente del paciente, pestaña Atenciones, pulse **Facturar** en la fila de la atención. El paciente y el médico ya vienen puestos.
6. **Caja cobra.** Agregue los servicios y artículos, registre los pagos y pulse **Emitir factura** (o **Emitir recibo**). Imprima la hoja y entréguela.

[Captura: cita del día con el botón Atender]

> **Consejo:** si quien cobra no tiene acceso al expediente, puede facturar directamente en Facturación (FAC-01), buscando al paciente por su nombre. La factura no quedará ligada a la atención, pero es igual de válida en el sistema.

## Paciente sin cita

No hace falta crear una cita para atender.

1. Busque al paciente en Pacientes (PAC-01). Si no existe, regístrelo.
2. Pulse **Expediente** en su fila.
3. En la pestaña Atenciones, pulse **Nueva atención**.
4. Siga desde el paso 3 del flujo anterior.

## Dar una constancia o una incapacidad

1. Abra el expediente del paciente, pestaña Atenciones.
2. Pulse **Ver** en la atención que corresponde.
3. Pulse **Constancia** o **Incapacidad**.
4. Complete los datos y pulse **Emitir constancia** o **Emitir incapacidad**.
5. Imprima la hoja y entréguela firmada y sellada.

La constancia la puede emitir cualquier médico con usuario propio. La incapacidad, solo el médico que hizo la atención y dentro de los 7 días siguientes.

## La caja, de la apertura al cierre

1. **Abrir.** En Caja (FAC-05), escriba el **Fondo de apertura** (el efectivo con que empieza) y pulse **Abrir caja**.
2. **Cobrar.** Emita facturas y recibos durante el día. Lo cobrado se suma solo a su caja.
3. **Registrar salidas.** Si saca efectivo, por ejemplo para comprar agua, use **Registrar salida** en ese momento.
4. **Revisar a medio día (opcional).** Con **Corte parcial** imprime cómo va la caja, sin cerrarla.
5. **Contar.** Al terminar, cuente el efectivo y sume los comprobantes de tarjeta y transferencia.
6. **Cerrar.** Pulse **Cerrar caja** y escriba lo contado en cada forma de pago. Si hay diferencia, explique la razón en **Observación**.
7. **Entregar.** Pulse **Imprimir cuadre**. Firman quien entrega y quien recibe.

> **Importante:** una caja cerrada no se puede corregir. Cuente dos veces antes de cerrar.

## Registrar una compra

1. Tenga a mano la factura del proveedor.
2. Si el proveedor no existe, créelo en Proveedores (MNT-08). Si un artículo es nuevo, créelo en Artículos (MNT-03).
3. En Compras (INV-02), pulse **Nueva compra**.
4. Elija el proveedor, escriba el número y la fecha de su factura.
5. Agregue cada artículo con la cantidad recibida y el total pagado, con el impuesto incluido.
6. Compare el total de la pantalla con el de la factura y pulse **Registrar compra**.

La compra suma la existencia y queda registrada como egreso. **No** la registre otra vez en Gastos.

## Cargar el inventario inicial

Se hace una sola vez por artículo en cada sucursal, al empezar a usar el sistema.

1. Cuente físicamente los artículos.
2. Cree cada artículo en Artículos (MNT-03) y escriba su **Costo promedio**. Hágalo antes de cargar la existencia: después del primer movimiento ya no se puede cambiar.
3. En Ajustes (INV-03), pulse **Nuevo ajuste** y elija el motivo **Inventario inicial**.
4. Agregue los artículos con la cantidad contada y pulse **Registrar ajuste**.
5. Imprima el ajuste y guárdelo firmado.

## Anular una factura o un recibo

1. Busque el documento en Anulación (FAC-04) por su número.
2. Confirme en pantalla que es el correcto: cliente, fecha y total.
3. Lea los avisos sobre el efectivo y el inventario.
4. Pulse **Anular factura** o **Anular recibo**, escriba el motivo y confirme.
5. Si el cliente recibe su dinero, entrégueselo. Vea en el capítulo 6 cómo lo registra el sistema.
6. Si hace falta, emita el documento correcto.

Una factura SAR solo se puede anular en el mes en que se emitió. Si ya pasó el mes, consulte con el contador.

## Corregir un error: qué se hace en cada caso

| Se equivocó en… | Qué hacer |
|---|---|
| Una factura o un recibo | Anúlelo y emita otro. |
| Una receta | Anúlela y haga otra. |
| Una constancia o una incapacidad | Anúlela y emita otra. |
| Una atención de hoy | Edítela. |
| Una atención de otro día | Agregue una nota aclaratoria. |
| Una cita | Reprográmela o cancélela. |
| Una compra | Anúlela y regístrela de nuevo. |
| Un ajuste de inventario | Registre otro ajuste que lo corrija. |
| Un consumo interno | Anúlelo y regístrelo de nuevo. |
| Un gasto del mes en curso | Edítelo o anúlelo. |
| Una salida de caja | Anúlela antes de cerrar la caja. |
| Un cuadre de caja ya cerrado | No se cambia. Avise al administrador. |

## Cerrar el mes

Lo hace el administrador cuando el mes ya terminó y todo está registrado.

1. Confirme que todas las cajas del mes estén cerradas y las compras y los gastos, registrados.
2. Revise los reportes del mes: ingresos, egresos, utilidad y el del contador.
3. En Cierre de mes (CFG-05), revise la vista previa y los avisos.
4. Pulse **Cerrar** con el mes indicado y confirme con **Cerrar mes**.

Después del cierre nadie puede registrar, cambiar ni anular operaciones con fecha de ese mes. Las atenciones, recetas y demás datos clínicos no se bloquean.

### Reabrir un mes

Solo se reabre el último mes cerrado, y solo con autorización.

1. En Cierre de mes (CFG-05), pulse **Reabrir**.
2. Escriba el motivo y confirme con **Reabrir mes**.
3. Haga la corrección.
4. Cierre el mes otra vez. El sistema conserva los dos cierres en el historial.
