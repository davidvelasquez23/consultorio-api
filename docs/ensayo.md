# Ensayo general (Fase 10, parte C)

> **Aprobado por el usuario el 2026-12-12.** Orden: publicar lo pendiente, rotación (`produccion.md` §1) y recorrido. Así el recorrido
> prueba también las credenciales nuevas y los permisos del rol `consultorio_api`.

## 1. Matriz de permisos aplicada

Aplicada con el MCP el 2026-12-12 y verificada. Usuarios:

| Usuario | Rol | Médico ligado | Sucursal | Estado |
|---|---|---|---|---|
| `annyg` | Administrador | Dra. Anny Nuñez (colegiación 8335) | PRI | Activo. Es quien usa todo el sistema |
| `admin` | Administrador | — | PRI | Activo. Segundo administrador, para el dueño del sistema |
| `dvelasquez` | Médico | — | — | Inactivo (de prueba) |

Los cuatro roles de abajo no tienen usuarios activos: quedan listos para cuando se contrate a alguien. En el futuro habrá
recepción, y cobrará. El Administrador tiene todos los permisos y no se edita.

| Pantalla | Médico responsable | Médico | Recepción | Cajero |
|---|---|---|---|---|
| DSH-01 Dashboard | Ver | Ver | Ver | Ver |
| PAC-01 Pacientes | Ver, Crear, Editar | Ver, Crear, Editar | Ver, Crear, Editar | Ver |
| PAC-02 Agenda | Ver, Crear, Editar | Ver, Crear, Editar | Ver, Crear, Editar | — |
| CLI-01 Antecedentes | Ver, Crear, Editar | Ver, Crear, Editar | — | — |
| CLI-02 Atención | Ver, Crear, Editar, Anular, Imprimir | Ver, Crear, Editar, Anular, Imprimir | — | — |
| CLI-03 Recetas | Ver, Crear, Anular, Imprimir | Ver, Crear, Anular, Imprimir | — | — |
| CLI-04 Adjuntos | Ver, Crear, Anular | Ver, Crear, Anular | — | — |
| CLI-05 Historial | Ver, Imprimir | Ver, Imprimir | — | — |
| FAC-01 Facturación | Ver, Crear, Recibo, Sin stock | — | Ver, Crear, Recibo | Ver, Crear, Recibo |
| FAC-03 Consulta y reimpresión | Ver, Imprimir | — | Ver, Imprimir | Ver, Imprimir |
| FAC-04 Anulación | Ver, Anular | — | — | — |
| FAC-05 Caja | Ver, Crear, Editar, Anular, Imprimir | — | Ver, Crear, Editar, Anular, Imprimir | Ver, Crear, Editar, Anular, Imprimir |
| INV-01 Existencias | Ver | Ver | — | — |
| INV-02 Compras | Ver, Crear, Anular | — | — | — |
| INV-03 Ajustes | Ver, Crear, Imprimir | — | — | — |
| INV-04 Kárdex | Ver, Imprimir | — | — | — |
| INV-05 Alertas | Ver | — | — | — |
| EGR-01 Gastos | Ver, Crear, Editar, Anular | — | — | — |
| EGR-02 Consumo interno | Ver, Crear, Anular | Ver, Crear | — | — |
| REP-01 a REP-10 | Ver, Imprimir | — | — | — |
| **Permisos en total** | **74** | **27** | **17** | **12** |

**Solo el administrador:** eliminar historial clínico (CLI-05), cerrar y reabrir mes (CFG-05), Mantenimientos (MNT-01 a MNT-08),
Configuración y Seguridad.

En la bitácora: SEG-03 `CREAR`, cuatro SEG-04 `EDITAR` y tres SEG-02 `EDITAR` de `annyg` (a Médico responsable, de vuelta a Administrador y
médico ligado), **sin autor**, porque se hicieron con el MCP y no desde la aplicación.

## 2. Guion del recorrido

### Reglas del recorrido

