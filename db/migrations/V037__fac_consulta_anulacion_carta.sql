-- V037: Fase 6B. Consulta y reimpresión (FAC-03), anulación (FAC-04), formato carta de la factura y del recibo
-- (FORMATO_FACTURA) y facturas con sus pagos en el historial del paciente (CLI-05). Especificación §4.5, §4.7,
-- §5 y §6; decisiones del usuario de la Fase 6B (progreso.md).
--
-- Reglas:
--   - FAC-03 busca solo en la sucursal de la sesión, con tope. La reimpresión siempre es COPIA, en formato
--     matricial o carta (lo elige el usuario), y queda en la bitácora (FAC-03 · IMPRIMIR). Un documento
--     anulado se reimprime con la marca ANULADO y el motivo.
--   - FAC-04 anula con motivo, solo desde la sucursal que emitió. Factura SAR: solo en su mes de emisión
--     (después iría una nota de crédito, fuera de alcance). Recibo: sin límite de fecha. En los dos casos, el
--     mes del documento y el de hoy deben estar abiertos (cierre de mes).
--   - Devuelve los artículos con DEV_ANULACION (líneas cobradas y no cobradas con control de inventario), al
--     costo guardado en la línea al emitir; el costo promedio no cambia. Anula el egreso DOCUMENTO de las no
--     cobradas con el mismo motivo. cfg.cai.facturas_emitidas no baja: el número ya se usó.
--   - Caja (Fase 9): la anulación devuelve el efectivo cobrado y caja_sesion_id; ahí se registrará la
--     devolución, dentro de esta misma función.
--   - FORMATO_FACTURA (MATRICIAL | CARTA, por omisión MATRICIAL) decide qué formato se abre al emitir. En la
--     carta el logo es el de factura y, si no hay, el del login; en la matricial sigue MOSTRAR_LOGO_FACTURA.
--   - CLI-05 (nueva firma de cli.fn_historial_listar): con p_documentos, facturas y recibos de todas las
--     sucursales, con el total y los pagos. La firma anterior queda como sobrecarga obsoleta (Fase 10).
--
-- Orden de bloqueos de la anulación: mes del documento y mes de hoy (1) → sucursal (2) → [sesión de caja (3),
-- Fase 9] → documento FOR UPDATE (6) → artículos FOR SHARE y existencias FOR UPDATE, por articulo_id (9) →
-- egreso (10).
-- Errores 51631–51636.

-- ---------- Parámetro FORMATO_FACTURA (CFG-04) ----------
INSERT INTO cfg.parametro (codigo, grupo, nombre, descripcion, tipo, opciones, minimo, maximo, valor, orden) VALUES
    ('FORMATO_FACTURA', 'Facturación', 'Formato de la factura',
     'Formato que se abre al emitir. MATRICIAL: hoja de 80 columnas. CARTA: carta o media carta con el logo y los '
     || 'colores del consultorio. En la reimpresión se elige.',
     'OPCION', ARRAY['MATRICIAL', 'CARTA'], NULL, NULL, 'MATRICIAL', 25);

