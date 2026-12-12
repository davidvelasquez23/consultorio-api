# 8. Egresos

Los egresos son todo lo que el consultorio gasta. Tienen cuatro orígenes:

| Origen | Cómo se crea |
|---|---|
| Manual | Usted lo registra en Gastos (EGR-01), o sale de la caja con una categoría de gasto. |
| Compra | Lo crea el sistema al registrar una compra (INV-02). |
| No cobrado | Lo crea el sistema al entregar un artículo sin cobrarlo en una factura o un recibo. |
| Consumo interno | Lo crea el sistema al registrar un consumo (EGR-02). |

## Gastos (EGR-01)

**Para qué sirve:** registrar gastos como alquiler, energía o limpieza, y consultar todos los egresos.

**Quién la usa normalmente:** el administrador.

[Captura: formulario de nuevo gasto]

### Cómo registrar un gasto

1. Pulse **Nuevo gasto**.
2. Elija la **Categoría**.
3. Escriba la **Fecha** y el **Monto**.
4. Escriba la **Descripción**.
5. Si tiene factura, elija el proveedor y escriba el número.
6. Adjunte el comprobante si lo tiene: PDF, JPG o PNG, de hasta 10 MB.
7. Pulse **Registrar gasto**.

### Cómo corregir un gasto

1. Abra el gasto y pulse **Editar**.
2. Cambie lo necesario y guarde.

La fecha y el monto solo se cambian en gastos del mes en curso. Si el mes ya está cerrado, solo se cambian la descripción y el comprobante.

### Cómo agregar o cambiar el comprobante

1. Abra el gasto.
2. Pulse **Agregar comprobante** o **Reemplazar comprobante** y elija el archivo.

El comprobante anterior se conserva.

### Cómo anular un gasto

1. Abra el gasto y pulse **Anular gasto**.
2. Escriba el motivo y confirme.

### Reglas importantes

- La fecha no puede ser futura ni de un mes cerrado.
- Para escribir un número de documento, primero elija el proveedor. Ese número no se puede repetir en otro gasto ni en una compra del mismo proveedor.
- Un gasto que salió de la caja se anula en Caja (FAC-05), anulando la salida.
- Los egresos de compras, artículos no cobrados y consumos se corrigen donde nacieron.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "Ya hay un gasto vigente de …" | Esa factura ya está registrada como gasto. Búsquela. |
| "Ya hay una compra vigente de …" | La factura se registró en Compras. No la registre otra vez. |
| "La fecha y el monto solo se editan en un gasto del mes en curso…" | Si el mes del gasto sigue abierto, anúlelo y regístrelo de nuevo. |
| "Este gasto es de la salida de caja N.º …: se anula anulando la salida en Caja." | Anule la salida en Caja, mientras siga abierta. |
| "Solo los gastos manuales se editan o se anulan en Gastos…" | Vaya a la compra, la factura o el consumo que lo creó. |

## Consumo interno (EGR-02)

**Para qué sirve:** registrar los insumos que el consultorio usa y no cobra, como guantes, gasas o jeringas.

**Quién la usa normalmente:** los médicos o el personal que asiste en la consulta.

[Captura: registro de insumos usados en una atención]

### Cómo registrar un consumo

1. Pulse **Nuevo consumo**.
2. Elija al paciente, si el consumo fue por una consulta. Es opcional.
3. Agregue los artículos y sus cantidades.
4. Escriba una observación si hace falta.
5. Pulse **Registrar consumo**.

Desde la atención es más rápido: pulse **Insumos usados** y el paciente ya viene puesto.

### Cómo anular un consumo

1. Abra el consumo y pulse **Anular**.
2. Escriba el motivo y confirme.

Los artículos vuelven al inventario y el egreso se anula.

### Cuándo usar consumo y cuándo "No cobrado"

| Caso | Qué usar |
|---|---|
| Insumos que se gastaron durante la consulta | Consumo interno |
| Un artículo que se regala junto con una venta | **No cobrado**, en la factura o el recibo |
| Un artículo que se regala sin vender nada más | Consumo interno |

### Reglas importantes

- La fecha siempre es la de hoy.
- Solo se registran artículos con existencia suficiente.
- Se admiten hasta 100 artículos por consumo.
- Un consumo no se edita. Si hay un error, anúlelo y regístrelo de nuevo.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "No hay existencia suficiente de …" | Revise la cantidad. Si el artículo sí está en el estante, falta registrar su entrada. |
| "El consumo debe tener al menos un artículo." | Agregue un artículo. |
| "El consumo ya está anulado." | No hay que hacer nada más. |