- Se hace en el sitio publicado, **fuera del horario de atención** y con todos avisados.
- Pacientes inventados, con apellido **PRUEBA**. Nunca datos de una persona real.
- **Artículos: solo ACET500, IBU400 y VITC.** El reseteo los borra. Los demás se conservan **con su costo promedio**, y una
  compra de prueba lo cambiaría para siempre.
- Las hojas con el CAI de prueba **no tienen valor fiscal**: en el cliente va "PRUEBA SIN VALOR" y al terminar se destruyen.
- **Quién hace cada parte:** `annyg` hace casi todo, como en el trabajo diario: es administradora y médico. `admin` hace la preparación (A)
  y los pasos que lo indican.
- **Usuario temporal:** como `annyg` y `admin` pueden todo, lo que un puesto **no** puede se prueba con un solo usuario, `ensayo`, al que
  `admin` le cambia el rol en SEG-02 (Recepción, Médico, Cajero). Son los pasos marcados **[ensayo]**. No se liga a ningún médico. Al
  terminar se desactiva; el reseteo conserva los usuarios, así que quedará inactivo en la lista.
- Cada usuario entra en su propia ventana: otro navegador, otro perfil o una ventana privada.
- Si algo no coincide con **Se debe ver**, se anota el paso, el usuario, la hora y una captura, y se sigue si se puede.
- Los montos suponen que el recorrido se hace completo, en orden y en un solo día (salvo la sección F).

### A. Preparación (`admin`)

| # | Paso | Se debe ver |
|---|---|---|
| A1 | Publicar primero el backend y después el frontend, si el dashboard nuevo aún no está en `main` | En Inicio, indicadores con comparación y tres gráficas |
| A2 | Rotación completa (`produccion.md` §1) | Todas sus comprobaciones en verde |
| A3 | Permisos: ya aplicados (§1). Revisarlos en SEG-04 | Coinciden con la tabla |
| A4 | Mantenimientos → Médicos: cargar firma y sello de la Dra. Anny Nuñez (y de los demás médicos que vayan a atender) | La imagen se ve en su ficha |
| A5 | SEG-02: revisar los usuarios y crear `ensayo`, con rol Recepción, en PRI y sin médico | `annyg` aparece como Administrador y con su médico. La contraseña temporal se muestra una sola vez |
| A6 | Establecimiento de PRI: se deja en `000`. El real se pone después del reseteo, antes del CAI real | — |
| A7 | CFG-04: anotar el **Formato de la factura** (hoy carta) y cambiarlo a **matricial** | Guardado |
| A8 | MNT-03: cambiar el impuesto de **IBU400** a ISV 15 % | Guardado. Es el único artículo gravado del recorrido; los 18 servicios son exentos |
| A9 | MNT-08: crear el proveedor "PROVEEDOR PRUEBA". INV-02, nueva compra de hoy, factura PRUEBA-1: 50 de ACET500 por L 50.00 y 20 de IBU400 por L 20.00 | Total L 70.00. En INV-01, ACET500 queda en 100 (hoy hay 50) con costo 0.50, e IBU400 en 20. En EGR-01 aparece sola la compra |
| A10 | CFG-02, **Registrar CAI nuevo**: CAI `ABCDEF-123456-ABCDEF-123456-ABCDEF-12`, punto de emisión `001`, tipo `01`, rango **1 a 3**, fecha límite 31/12/2026 | Estado de alerta (vence pronto y quedan 3 números): es lo esperado. El aviso sale también en Inicio |

### B. Agenda y pacientes (`annyg`)