-- ---------- Hoja del documento en un formato ----------
-- Los datos fiscales son los mismos en los dos formatos; cambia solo el logo:
--   MATRICIAL: logo de factura, solo con MOSTRAR_LOGO_FACTURA = SI (como en la Fase 6A).
--   CARTA: logo de factura si existe; si no, el del login.
-- anulacion: motivo, fecha y usuario si el documento está anulado (marca ANULADO en la hoja).
CREATE FUNCTION fac.fn_documento_hoja_formato(p_id integer, p_formato varchar)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
        'formato', p_formato,
        'consultorio', jsonb_build_object(
            'nombre', c.nombre, 'rtn', c.rtn, 'correo', c.correo,
            'logo', CASE
                        WHEN p_formato = 'CARTA' AND c.logo_factura IS NOT NULL
                            THEN jsonb_build_object('tipoMime', c.logo_factura_tipo_mime, 'base64', encode(c.logo_factura, 'base64'))
                        WHEN p_formato = 'CARTA' AND c.logo_login IS NOT NULL
                            THEN jsonb_build_object('tipoMime', c.logo_login_tipo_mime, 'base64', encode(c.logo_login, 'base64'))
                        WHEN p_formato = 'MATRICIAL' AND cfg.fn_parametro_valor('MOSTRAR_LOGO_FACTURA') = 'SI'
                             AND c.logo_factura IS NOT NULL
                            THEN jsonb_build_object('tipoMime', c.logo_factura_tipo_mime, 'base64', encode(c.logo_factura, 'base64'))
                    END),
        'sucursal', jsonb_build_object('nombre', s.nombre, 'direccion', coalesce(s.direccion, c.direccion),
                                       'telefono', coalesce(s.telefono, c.telefonos)),
        'documento', jsonb_build_object(
            'documentoId', d.documento_id, 'tipo', d.tipo, 'tipoNombre', td.nombre, 'numero', d.numero_documento,
            'fecha', d.fecha, 'estado', d.estado, 'clienteNombre', d.cliente_nombre, 'clienteRtn', d.cliente_rtn,
            'medico', cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), 'calculaIsv', d.calcula_isv,
            'usuario', u.nombre_completo),
        'anulacion', CASE WHEN d.estado = 'ANULADO' THEN jsonb_build_object(
            'motivo', d.motivo_anulacion, 'fecha', d.fecha_anulacion, 'usuario', ua.nombre_completo) END,
        'cai', CASE WHEN ca.cai_id IS NULL THEN NULL ELSE jsonb_build_object(
            'cai', ca.cai,
            'rangoDesde', cfg.fn_numero_sar(ca.establecimiento, ca.punto_emision, ca.tipo, ca.rango_inicial),
            'rangoHasta', cfg.fn_numero_sar(ca.establecimiento, ca.punto_emision, ca.tipo, ca.rango_final),
            'fechaLimite', ca.fecha_limite) END,
        'lineas', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                              'orden', l.orden, 'descripcion', l.descripcion, 'cantidad', l.cantidad, 'precio', l.precio,
                              'subtotal', l.subtotal, 'descuento', l.descuento, 'importe', l.importe,
                              'impuestoCodigo', l.impuesto_codigo, 'noCobrado', l.no_cobrado) ORDER BY l.orden), '[]'::jsonb)
                   FROM fac.documento_linea l WHERE l.documento_id = d.documento_id),
        'totales', jsonb_build_object(
            'subtotal', d.subtotal, 'descuento', d.descuento, 'exento', d.exento, 'gravado15', d.gravado_15,
            'gravado18', d.gravado_18, 'isv15', d.isv_15, 'isv18', d.isv_18, 'porcentaje15', d.porcentaje_isv_15,
            'porcentaje18', d.porcentaje_isv_18, 'total', d.total),
        'pagos', (SELECT coalesce(jsonb_agg(jsonb_build_object('formaPago', f.nombre, 'monto', p.monto) ORDER BY p.orden),
                                  '[]'::jsonb)
                  FROM fac.documento_pago p JOIN cat.forma_pago f ON f.forma_pago_id = p.forma_pago_id
                  WHERE p.documento_id = d.documento_id),
        'leyenda', CASE d.tipo WHEN 'FACTURA' THEN c.leyenda_factura ELSE c.leyenda_recibo END)
    FROM fac.documento d
    JOIN cfg.tipo_documento td ON td.tipo_documento_id = d.tipo_documento_id
    JOIN cfg.sucursal s ON s.sucursal_id = d.sucursal_id
    JOIN seg.usuario u ON u.usuario_id = d.usuario_creacion_id
    LEFT JOIN seg.usuario ua ON ua.usuario_id = d.usuario_anulacion_id
    LEFT JOIN cfg.cai ca ON ca.cai_id = d.cai_id
    LEFT JOIN cat.medico m ON m.medico_id = d.medico_id
    CROSS JOIN LATERAL (SELECT * FROM cfg.consultorio LIMIT 1) c
    WHERE d.documento_id = p_id AND p_formato IN ('MATRICIAL', 'CARTA')
$$;

