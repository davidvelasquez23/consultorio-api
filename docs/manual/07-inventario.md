# 7. Inventario

## Cómo funciona el inventario

- Cada sucursal tiene su propia **existencia**.
- El **costo promedio** de un artículo es uno solo para todo el consultorio. Se recalcula con cada compra.
- La existencia nunca se escribe a mano. Cambia con los movimientos:

| Sube con | Baja con |
|---|---|
| Compras | Ventas (facturas y recibos) |
| Ajustes de entrada | Artículos no cobrados |
| Anulación de una venta | Consumo interno |
| Anulación de un consumo | Ajustes de salida |
| | Anulación de una compra |

## Existencias (INV-01)

**Para qué sirve:** ver cuánto hay de cada artículo en la sucursal.

**Quién la usa normalmente:** quien maneja el inventario. También caja y los médicos, para consultar.

[Captura: lista de existencias con artículos bajo mínimo]

### Cómo consultar

1. Escriba el artículo, o elija la categoría o el estado.
2. Pulse **Buscar**.

Cada artículo aparece como **Normal**, **Bajo mínimo** o **Agotado**. El botón **Kárdex** muestra sus movimientos.

### Reglas importantes

- Una existencia negativa indica que se facturó sin tener registrada la entrada. Registre la compra pendiente o un ajuste.

## Compras (INV-02)

**Para qué sirve:** registrar lo que se compra a los proveedores.

**Quién la usa normalmente:** el administrador o quien maneja el inventario.

[Captura: nueva compra con varios artículos]

### Cómo registrar una compra

1. Pulse **Nueva compra**.
2. Elija el **Proveedor**.
3. Escriba el número y la fecha que trae la factura.
4. Busque y agregue cada artículo.
5. Escriba la **Cantidad** y el **Total pagado** de esa línea, con el impuesto incluido. El costo por unidad se calcula solo.
6. Compare el total con el de la factura y pulse **Registrar compra**.

Para muestras médicas gratis, escriba 0 en el total pagado.

### Cómo anular una compra

1. Busque la compra y abra su detalle.
2. Pulse **Anular compra**.
3. Escriba el motivo y confirme.

### Reglas importantes

- Una compra no se edita. Si hay un error, anúlela y regístrela de nuevo.
- La fecha no puede ser futura ni de un mes cerrado.
- El mismo número de factura de un proveedor no se registra dos veces.
- Cada artículo va una sola vez por compra. Se admiten hasta 500.
- La compra crea su egreso. No la registre también en Gastos.
- Solo se anula desde la sucursal que la registró, si su mes está abierto y si todavía hay existencia suficiente. Al anular, el costo promedio no cambia.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "Ya hay una compra vigente de … con la factura…" | Esa factura ya está registrada. Búsquela antes de seguir. |
| "No hay existencia suficiente de …: hay … y se necesitan …" | Parte de lo comprado ya se usó, así que la compra no se puede anular. Si hay que corregir la existencia, registre un ajuste. |
| "La fecha de la factura no puede ser futura." | Revise la fecha en la factura. |
| "El mes … está cerrado…" | Hable con el administrador. |
| El artículo no aparece al buscarlo | Puede estar inactivo o no controlar inventario. Revíselo en Artículos (MNT-03). |

## Ajustes (INV-03)

**Para qué sirve:** corregir la existencia cuando no coincide con lo contado, dar de baja producto vencido o cargar el inventario inicial.

**Quién la usa normalmente:** el administrador o quien maneja el inventario.

[Captura: nuevo ajuste con la columna Queda]

### Cómo registrar un ajuste

1. Pulse **Nuevo ajuste**.
2. Elija el **Motivo**.
3. Escriba una **Observación** que explique la razón.
4. Agregue los artículos.
5. Escriba la cantidad: positiva para sumar, con el signo menos (−) para restar. La columna **Queda** muestra el resultado.
6. Pulse **Registrar ajuste**.
7. Imprima la hoja para su archivo.

### Qué motivo elegir

| Motivo | Cuándo se usa |
|---|---|
| Inventario inicial | Al cargar un artículo por primera vez en la sucursal. |
| Conteo físico | Cuando lo contado no coincide con el sistema. |
| Merma o vencimiento | Para dar de baja lo dañado, perdido o vencido. |
| Movimiento entre sucursales | Para pasar artículos de una sucursal a otra. |
| Otro | Cualquier otro caso. Explíquelo en la observación. |

### Cómo pasar artículos de una sucursal a otra

1. En la sucursal que entrega, registre un ajuste de salida (−) con el motivo **Movimiento entre sucursales**.
2. Cambie de sucursal en la barra superior.
3. En la sucursal que recibe, registre un ajuste de entrada por la misma cantidad y con el mismo motivo.

### Reglas importantes

- Un ajuste no se edita ni se anula. Se corrige con otro ajuste.
- La fecha siempre es la de hoy.
- Un ajuste no puede dejar la existencia en negativo.
- El **Inventario inicial** solo suma, y solo sirve para artículos sin movimientos en la sucursal.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "…ya tiene movimientos en esta sucursal; el inventario inicial es solo para artículos sin movimientos." | Use el motivo **Conteo físico**. |
| "No hay existencia suficiente de …" | Está restando más de lo que hay. Corrija la cantidad. |
| "Elija el motivo del ajuste." | Seleccione un motivo de la lista. |

## Kárdex (INV-04)

**Para qué sirve:** ver todos los movimientos de un artículo, uno por uno, con su saldo. Es la pantalla para investigar una diferencia.

**Quién la usa normalmente:** el administrador o quien maneja el inventario.

[Captura: kárdex de un artículo]

### Cómo consultarlo

1. Busque el artículo.
2. Elija las fechas. Al abrir se muestra el mes en curso.
3. Pulse **Consultar**.
4. Pulse **Imprimir** si necesita la hoja.

### Reglas importantes

- El kárdex es solo de consulta y muestra la sucursal en que está.
- Los movimientos pueden ser Compra, Anulación de compra, Venta, Consumo, Ajuste o Devolución por anulación.

## Alertas (INV-05)

**Para qué sirve:** ver solo los artículos agotados o por debajo de su existencia mínima. Úsela para preparar las compras.

**Quién la usa normalmente:** quien hace las compras.

### Cómo usarla

1. Filtre por categoría si lo necesita y pulse **Buscar**.
2. Prepare el pedido con la lista.

### Reglas importantes

- La existencia mínima de cada artículo se define en Artículos (MNT-03).