| # | Paso | Se debe ver |
|---|---|---|
| B1 | **[ensayo]** Entrar con la contraseña temporal | Pide cambiarla antes de seguir |
| B2 | **[ensayo]** Con rol Recepción, revisar el menú | Solo Dashboard, Pacientes, Agenda, Facturación, Consulta y Caja. En Inicio, nada de utilidad |
| B3 | Pacientes → **Nuevo paciente**: "Ana PRUEBA", con fecha de nacimiento y sexo | Se guarda y aparece al buscarla |
| B4 | Registrar otra vez a "Ana PRUEBA" con la misma fecha | Aviso de posible duplicado. Pulsar **Revisar**, sin guardar |
| B5 | Registrar a "Luis PRUEBA" con una identidad de 12 dígitos; después, de 13 | Primero "La identidad debe tener 13 dígitos…"; después guarda |
| B6 | Agenda: pulsar un espacio libre de hoy, buscar a Ana, elegir a la **Dra. Anny Nuñez** y pulsar **Agendar** | La cita aparece en su columna |
| B7 | Agendar a Luis con el mismo médico a la misma hora | "El médico ya tiene una cita de…" |
| B8 | Agendar a Luis en otra hora, **Reprogramar** y después **Cancelar cita** con motivo | Cambia de hora; luego queda Cancelada y el espacio, libre |
| B9 | **[ensayo]** Con rol Recepción, en Pacientes, **Expediente** de Ana | Se ve el encabezado, pero ninguna atención, receta ni antecedente |
| B10 | **[ensayo]** Con rol Recepción, escribir en el navegador la dirección de una pantalla ajena (por ejemplo, la de Usuarios) | No deja entrar |

### C. Consulta (`annyg`)

| # | Paso | Se debe ver |
|---|---|---|
| C1 | **[ensayo]** `admin` le cambia el rol a Médico. Volver a entrar y revisar el menú | Pacientes, Agenda, Expediente, Existencias y Consumo interno. **Nada** de Configuración, Bitácora ni Facturación |
| C2 | Antecedentes de Ana: agregar la alergia "Penicilina" | Aviso rojo en el encabezado |
| C3 | Agenda → cita de Ana → **Atender** | Se abre la atención con Ana y la Dra. Anny Nuñez, **fija**: no se puede elegir otro médico |
| C4 | Escribir solo la presión sistólica y guardar | "La presión arterial lleva los dos valores…" |
| C5 | Completar motivo, signos, peso, talla, diagnóstico y tratamiento, y **Guardar atención** | El IMC se calcula solo. En la agenda, la cita queda Atendida |
| C6 | **Editar** la atención y cambiar el tratamiento | Se guarda, porque es de hoy |
| C7 | **Nueva receta** con dos medicamentos, guardar e imprimir en media carta | Hoja con su firma y sello, sin precios. La existencia no cambia |
| C8 | Anular esa receta e intentar imprimirla | Queda anulada y no se imprime |
| C9 | Emitir una **Constancia** y una **Incapacidad** de 2 días | Las dos salen a nombre de la Dra. Anny Nuñez; la fecha final se calcula sola |
| C10 | Anular la constancia con motivo. Después, con `admin`, intentar emitir otra | Queda anulada y no se imprime. `admin` no puede: "Solo un médico ligado a su usuario y activo emite constancias e incapacidades." |
| C11 | Adjuntos → **Subir archivo**: un PDF inventado. **Ver** y **Descargar** | Se abre y se descarga igual al original. **No anularlo todavía** (paso F2) |
| C12 | Subir un archivo de Word | "El archivo debe ser PDF, JPG o PNG." |
| C13 | Desde la atención, **Insumos usados**: 2 de ACET500 | Consumo registrado |
| C14 | Historial → **Consultar** → **Imprimir expediente** | Todo lo anterior en la línea de tiempo. Después de D también aparecen la factura y el recibo, porque es administradora |

### D. Caja (`annyg`)

Lo cobrado se paga "de mentira": no se mueve dinero real.