-- La hoja matricial de siempre (Fase 6A), ahora con la marca de anulación.
CREATE OR REPLACE FUNCTION fac.fn_documento_hoja(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT fac.fn_documento_hoja_formato(p_id, 'MATRICIAL')
$$;

-- La hoja que se abre al emitir: en el formato de FORMATO_FACTURA. Solo el documento que el mismo usuario
-- emitió hoy en esta sucursal; después se reimprime desde FAC-03, con bitácora.
CREATE OR REPLACE FUNCTION fac.fn_documento_hoja_emision(p_sucursal_id integer, p_id integer, p_usuario_id integer)
RETURNS jsonb
LANGUAGE plpgsql
STABLE
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM fac.documento d
                   WHERE d.documento_id = p_id AND d.sucursal_id = p_sucursal_id AND d.usuario_creacion_id = p_usuario_id
                     AND d.fecha::date = cfg.fn_ahora()::date) THEN
        PERFORM cfg.fn_error('51630', 'El documento no está disponible para imprimir desde la emisión: búsquelo en la '
            || 'consulta de documentos para reimprimirlo.', 'NO_ENCONTRADO');
    END IF;
    RETURN fac.fn_documento_hoja_formato(p_id, coalesce(cfg.fn_parametro_valor('FORMATO_FACTURA'), 'MATRICIAL'));
END
$$;

-- ---------- FAC-03 · Consulta ----------
-- Documentos de la sucursal (o uno, con p_id, solo si es de esa sucursal), del más reciente al más antiguo.
-- p_numero busca dentro del número; p_cliente, en el nombre del cliente y en el del paciente (sin tildes);
-- p_estado: VIGENTE | ANULADO | NULL; p_tipo: FACTURA | RECIBO | NULL.
CREATE FUNCTION fac.fn_documento_listar(p_sucursal_id integer, p_numero varchar, p_desde date, p_hasta date,
                                        p_cliente varchar, p_estado varchar, p_tipo varchar, p_limite integer,
                                        p_id integer DEFAULT NULL)
RETURNS TABLE (
    documento_id      integer,
    tipo              varchar,
    numero_documento  varchar,
    fecha             timestamp,
    paciente_id       integer,
    paciente_nombre   varchar,
    cliente_nombre    varchar,
    cliente_rtn       varchar,
    medico_nombre     varchar,
    total             numeric,
    estado            varchar,
    sin_stock         boolean,
    motivo_anulacion  varchar,
    fecha_anulacion   timestamp,
    usuario_anulacion varchar,
    usuario_nombre    varchar,
    total_filas       bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT d.documento_id, d.tipo, d.numero_documento, d.fecha::timestamp, d.paciente_id,
           (p.nombres || ' ' || p.apellidos)::varchar, d.cliente_nombre, d.cliente_rtn::varchar,
           cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), d.total, d.estado, d.sin_stock, d.motivo_anulacion,
           d.fecha_anulacion::timestamp, ua.nombre_completo, u.nombre_completo, count(*) OVER ()
    FROM fac.documento d
    JOIN seg.usuario u ON u.usuario_id = d.usuario_creacion_id
    LEFT JOIN seg.usuario ua ON ua.usuario_id = d.usuario_anulacion_id
    LEFT JOIN pac.paciente p ON p.paciente_id = d.paciente_id
    LEFT JOIN cat.medico m ON m.medico_id = d.medico_id
    WHERE d.sucursal_id = p_sucursal_id
      AND ((p_id IS NOT NULL AND d.documento_id = p_id)
           OR (p_id IS NULL AND (p_desde IS NULL OR d.fecha::date >= p_desde)
                            AND (p_hasta IS NULL OR d.fecha::date <= p_hasta)
                            AND cfg.fn_texto_contiene(d.numero_documento, p_numero)
                            AND cfg.fn_texto_contiene(d.cliente_nombre || ' ' || coalesce(p.nombres || ' ' || p.apellidos, ''),
                                                      p_cliente)
                            AND (p_estado IS NULL OR d.estado = p_estado)
                            AND (p_tipo IS NULL OR d.tipo = p_tipo)))
    ORDER BY d.fecha DESC, d.documento_id DESC
    LIMIT p_limite
$$;

