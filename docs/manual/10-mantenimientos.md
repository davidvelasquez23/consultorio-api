# 10. Mantenimientos

Aquí están las listas que usa el resto del sistema: médicos, servicios, artículos, proveedores y otras.

**Quién las usa normalmente:** el administrador.

## Lo que es igual en todas las listas

La excepción es Impuestos (MNT-05), donde no se agregan ni se desactivan registros.

[Captura: lista de artículos con los botones Editar y Desactivar]

### Cómo agregar un registro

1. Busque primero, para comprobar que no exista. Pruebe también con el estado **Todos**.
2. Pulse el botón de nuevo registro, por ejemplo **Nuevo artículo**.
3. Llene los campos y pulse **Guardar**.

### Cómo corregirlo

Pulse **Editar**, cambie lo necesario y guarde. Las facturas y los recibos ya emitidos no cambian.

### Cómo desactivarlo o activarlo

1. Pulse **Desactivar** y confirme.
2. Para usarlo otra vez, búsquelo con el estado **Inactivos** y pulse **Activar**.

Un registro inactivo ya no se puede elegir en operaciones nuevas. Lo anterior se conserva.

### Mensajes comunes

| Mensaje | Qué hacer |
|---|---|
| "Ya existe un … con ese nombre." | Use el que ya existe. Si no lo ve, búsquelo entre los inactivos y actívelo. Para el sistema, un nombre con o sin tildes es el mismo. |
| "El nombre es obligatorio." | Escriba el nombre. |
| "La categoría … está inactiva: actívela o elija otra." | Active la categoría primero. |

## Médicos (MNT-01)

**Para qué sirve:** registrar a los médicos que atienden y sus datos para las impresiones.

### Cómo registrar un médico

1. Pulse **Nuevo médico**.
2. Escriba el título (Dr. o Dra.), el **Nombre**, la especialidad, el número de colegiación y el teléfono. Solo el nombre es obligatorio.
3. Guarde.
4. Pulse **Firma y sello** para subir las imágenes. Deben ser PNG o JPEG, de hasta 512 KB.

Para que el médico entre al sistema, falta crearle un usuario y ligarlo a su nombre en Usuarios (SEG-02).

### Reglas importantes

- El título y el nombre salen en las recetas, constancias y demás hojas. Escríbalos como deben leerse.
- No puede haber dos médicos con el mismo número de colegiación.
- Las imágenes de la firma y el sello son delicadas. Súbalas solo con autorización del médico.

## Servicios (MNT-02)

**Para qué sirve:** definir lo que el consultorio cobra y no se guarda en inventario: consultas, procedimientos y otros.

### Cómo registrar un servicio

1. Pulse **Nuevo servicio**.
2. Escriba el **Nombre** y el **Precio sin ISV**.
3. Elija el **Impuesto** y guarde.

### Reglas importantes

- El precio se escribe **sin** el impuesto. El sistema lo suma al facturar.
- El precio debe ser mayor que 0.
- Pregunte al contador qué impuesto lleva cada servicio.

## Artículos (MNT-03)

**Para qué sirve:** registrar los medicamentos y los insumos.

[Captura: formulario de nuevo artículo]

### Cómo registrar un artículo

1. Pulse **Nuevo artículo**.
2. Escriba el **Nombre** y la **Presentación** (tableta, frasco, caja). El código es opcional.
3. Elija la **Categoría** y el **Impuesto**.
4. Escriba el **Precio sin ISV**.
5. Escriba el **Costo promedio**. Para muestras médicas, escriba 0.
6. Marque **Controla inventario** si quiere llevar su existencia.
7. Escriba la **Existencia mínima** para recibir alertas.
8. Guarde.

### Reglas importantes

- La existencia no se escribe aquí. Cárguela con un ajuste de **Inventario inicial** o con una compra.
- El costo y la casilla **Controla inventario** ya no se cambian a mano después del primer movimiento. Revíselos bien al crear el artículo.
- Un cambio de precio se aplica solo a los documentos nuevos.
- No puede haber dos artículos con el mismo nombre ni con el mismo código.

## Categorías de artículos (MNT-04)

**Para qué sirve:** agrupar los artículos, por ejemplo en medicamentos e insumos.

### Reglas importantes

- No se desactiva una categoría que tenga artículos activos. Cambie o desactive antes esos artículos.

## Impuestos (MNT-05)

**Para qué sirve:** ver los impuestos y cambiar su nombre o su porcentaje.

### Cómo cambiar un impuesto

Pulse **Editar**, cambie el nombre o el porcentaje y guarde.

### Reglas importantes

- El porcentaje de Exento siempre es 0.
- Un porcentaje nuevo se aplica solo a los documentos que se emitan después.

> **Importante:** cambie un porcentaje solo por indicación del contador. Afecta todo lo que se facture desde ese momento.

## Formas de pago (MNT-06)

**Para qué sirve:** definir cómo pagan los clientes: efectivo, tarjeta, transferencia u otras.

### Reglas importantes

- **Efectivo** no se desactiva, porque es la que se cuenta en la caja.
- Siempre queda al menos una forma de pago activa.

## Categorías de gasto (MNT-07)

**Para qué sirve:** clasificar los gastos: alquiler, energía, limpieza y otros.

### Reglas importantes

- Las categorías marcadas como **Del sistema** las usa el propio sistema para las compras y los consumos. No se editan ni se eligen en gastos manuales.

## Proveedores (MNT-08)

**Para qué sirve:** registrar a quienes venden al consultorio.

### Cómo registrar un proveedor

1. Pulse **Nuevo proveedor**.
2. Escriba el **Nombre**. El RTN, el teléfono y el contacto son opcionales.
3. Guarde.

### Reglas importantes

- El RTN lleva 14 dígitos sin guiones y no se repite entre proveedores.