| # | Paso | Se debe ver |
|---|---|---|
| D1 | Entrar a Facturación sin abrir caja | Aviso "No tiene una caja abierta…" |
| D2 | Caja → fondo de apertura **500.00** → **Abrir caja** | Efectivo esperado L 500.00 |
| D3 | **Recibo interno** para Ana: Consulta de control (200.00) y 1 de ACET500 como **No cobrado**. Pago: efectivo 200.00. **Emitir recibo** | Total L 200.00. La hoja matricial se abre en otra pestaña, con ACET500 "(sin cargo)" |
| D4 | **Factura SAR** para Ana, cliente "PRUEBA SIN VALOR": Consulta general (350.00) con descuento de 50.00, 10 de ACET500 (2.00) y 10 de IBU400 (3.00) | Subtotal 400.00 · descuento 50.00 · exento 320.00 · gravado 15 % 30.00 · ISV 15 % 4.50 · **total 354.50** |
| D5 | Pagar 200.00 en efectivo y 100.00 con tarjeta, y emitir | "Los pagos … deben sumar exactamente el total…" |
| D6 | Corregir la tarjeta con **Completar** (154.50) y **Emitir factura** | Número `000-001-01-00000001`. Se abre la hoja |
| D7 | **Imprimir en la matricial** (lista de abajo) | Hoja completa y legible |
| D8 | Factura para "PRUEBA SIN VALOR", RTN `08011990123456`: Consulta general. Pago: transferencia 350.00 | Número terminado en 00000002, con el RTN en la hoja |
| D9 | **[ensayo]** `admin` le cambia el rol a Cajero. Volver a entrar y hacer una factura con 1 de **VITC** (no hay existencia) | "No tiene permiso para emitir sin existencia." No se gasta ningún número |
| D10 | FAC-03: buscar la factura 1 → **Copia matricial** y **Copia carta** | Las dos dicen **COPIA** |
| D11 | Caja → **Registrar salida**: 100.00, concepto "PRUEBA", con categoría de gasto | El gasto aparece solo en EGR-01 |
| D12 | Intentar una salida de 5,000.00 | "La salida deja el efectivo esperado en negativo…" |
| D13 | **Corte parcial** | Efectivo **800.00** (500 + 200 + 200 − 100) · Tarjeta 154.50 · Transferencia 350.00 |
| D14 | **Hacer antes E1 y E2.** Recargar la caja | Efectivo **600.00** · Transferencia 350.00 · la tarjeta queda en cero o ya no aparece |
| D15 | **Cerrar caja** con efectivo contado 590.00 y transferencia 350.00, sin observación | "Lo contado no coincide con lo esperado…" |
| D16 | Escribir la observación, cerrar e **Imprimir cuadre** | Caja cerrada con diferencia de −10.00 |

**Lista de la impresora matricial (D7).** En la ventana de impresión: papel carta, vertical, escala 100 %, sin
encabezados ni pies del navegador.

1. Ningún renglón se corta ni salta al siguiente: las líneas de separación ocupan 80 caracteres seguidos.
2. Las columnas Cant., Descripción, Precio, Subtotal, Descuento e Importe quedan alineadas.
3. Se leen el nombre y RTN del consultorio, número, ORIGINAL, fecha, CAI completo, rango autorizado y fecha límite.
4. Las tildes, la ñ y el signo de los montos salen bien.
5. El total en letras coincide con 354.50.
6. Todo cabe en una hoja y la siguiente empieza donde debe (avance del papel).
7. Con papel de copias, la última copia se lee.

Guardar una foto de la hoja para el contador. Si sale mal, se ajusta la impresora y se repite con **Imprimir copia**: no
hace falta gastar otro número.

### E. Anulación, inventario, reportes y cierre (`annyg`)