-- Por qué no se puede anular (NULL si se puede), con las mismas reglas que fac.fn_documento_anular, sin
-- bloqueos: es solo la ayuda de FAC-04. La anulación vuelve a validar todo.
CREATE FUNCTION fac.fn_documento_impedimento_anular(p_id integer)
RETURNS varchar
LANGUAGE sql
STABLE
AS $$
    SELECT CASE
               WHEN d.estado = 'ANULADO' THEN 'El documento ya está anulado.'
               WHEN d.tipo = 'FACTURA' AND date_trunc('month', d.fecha) <> date_trunc('month', cfg.fn_ahora())
                   THEN 'La factura es de ' || to_char(d.fecha, 'MM/YYYY') || ': una factura SAR solo se anula en su mes '
                        || 'de emisión.'
               WHEN EXISTS (SELECT 1 FROM cfg.cierre_mes cm
                            WHERE cm.estado = 'CERRADO'
                              AND ((cm.anio = extract(year FROM d.fecha) AND cm.mes = extract(month FROM d.fecha))
                                   OR (cm.anio = extract(year FROM cfg.fn_ahora()) AND cm.mes = extract(month FROM cfg.fn_ahora()))))
                   THEN 'El mes ' || to_char(d.fecha, 'MM/YYYY') || ' o el mes en curso está cerrado: no se anulan '
                        || 'operaciones con fecha en un mes cerrado.'
           END::varchar
    FROM fac.documento d
    WHERE d.documento_id = p_id
$$;

-- Detalle de un documento de la sucursal (FAC-03 y FAC-04): encabezado, líneas, pagos, totales, egreso,
-- anulación, efectivo cobrado y, si no se puede anular, por qué. 51631 si no es de esta sucursal.
CREATE FUNCTION fac.fn_documento_detalle(p_sucursal_id integer, p_id integer)
RETURNS jsonb
LANGUAGE plpgsql
STABLE
AS $$
DECLARE
    v_r jsonb;
BEGIN
    SELECT jsonb_build_object(
        'documentoId', d.documento_id, 'tipo', d.tipo, 'numeroDocumento', d.numero_documento, 'fecha', d.fecha,
        'pacienteId', d.paciente_id, 'pacienteNombre', p.nombres || ' ' || p.apellidos,
        'clienteNombre', d.cliente_nombre, 'clienteRtn', d.cliente_rtn,
        'medicoNombre', cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), 'atencionId', d.atencion_id,
        'cai', ca.cai, 'calculaIsv', d.calcula_isv, 'sinStock', d.sin_stock, 'usuarioNombre', u.nombre_completo,
        'estado', d.estado, 'motivoAnulacion', d.motivo_anulacion, 'fechaAnulacion', d.fecha_anulacion,
        'usuarioAnulacion', ua.nombre_completo,
        'totales', jsonb_build_object(
            'subtotal', d.subtotal, 'descuento', d.descuento, 'exento', d.exento, 'gravado15', d.gravado_15,
            'gravado18', d.gravado_18, 'isv15', d.isv_15, 'isv18', d.isv_18, 'porcentaje15', d.porcentaje_isv_15,
            'porcentaje18', d.porcentaje_isv_18, 'total', d.total),
        'lineas', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                              'orden', l.orden, 'tipo', CASE WHEN l.servicio_id IS NULL THEN 'ARTICULO' ELSE 'SERVICIO' END,
                              'descripcion', l.descripcion, 'cantidad', l.cantidad, 'precio', l.precio,
                              'subtotal', l.subtotal, 'descuento', l.descuento, 'importe', l.importe,
                              'impuestoCodigo', l.impuesto_codigo, 'impuestoPorcentaje', l.impuesto_porcentaje,
                              'noCobrado', l.no_cobrado, 'controlaInventario', l.controla_inventario) ORDER BY l.orden),
                          '[]'::jsonb)
                   FROM fac.documento_linea l WHERE l.documento_id = d.documento_id),
        'pagos', (SELECT coalesce(jsonb_agg(jsonb_build_object('formaPago', f.nombre, 'esEfectivo', f.es_efectivo,
                                                               'monto', x.monto) ORDER BY x.orden), '[]'::jsonb)
                  FROM fac.documento_pago x JOIN cat.forma_pago f ON f.forma_pago_id = x.forma_pago_id
                  WHERE x.documento_id = d.documento_id),
        'efectivo', (SELECT coalesce(sum(x.monto), 0) FROM fac.documento_pago x
                     JOIN cat.forma_pago f ON f.forma_pago_id = x.forma_pago_id AND f.es_efectivo
                     WHERE x.documento_id = d.documento_id),
        'egreso', (SELECT jsonb_build_object('egresoId', e.egreso_id, 'monto', e.monto, 'estado', e.estado)
                   FROM egr.egreso e WHERE e.origen = 'DOCUMENTO' AND e.origen_id = d.documento_id),
        'impedimentoAnulacion', fac.fn_documento_impedimento_anular(d.documento_id))
      INTO v_r
    FROM fac.documento d
    JOIN seg.usuario u ON u.usuario_id = d.usuario_creacion_id
    LEFT JOIN seg.usuario ua ON ua.usuario_id = d.usuario_anulacion_id
    LEFT JOIN pac.paciente p ON p.paciente_id = d.paciente_id
    LEFT JOIN cat.medico m ON m.medico_id = d.medico_id
    LEFT JOIN cfg.cai ca ON ca.cai_id = d.cai_id
    WHERE d.documento_id = p_id AND d.sucursal_id = p_sucursal_id;

    IF v_r IS NULL THEN
        PERFORM cfg.fn_error('51631', 'El documento no existe en esta sucursal.', 'NO_ENCONTRADO');
    END IF;
    RETURN v_r;
