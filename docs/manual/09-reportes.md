# 9. Reportes

**Quién los usa normalmente:** el administrador y quien lleva la contabilidad.

## Cómo usar cualquier reporte

1. Elija el reporte en el menú.
2. Ajuste los filtros: fechas, sucursal, forma de agrupar.
3. Pulse **Consultar**.
4. Pulse **Imprimir** si necesita la hoja. Desde la ventana de impresión del navegador también puede guardarla como PDF.

[Captura: reporte de ingresos con sus filtros]

### El filtro Sucursal

Aparece solo si trabaja con varias sucursales. Puede ver la sucursal en que está u otra de las suyas. **Todas las sucursales** está disponible para el administrador y para quien las tiene todas asignadas.

### Mensajes comunes en los reportes

| Mensaje | Qué hacer |
|---|---|
| "Indique un rango de fechas válido (desde no puede ser posterior a hasta)." | Corrija las fechas. |
| "Indique un rango de meses válido, de hasta 60 meses." | Elija un período de 5 años o menos. |
| "Solo quien tiene todas las sucursales puede ver los reportes de todas." | Elija una sucursal. |

## Qué reporte necesito

| Quiero saber… | Reporte |
|---|---|
| Cuánto se facturó | Ingresos (REP-01) |
| En qué se gastó | Egresos (REP-02) |
| Cuánto quedó | Utilidad (REP-03) |
| Qué entregar al contador | Reporte para el contador (REP-04) |
| Qué recibos internos se emitieron | Recibos internos (REP-05) |
| Cuánto se le ha facturado a un paciente | Historial financiero (REP-06) |
| Cuánto vale lo que hay en inventario | Existencias valorizadas (REP-07) |
| Qué entró y salió del inventario | Movimientos de inventario (REP-08) |
| Cuánto cuestan los insumos usados en consulta | Consumo interno (REP-09) |
| Qué se vende más | Artículos más vendidos (REP-10) |

## Ingresos (REP-01)

**Para qué sirve:** ver lo facturado en un período.

**Cómo usarlo:** elija las fechas, el tipo de documento y la forma de agrupar: por día, tipo, forma de pago, médico, o servicio o artículo.

**Cómo leerlo:** los montos no incluyen el impuesto ni los documentos anulados. Al agrupar por forma de pago se muestra lo cobrado, con el impuesto incluido. Por eso ese total puede ser mayor.

## Egresos (REP-02)

**Para qué sirve:** ver en qué se gastó.

**Cómo usarlo:** elija las fechas y, si quiere, el origen, la categoría o el proveedor. Agrupe por fecha, categoría, proveedor u origen.

**Cómo leerlo:** el detalle muestra hasta 200 renglones en pantalla y hasta 5,000 en la hoja impresa. Si hay más, elija un período menor.

## Utilidad (REP-03)

**Para qué sirve:** comparar lo que entra con lo que sale, mes por mes. Es un flujo de efectivo.

**Cómo usarlo:** elija el mes inicial y el final, hasta 60 meses.

**Cómo leerlo:** utilidad = ingresos sin impuesto − gastos manuales − compras. El consumo interno y los artículos no cobrados se muestran solo como información. No se restan, porque ya se contaron al comprarlos.

> **Importante:** si un mes ya está cerrado, la cifra oficial es la que quedó guardada al cerrarlo. Véala en Cierre de mes (CFG-05).

## Reporte para el contador (REP-04)

**Para qué sirve:** entregar al contador el detalle de las facturas SAR del mes.

**Cómo usarlo:**

1. Elija el mes y el año y pulse **Consultar**.
2. Revise si el reporte señala números faltantes.
3. Pulse **Excel** para descargar el archivo, o **Imprimir**.

**Cómo leerlo:** las facturas se presentan por CAI. Las anuladas aparecen con montos en cero, para que la numeración esté completa.

## Recibos internos (REP-05)

**Para qué sirve:** revisar los recibos internos del mes y su numeración.

**Cómo usarlo:** elija el mes y el año y pulse **Consultar**.

**Cómo leerlo:** si falta un número, el reporte lo señala. También indica si la falta coincide con un cambio de numeración hecho en Tipos de documento (CFG-03).

## Historial financiero (REP-06)

**Para qué sirve:** ver las facturas, los recibos, los pagos y los insumos de un paciente.

**Cómo usarlo:** busque al paciente, elija las fechas y pulse **Consultar**. Al abrir se muestra desde el 1 de enero.

**Cómo leerlo:** también encuentra pacientes inactivos. Cada impresión queda registrada.

## Existencias valorizadas (REP-07)

**Para qué sirve:** saber cuánto vale el inventario de hoy.

**Cómo usarlo:** filtre por categoría o artículo, si lo necesita, y pulse **Consultar**.

**Cómo leerlo:** el valor es la existencia multiplicada por el costo promedio. Las existencias negativas se muestran aparte y sin valor. Conviene corregirlas.

## Movimientos de inventario (REP-08)

**Para qué sirve:** ver las entradas y salidas de un período.

**Cómo usarlo:** elija las fechas y, si quiere, el tipo de movimiento o el artículo.

**Cómo leerlo:** primero aparece un resumen por tipo y después el detalle. Para seguir un solo artículo paso a paso, use el Kárdex (INV-04).

## Consumo interno (REP-09)

**Para qué sirve:** conocer el costo de los insumos que se usaron sin cobrar.

**Cómo usarlo:** elija las fechas y agrupe por artículo o por paciente.

**Cómo leerlo:** incluye solo lo registrado en Consumo interno (EGR-02). Los artículos no cobrados de las facturas no están aquí.

## Artículos más vendidos (REP-10)

**Para qué sirve:** ver los artículos que más se venden y los que más se consumen sin cobrar.

**Cómo usarlo:** elija las fechas y cuántos artículos quiere ver: los 10, 20 o 50 primeros.

**Cómo leerlo:** la lista de consumidos suma el consumo interno y los artículos no cobrados.