| # | Paso | Se debe ver |
|---|---|---|
| E1 | Con la caja de D **todavía abierta**: FAC-04, buscar la factura 1 y leer los avisos | Cliente, total 354.50 y el aviso de que bajará el efectivo de su caja |
| E2 | **Anular factura** con motivo | Anulada. Vuelven 10 de ACET500 y 10 de IBU400. En FAC-03 la copia sale con **ANULADO** y el motivo. Seguir con D14 |
| E3 | Intentar anularla otra vez | "El documento ya está anulado." |
| E4 | Con la caja ya cerrada (D16): factura para "PRUEBA SIN VALOR" con 1 de VITC (2.50), en efectivo | Avisa que no tiene caja y pregunta "No hay existencia suficiente… ¿Emitir de todos modos?". Al confirmar sale la número 3 |
| E5 | Intentar una cuarta factura | "El rango del CAI está agotado…" |
| E6 | INV-03: ajuste de **−1** de ACET500, motivo Merma o vencimiento. Imprimir | Ajuste registrado |
| E7 | INV-04: kárdex de ACET500 | Compra +50, consumo −2, recibo −1, factura −10, anulación +10, ajuste −1. **Existencia final 96** |
| E8 | REP-01, solo hoy | **L 552.50** (200 + 350 + 2.50), sin la factura anulada |
| E9 | REP-02, solo hoy, agrupado por origen | Manual 100.00 · Compra 70.00 · Consumo interno 1.00 · No cobrado 0.50 |
| E10 | REP-03, mes en curso | Utilidad = ingresos − manuales − compras. El consumo y lo no cobrado, solo como información |
| E11 | REP-04, mes en curso, y descargar el Excel | Tres facturas: la 1 anulada en cero. Sin números faltantes |
| E12 | REP-05 a REP-10, uno por uno | Todos abren, consultan e imprimen |
| E13 | EGR-01: gasto manual de L 100.00, descripción "PRUEBA", con fecha **30/11/2026** y un comprobante | Guardado; el comprobante se abre |
| E14 | CFG-05 | El siguiente por cerrar es **noviembre de 2026**, con egresos de 100.00 |
| E15 | **Cerrar** noviembre | Cerrado; **Ver foto** muestra esas cifras |
| E16 | EGR-01: otro gasto con fecha 15/11/2026 | "El mes 11/2026 está cerrado…" |
| E17 | CFG-05: **Reabrir** noviembre con motivo | Reabierto. Anular después el gasto de E13 |
| E18 | Inicio: cambiar las gráficas entre Día, Semana y Mes | Las cifras de hoy cuadran con E8 |
| E19 | `admin`: SEG-06, hoy | Está lo de `annyg`, `ensayo` y `admin`, cada cosa a su nombre: anulación, cierre, reapertura, impresiones e ingresos |
| E20 | Entrar también desde un teléfono con datos móviles y ver SEG-06 | Dos IP públicas distintas, ninguna `10.x` |

El gasto de noviembre es necesario: solo se cierran meses terminados, y hoy la operación más antigua es de diciembre de
2026. Si el recorrido se hace en enero, se cierra primero noviembre igual.

### F. Al día siguiente

| # | Quién | Paso | Se debe ver |
|---|---|---|---|
| F1 | `annyg` | **Editar** la atención de ayer; después, **Nota aclaratoria** | No deja editar, aunque sea administradora; la nota queda con fecha y autor |
| F2 | `admin` y `annyg` | `admin`, en Render, **Manual Deploy** con el último commit. `annyg`: abrir el adjunto de C11 y después **Anular** con motivo | Sigue ahí tras el redespliegue; al anular queda marcado, no desaparece |
| F3 | `admin` | CLI-05 de Ana: **Eliminar historial clínico** (solo con el paciente de prueba) | Pide el nombre completo. Borra lo clínico; conserva citas, facturas y consumos |
| F4 | `admin` | Desactivar a `ensayo`. CFG-04: devolver el **Formato de la factura** al que se decida para operar | Guardado |
| F5 | Todos | Destruir las hojas con el CAI de prueba | — |

**No se registra el CAI real antes del reseteo** (parte D). Desde el recorrido hasta el reseteo no se atiende a pacientes
reales en el sistema, porque el reseteo borra todo.

**Resultado:** la parte C termina cuando todos los pasos coinciden o cada diferencia queda corregida y repetida.