END
$$;

-- ---------- FAC-03 · Reimpresión ----------
-- Siempre COPIA (la marca la pone la pantalla); matricial o carta, a elección. Queda en la bitácora.
CREATE FUNCTION fac.fn_documento_reimprimir(p_sucursal_id integer, p_id integer, p_formato varchar,
                                            p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS jsonb
LANGUAGE plpgsql
AS $$
DECLARE
    v_formato varchar := upper(btrim(coalesce(p_formato, '')));
    v_numero  varchar;
    v_tipo    varchar;
BEGIN
    IF v_formato NOT IN ('MATRICIAL', 'CARTA') THEN
        PERFORM cfg.fn_error('51636', 'Elija el formato de la impresión: matricial o carta.');
    END IF;
    SELECT d.numero_documento, d.tipo INTO v_numero, v_tipo
    FROM fac.documento d WHERE d.documento_id = p_id AND d.sucursal_id = p_sucursal_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51631', 'El documento no existe en esta sucursal.', 'NO_ENCONTRADO');
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'FAC-03', 'IMPRIMIR', 'fac.documento', p_id,
        jsonb_build_object('documento', fac.fn_documento_nombre(v_tipo, v_numero), 'formato', v_formato, 'copia', true),
        p_direccion_ip);
    RETURN fac.fn_documento_hoja_formato(p_id, v_formato);
END
$$;

-- ---------- FAC-04 · Anulación ----------
-- Devuelve {"efectivo": monto cobrado en efectivo, "cajaSesionId": sesión de caja del documento o null}: la
-- Fase 9 registrará aquí la devolución desde la caja.
CREATE FUNCTION fac.fn_documento_anular(p_sucursal_id integer, p_id integer, p_motivo varchar, p_usuario_accion_id integer,
                                        p_direccion_ip varchar)
RETURNS jsonb
LANGUAGE plpgsql
AS $$
DECLARE
    v_hoy       date := cfg.fn_ahora()::date;
    v_motivo    varchar := nullif(btrim(coalesce(p_motivo, '')), '');
    v_doc       record;
    v_estado    varchar;
    v_articulos integer[];
    v_antes     jsonb;
    v_l         record;
    v_efectivo  numeric(14,2);
BEGIN
    SELECT d.tipo, d.fecha::date AS fecha, d.sucursal_id, d.estado, d.numero_documento, d.caja_sesion_id, s.nombre AS sucursal
      INTO v_doc
    FROM fac.documento d JOIN cfg.sucursal s ON s.sucursal_id = d.sucursal_id
    WHERE d.documento_id = p_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51631', 'El documento no existe en esta sucursal.', 'NO_ENCONTRADO');
    END IF;
    IF v_doc.sucursal_id <> p_sucursal_id THEN
        PERFORM cfg.fn_error('51632', fac.fn_documento_nombre(v_doc.tipo, v_doc.numero_documento) || ' se emitió en la '
            || 'sucursal ' || v_doc.sucursal || ': solo se anula desde esa sucursal.');
    END IF;
    IF v_motivo IS NULL OR length(v_motivo) > 500 THEN
        PERFORM cfg.fn_error('51633', 'El motivo de la anulación es obligatorio (hasta 500 caracteres).');
    END IF;
    IF v_doc.estado = 'ANULADO' THEN
        PERFORM cfg.fn_error('51634', 'El documento ya está anulado.');
    END IF;
    IF v_doc.tipo = 'FACTURA' AND date_trunc('month', v_doc.fecha) <> date_trunc('month', v_hoy) THEN
        PERFORM cfg.fn_error('51635', 'La factura ' || v_doc.numero_documento || ' es de ' || to_char(v_doc.fecha, 'MM/YYYY')
            || ': una factura SAR solo se anula en su mes de emisión.');
    END IF;

    -- 1) Mes abierto: el del documento y el de hoy (los movimientos llevan la hora de registro)
    PERFORM cfg.fn_periodo_verificar_abierto(v_doc.fecha);
    IF date_trunc('month', v_doc.fecha) <> date_trunc('month', v_hoy) THEN
        PERFORM cfg.fn_periodo_verificar_abierto(v_hoy);
    END IF;

    -- 2) Sucursal activa
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);

    -- 3) Sesión de caja: Fase 9.

    -- 6) El documento; el estado se vuelve a leer con el bloqueo (dos anulaciones a la vez: entra solo una)
    SELECT d.estado INTO v_estado FROM fac.documento d WHERE d.documento_id = p_id FOR UPDATE;
    IF v_estado = 'ANULADO' THEN
        PERFORM cfg.fn_error('51634', 'El documento ya está anulado.');
    END IF;

    -- 9) Artículos FOR SHARE y existencias FOR UPDATE, por articulo_id (solo los que movieron inventario)
    SELECT array_agg(DISTINCT l.articulo_id ORDER BY l.articulo_id) INTO v_articulos
    FROM fac.documento_linea l WHERE l.documento_id = p_id AND l.controla_inventario;
    IF v_articulos IS NOT NULL THEN
        PERFORM 1 FROM cat.articulo a WHERE a.articulo_id = ANY (v_articulos) ORDER BY a.articulo_id FOR SHARE;
        PERFORM inv.fn_existencias_bloquear(p_sucursal_id, v_articulos);
    END IF;

    v_antes := fac.fn_documento_json(p_id);

    FOR v_l IN SELECT l.articulo_id, l.cantidad, l.costo_unitario FROM fac.documento_linea l
               WHERE l.documento_id = p_id AND l.controla_inventario ORDER BY l.orden LOOP
        PERFORM inv.fn_movimiento_aplicar(p_sucursal_id, v_l.articulo_id, 'DEV_ANULACION', v_l.cantidad, v_l.costo_unitario,
                                          'fac.documento', p_id, p_usuario_accion_id);
    END LOOP;

    UPDATE fac.documento
       SET estado = 'ANULADO', motivo_anulacion = v_motivo, fecha_anulacion = cfg.fn_ahora(),
           usuario_anulacion_id = p_usuario_accion_id
     WHERE documento_id = p_id;

    -- 10) El egreso de las líneas no cobradas
    PERFORM 1 FROM egr.egreso e WHERE e.origen = 'DOCUMENTO' AND e.origen_id = p_id FOR UPDATE;
    UPDATE egr.egreso
       SET estado = 'ANULADO', motivo_anulacion = v_motivo, fecha_anulacion = cfg.fn_ahora(),
           usuario_anulacion_id = p_usuario_accion_id
     WHERE origen = 'DOCUMENTO' AND origen_id = p_id AND estado = 'VIGENTE';

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'FAC-04', 'ANULAR', 'fac.documento', p_id,
        jsonb_build_object('antes', v_antes, 'despues', fac.fn_documento_json(p_id)), p_direccion_ip);

    SELECT coalesce(sum(x.monto), 0) INTO v_efectivo
    FROM fac.documento_pago x JOIN cat.forma_pago f ON f.forma_pago_id = x.forma_pago_id AND f.es_efectivo
    WHERE x.documento_id = p_id;
    RETURN jsonb_build_object('efectivo', v_efectivo, 'cajaSesionId', v_doc.caja_sesion_id);
END
$$;

-- ---------- CLI-05 · Historial con facturas y pagos ----------
-- Nueva firma (la de 4 parámetros, de V024, queda como sobrecarga obsoleta para la Fase 10). Con
-- p_documentos (quien tiene FAC-03 · VER), agrega las facturas y los recibos del paciente de todas las
-- sucursales, con el total y los pagos en el detalle. monto y sucursal solo en los documentos.
CREATE FUNCTION cli.fn_historial_listar(p_paciente_id integer, p_desde date, p_hasta date, p_limite integer,
                                        p_documentos boolean)
RETURNS TABLE (
    fecha         timestamp,
    tipo          varchar,
    referencia_id integer,
    titulo        varchar,
    detalle       varchar,
    medico_nombre varchar,
    estado        varchar,
    monto         numeric,
    sucursal      varchar,
    total_filas   bigint
)
LANGUAGE sql
STABLE
AS $$
    WITH eventos AS (
        SELECT a.fecha, 'ATENCION'::varchar AS tipo, a.atencion_id AS referencia_id, a.motivo AS titulo,
               a.diagnostico AS detalle, cat.fn_medico_nombre_mostrar(m.titulo, m.nombre) AS medico_nombre,
               NULL::varchar AS estado, NULL::numeric AS monto, NULL::varchar AS sucursal
        FROM cli.atencion a
        JOIN cat.medico m ON m.medico_id = a.medico_id
        WHERE a.paciente_id = p_paciente_id
        UNION ALL
        SELECT r.fecha, 'RECETA', r.receta_id, ('Receta n.º ' || r.numero)::varchar,
               (SELECT string_agg(l.medicamento, ', ' ORDER BY l.orden) FROM cli.receta_linea l WHERE l.receta_id = r.receta_id)::varchar,
               cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), r.estado, NULL, NULL
        FROM cli.receta r
        JOIN cli.atencion a ON a.atencion_id = r.atencion_id
        JOIN cat.medico m ON m.medico_id = a.medico_id
        WHERE a.paciente_id = p_paciente_id
        UNION ALL
        SELECT d.fecha, d.tipo, d.documento_id, fac.fn_documento_nombre(d.tipo, d.numero_documento),
               (SELECT string_agg(f.nombre || ' L ' || to_char(x.monto, 'FM999,999,990.00'), ' · ' ORDER BY x.orden)
                FROM fac.documento_pago x JOIN cat.forma_pago f ON f.forma_pago_id = x.forma_pago_id
                WHERE x.documento_id = d.documento_id)::varchar,
               cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), d.estado, d.total, s.nombre
        FROM fac.documento d
        JOIN cfg.sucursal s ON s.sucursal_id = d.sucursal_id
        LEFT JOIN cat.medico m ON m.medico_id = d.medico_id
        WHERE p_documentos AND d.paciente_id = p_paciente_id
    )
    SELECT e.fecha, e.tipo, e.referencia_id, e.titulo, e.detalle, e.medico_nombre, e.estado, e.monto, e.sucursal,
           count(*) OVER ()
    FROM eventos e
    WHERE e.fecha::date BETWEEN p_desde AND p_hasta
    ORDER BY e.fecha DESC, e.tipo, e.referencia_id DESC
    LIMIT p_limite
$$;

COMMENT ON FUNCTION cli.fn_historial_listar(integer, date, date, integer) IS
    'Obsoleta desde V037 (reemplazada por la firma con p_documentos). Se quita en la Fase 10, con autorización.';

-- ---------- Pantallas construidas en la Fase 6B ----------
UPDATE seg.pantalla SET habilitada = true WHERE codigo IN ('FAC-03', 'FAC-04');
