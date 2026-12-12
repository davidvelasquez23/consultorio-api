-- V040: Fase 8A. Reportes de ingresos y para el contador: REP-01 a REP-06. Especificación §4.9, §4.10 y §4.2.
-- Decisiones del usuario (2026-12-11):
--   - filtro de sucursal: la de la sesión por omisión; otra de las suyas; "Todas" solo para el administrador o quien
--     tenga asignadas todas las sucursales activas ("Todas" incluye la historia de las inactivas); el filtro se ve
--     solo con más de una sucursal activa;
--   - REP-01 por forma de pago: lo cobrado con el ISV incluido (los pagos no se separan por impuesto);
--   - REP-03: los insumos no cobrados de facturas y recibos (egreso DOCUMENTO) van con el consumo interno como dato
--     informativo; no se restan;
--   - REP-05: los saltos se calculan siempre sobre la serie completa (una sola para todas las sucursales);
--   - REP-04 y REP-05 sin tope: el mes completo;
--   - REP-06 sigue la regla general de sucursal; su impresión queda en la bitácora (la única de los reportes).
-- Reglas: los ingresos excluyen los documentos anulados; ingreso sin ISV = exento + gravado 15 + gravado 18; el ISV de
-- los recibos se informa aparte y no se suma a los ingresos. Los egresos son los vigentes.
-- rep.fn_utilidad_filas es la única consulta de REP-03: la usan la pantalla y la foto del cierre de mes (Fase 9).
-- Solo lectura: sin bloqueos. Errores 51801–51808 (REP-06 usa 51301 si el paciente no existe).

-- ---------- Índices de apoyo (filtro "Todas": por fecha sin sucursal) ----------

CREATE INDEX ix_documento_fecha ON fac.documento (fecha);
CREATE INDEX ix_egreso_fecha ON egr.egreso (fecha);

-- ---------- Filtro de sucursal ----------

-- ¿El usuario tiene todas las sucursales? El administrador siempre; otro usuario, si está asignado a todas las activas.
CREATE FUNCTION rep.fn_usuario_tiene_todas(p_usuario_id integer) RETURNS boolean
LANGUAGE sql STABLE AS $$
    SELECT seg.fn_usuario_es_administrador(p_usuario_id)
        OR NOT EXISTS (SELECT 1 FROM cfg.sucursal s
                       WHERE s.activo
                         AND NOT EXISTS (SELECT 1 FROM seg.usuario_sucursal us
                                         WHERE us.usuario_id = p_usuario_id AND us.sucursal_id = s.sucursal_id
                                           AND us.activo))
$$;

-- La sucursal del reporte: NULL = todas. Sin filtro, la de la sesión.
CREATE FUNCTION rep.fn_sucursal_resolver(p_usuario_id integer, p_sucursal_sesion_id integer, p_sucursal_id integer,
                                         p_todas boolean) RETURNS integer
LANGUAGE plpgsql STABLE AS $$
BEGIN
    IF coalesce(p_todas, false) THEN
        IF NOT rep.fn_usuario_tiene_todas(p_usuario_id) THEN
            PERFORM cfg.fn_error('51801', 'Solo quien tiene todas las sucursales puede ver los reportes de todas.',
                                 'NO_AUTORIZADO');
        END IF;
        RETURN NULL;
    END IF;
    IF p_sucursal_id IS NULL OR p_sucursal_id = p_sucursal_sesion_id THEN
        RETURN p_sucursal_sesion_id;
    END IF;
    IF NOT seg.fn_usuario_sucursal_permitida(p_usuario_id, p_sucursal_id) THEN
        PERFORM cfg.fn_error('51802', 'No tiene acceso a esa sucursal o está inactiva.', 'NO_AUTORIZADO');
    END IF;
    RETURN p_sucursal_id;
END
$$;

-- Opciones del filtro: las sucursales del usuario, si puede ver "Todas" y si el filtro se muestra.
CREATE FUNCTION rep.fn_opciones(p_usuario_id integer, p_sucursal_sesion_id integer) RETURNS jsonb
LANGUAGE sql STABLE AS $$
    WITH s AS (SELECT * FROM seg.fn_usuario_sucursales(p_usuario_id))
    SELECT jsonb_build_object(
        'sucursalActivaId', p_sucursal_sesion_id,
        'sucursales', coalesce((SELECT jsonb_agg(jsonb_build_object('sucursalId', s.sucursal_id, 'codigo', s.codigo,
                                                                    'nombre', s.nombre) ORDER BY s.nombre) FROM s), '[]'::jsonb),
        'todas', rep.fn_usuario_tiene_todas(p_usuario_id),
        'mostrarFiltro', cfg.fn_sucursales_activas() > 1
                         AND ((SELECT count(*) FROM s) > 1 OR rep.fn_usuario_tiene_todas(p_usuario_id)))
$$;

-- Cómo se nombra el filtro en el reporte y en la impresión.
CREATE FUNCTION rep.fn_sucursal_filtro(p_sucursal_id integer) RETURNS jsonb
LANGUAGE sql STABLE AS $$
    SELECT CASE WHEN p_sucursal_id IS NULL
                THEN jsonb_build_object('sucursalId', NULL, 'codigo', NULL, 'nombre', 'Todas las sucursales')
                ELSE (SELECT jsonb_build_object('sucursalId', s.sucursal_id, 'codigo', s.codigo, 'nombre', s.nombre)
                      FROM cfg.sucursal s WHERE s.sucursal_id = p_sucursal_id) END
$$;

-- Encabezado de la impresión de un reporte: como cli.fn_encabezado_impresion, con la dirección y el teléfono de la
-- sucursal del filtro (con "Todas", los del consultorio).
CREATE FUNCTION rep.fn_encabezado(p_sucursal_id integer) RETURNS jsonb
LANGUAGE sql STABLE AS $$
    SELECT jsonb_build_object(
        'nombre', c.nombre,
        'direccion', coalesce(s.direccion, c.direccion),
        'telefonos', coalesce(s.telefono, c.telefonos),
        'correo', c.correo,
        'rtn', c.rtn,
        'logo', CASE WHEN c.logo_login IS NULL THEN NULL
                     ELSE jsonb_build_object('tipoMime', c.logo_login_tipo_mime, 'base64', encode(c.logo_login, 'base64')) END,
        'colorPrimario', c.color_primario, 'colorSecundario', c.color_secundario)
    FROM cfg.consultorio c
    LEFT JOIN cfg.sucursal s ON s.sucursal_id = p_sucursal_id
    LIMIT 1
$$;

CREATE FUNCTION rep.fn_rango_validar(p_desde date, p_hasta date) RETURNS void
LANGUAGE plpgsql AS $$
BEGIN
    IF p_desde IS NULL OR p_hasta IS NULL OR p_hasta < p_desde THEN
        PERFORM cfg.fn_error('51803', 'Indique un rango de fechas válido (desde no puede ser posterior a hasta).');
    END IF;
END
$$;

CREATE FUNCTION rep.fn_periodo_validar(p_anio integer, p_mes integer) RETURNS date
LANGUAGE plpgsql AS $$
BEGIN
    IF p_anio IS NULL OR p_mes IS NULL OR p_anio NOT BETWEEN 2000 AND 2999 OR p_mes NOT BETWEEN 1 AND 12 THEN
        PERFORM cfg.fn_error('51808', 'Indique un mes válido (mes de 1 a 12 y año de cuatro dígitos).');
    END IF;
    RETURN make_date(p_anio, p_mes, 1);
END
$$;

-- Documentos (facturas y recibos) de la sucursal (NULL = todas) cuya fecha cae en el rango, de cualquier estado.
CREATE FUNCTION rep.fn_documentos(p_sucursal_id integer, p_desde date, p_hasta date, p_tipo varchar)
RETURNS SETOF fac.documento
LANGUAGE sql STABLE AS $$
    SELECT d.* FROM fac.documento d
    WHERE (p_sucursal_id IS NULL OR d.sucursal_id = p_sucursal_id)
      AND d.fecha >= p_desde AND d.fecha < p_hasta + 1
      AND (p_tipo IS NULL OR d.tipo = p_tipo)
$$;

-- ---------- REP-01 Ingresos ----------

-- p_agrupar: DIA, TIPO, FORMA_PAGO, MEDICO o SERVICIO. Solo documentos vigentes; los anulados, aparte como dato.
CREATE FUNCTION rep.fn_ingresos(p_sucursal_id integer, p_desde date, p_hasta date, p_tipo varchar, p_agrupar varchar)
RETURNS jsonb
LANGUAGE plpgsql STABLE AS $$
DECLARE
    v_resumen  jsonb;
    v_anulados jsonb;
    v_grupos   jsonb;
BEGIN
    PERFORM rep.fn_rango_validar(p_desde, p_hasta);
    IF p_tipo IS NOT NULL AND p_tipo NOT IN ('FACTURA', 'RECIBO') THEN
        PERFORM cfg.fn_error('51804', 'El tipo de documento debe ser factura o recibo.');
    END IF;
    IF p_agrupar IS NULL OR p_agrupar NOT IN ('DIA', 'TIPO', 'FORMA_PAGO', 'MEDICO', 'SERVICIO') THEN
        PERFORM cfg.fn_error('51805', 'Elija cómo agrupar el reporte.');
    END IF;

    SELECT jsonb_build_object(
               'documentos', count(*),
               'facturas', count(*) FILTER (WHERE d.tipo = 'FACTURA'),
               'recibos', count(*) FILTER (WHERE d.tipo = 'RECIBO'),
               'ingresosFacturas', coalesce(sum(d.exento + d.gravado_15 + d.gravado_18) FILTER (WHERE d.tipo = 'FACTURA'), 0),
               'ingresosRecibos', coalesce(sum(d.exento + d.gravado_15 + d.gravado_18) FILTER (WHERE d.tipo = 'RECIBO'), 0),
               'ingresos', coalesce(sum(d.exento + d.gravado_15 + d.gravado_18), 0),
               'exento', coalesce(sum(d.exento), 0),
               'gravado15', coalesce(sum(d.gravado_15), 0),
               'gravado18', coalesce(sum(d.gravado_18), 0),
               'isvFacturas', coalesce(sum(d.isv_15 + d.isv_18) FILTER (WHERE d.tipo = 'FACTURA'), 0),
               'isvRecibos', coalesce(sum(d.isv_15 + d.isv_18) FILTER (WHERE d.tipo = 'RECIBO'), 0),
               'cobrado', coalesce(sum(d.total), 0))
      INTO v_resumen
    FROM rep.fn_documentos(p_sucursal_id, p_desde, p_hasta, p_tipo) d
    WHERE d.estado = 'VIGENTE';

    SELECT jsonb_build_object('cantidad', count(*), 'total', coalesce(sum(d.total), 0))
      INTO v_anulados
    FROM rep.fn_documentos(p_sucursal_id, p_desde, p_hasta, p_tipo) d
    WHERE d.estado = 'ANULADO';

    IF p_agrupar IN ('DIA', 'TIPO', 'MEDICO') THEN
        SELECT coalesce(jsonb_agg(jsonb_build_object(
                   'clave', g.clave, 'etiqueta', g.etiqueta, 'documentos', g.documentos, 'ingresos', g.ingresos,
                   'isvFacturas', g.isv_facturas, 'isvRecibos', g.isv_recibos, 'cobrado', g.cobrado) ORDER BY g.orden, g.etiqueta),
                   '[]'::jsonb)
          INTO v_grupos
        FROM (SELECT CASE p_agrupar WHEN 'DIA' THEN d.fecha::date::text
                                    WHEN 'TIPO' THEN d.tipo
                                    ELSE coalesce(d.medico_id::text, '') END AS clave,
                     CASE p_agrupar WHEN 'DIA' THEN to_char(d.fecha::date, 'DD/MM/YYYY')
                                    WHEN 'TIPO' THEN CASE d.tipo WHEN 'FACTURA' THEN 'Facturas' ELSE 'Recibos internos' END
                                    ELSE coalesce(cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), 'Sin médico') END AS etiqueta,
                     CASE p_agrupar WHEN 'DIA' THEN d.fecha::date::text
                                    WHEN 'TIPO' THEN d.tipo
                                    ELSE CASE WHEN d.medico_id IS NULL THEN '1' ELSE '0' END END AS orden,
                     count(*) AS documentos,
                     sum(d.exento + d.gravado_15 + d.gravado_18) AS ingresos,
                     coalesce(sum(d.isv_15 + d.isv_18) FILTER (WHERE d.tipo = 'FACTURA'), 0) AS isv_facturas,
                     coalesce(sum(d.isv_15 + d.isv_18) FILTER (WHERE d.tipo = 'RECIBO'), 0) AS isv_recibos,
                     sum(d.total) AS cobrado
              FROM rep.fn_documentos(p_sucursal_id, p_desde, p_hasta, p_tipo) d
              LEFT JOIN cat.medico m ON m.medico_id = d.medico_id
              WHERE d.estado = 'VIGENTE'
              GROUP BY 1, 2, 3) g;
    ELSIF p_agrupar = 'FORMA_PAGO' THEN
        SELECT coalesce(jsonb_agg(jsonb_build_object(
                   'clave', g.forma_pago_id::text, 'etiqueta', g.nombre, 'documentos', g.documentos, 'cobrado', g.cobrado)
                   ORDER BY g.nombre), '[]'::jsonb)
          INTO v_grupos
        FROM (SELECT f.forma_pago_id, f.nombre, count(DISTINCT d.documento_id) AS documentos, sum(p.monto) AS cobrado
              FROM rep.fn_documentos(p_sucursal_id, p_desde, p_hasta, p_tipo) d
              JOIN fac.documento_pago p ON p.documento_id = d.documento_id
              JOIN cat.forma_pago f ON f.forma_pago_id = p.forma_pago_id
              WHERE d.estado = 'VIGENTE'
              GROUP BY f.forma_pago_id, f.nombre) g;
    ELSE
        -- Servicios y artículos cobrados (las líneas no cobradas no son ingreso). El importe ya es sin ISV.
        SELECT coalesce(jsonb_agg(jsonb_build_object(
                   'clave', g.clave, 'etiqueta', g.nombre, 'tipo', g.tipo, 'cantidad', g.cantidad,
                   'subtotal', g.subtotal, 'descuento', g.descuento, 'ingresos', g.ingresos)
                   ORDER BY g.ingresos DESC, g.nombre), '[]'::jsonb)
          INTO v_grupos
        FROM (SELECT CASE WHEN l.servicio_id IS NOT NULL THEN 'S' || l.servicio_id ELSE 'A' || l.articulo_id END AS clave,
                     CASE WHEN l.servicio_id IS NOT NULL THEN 'SERVICIO' ELSE 'ARTICULO' END AS tipo,
                     coalesce(s.nombre, a.nombre) AS nombre,
                     sum(l.cantidad) AS cantidad, sum(l.subtotal) AS subtotal, sum(l.descuento) AS descuento,
                     sum(l.importe) AS ingresos
              FROM rep.fn_documentos(p_sucursal_id, p_desde, p_hasta, p_tipo) d
              JOIN fac.documento_linea l ON l.documento_id = d.documento_id
              LEFT JOIN cat.servicio s ON s.servicio_id = l.servicio_id
              LEFT JOIN cat.articulo a ON a.articulo_id = l.articulo_id
              WHERE d.estado = 'VIGENTE' AND NOT l.no_cobrado
              GROUP BY 1, 2, 3) g;
    END IF;

    RETURN jsonb_build_object(
        'sucursal', rep.fn_sucursal_filtro(p_sucursal_id),
        'desde', p_desde, 'hasta', p_hasta, 'tipo', p_tipo, 'agrupar', p_agrupar,
        'resumen', v_resumen, 'anulados', v_anulados, 'grupos', v_grupos);
END
$$;

-- ---------- REP-02 Egresos ----------

-- Egresos vigentes de la sucursal (NULL = todas) con los filtros de REP-02.
CREATE FUNCTION rep.fn_egresos_base(p_sucursal_id integer, p_desde date, p_hasta date, p_origen varchar,
                                    p_categoria_gasto_id integer, p_proveedor_id integer)
RETURNS TABLE (egreso_id integer, sucursal_id integer, sucursal varchar, origen varchar, origen_id integer,
               categoria_gasto_id integer, categoria varchar, fecha date, proveedor_id integer, proveedor varchar,
               numero_documento varchar, descripcion varchar, monto numeric)
LANGUAGE sql STABLE AS $$
    SELECT e.egreso_id, e.sucursal_id, s.nombre, e.origen, e.origen_id, e.categoria_gasto_id, c.nombre, e.fecha,
           e.proveedor_id, p.nombre, e.numero_documento, e.descripcion, e.monto
    FROM egr.egreso e
    JOIN cfg.sucursal s ON s.sucursal_id = e.sucursal_id
    JOIN cat.categoria_gasto c ON c.categoria_gasto_id = e.categoria_gasto_id
    LEFT JOIN cat.proveedor p ON p.proveedor_id = e.proveedor_id
    WHERE e.estado = 'VIGENTE'
      AND (p_sucursal_id IS NULL OR e.sucursal_id = p_sucursal_id)
      AND e.fecha BETWEEN p_desde AND p_hasta
      AND (p_origen IS NULL OR e.origen = p_origen)
      AND (p_categoria_gasto_id IS NULL OR e.categoria_gasto_id = p_categoria_gasto_id)
      AND (p_proveedor_id IS NULL OR e.proveedor_id = p_proveedor_id)
$$;

-- REP-02: resumen por origen, grupos (FECHA, CATEGORIA, PROVEEDOR u ORIGEN) y detalle con tope.
CREATE FUNCTION rep.fn_egresos(p_sucursal_id integer, p_desde date, p_hasta date, p_origen varchar,
                               p_categoria_gasto_id integer, p_proveedor_id integer, p_agrupar varchar, p_limite integer)
RETURNS jsonb
LANGUAGE plpgsql STABLE AS $$
DECLARE
    v_resumen jsonb;
    v_grupos  jsonb;
    v_items   jsonb;
    v_total   bigint;
BEGIN
    PERFORM rep.fn_rango_validar(p_desde, p_hasta);
    IF p_origen IS NOT NULL AND p_origen NOT IN ('MANUAL', 'COMPRA', 'CONSUMO', 'DOCUMENTO') THEN
        PERFORM cfg.fn_error('51806', 'El origen debe ser manual, compra, consumo o documento.');
    END IF;
    IF p_agrupar IS NULL OR p_agrupar NOT IN ('FECHA', 'CATEGORIA', 'PROVEEDOR', 'ORIGEN') THEN
        PERFORM cfg.fn_error('51805', 'Elija cómo agrupar el reporte.');
    END IF;

    SELECT count(*), jsonb_build_object(
               'cantidad', count(*),
               'total', coalesce(sum(t.monto), 0),
               'porOrigen', (SELECT jsonb_agg(jsonb_build_object('origen', o.origen, 'cantidad', coalesce(x.cantidad, 0),
                                                                 'total', coalesce(x.total, 0)) ORDER BY o.orden)
                             FROM (VALUES ('MANUAL', 1), ('COMPRA', 2), ('CONSUMO', 3), ('DOCUMENTO', 4)) o(origen, orden)
                             LEFT JOIN (SELECT b.origen, count(*) AS cantidad, sum(b.monto) AS total
                                        FROM rep.fn_egresos_base(p_sucursal_id, p_desde, p_hasta, p_origen,
                                                                 p_categoria_gasto_id, p_proveedor_id) b
                                        GROUP BY b.origen) x ON x.origen = o.origen))
      INTO v_total, v_resumen
    FROM rep.fn_egresos_base(p_sucursal_id, p_desde, p_hasta, p_origen, p_categoria_gasto_id, p_proveedor_id) t;

    SELECT coalesce(jsonb_agg(jsonb_build_object('clave', g.clave, 'etiqueta', g.etiqueta, 'cantidad', g.cantidad,
                                                 'total', g.total) ORDER BY g.orden, g.etiqueta), '[]'::jsonb)
      INTO v_grupos
    FROM (SELECT CASE p_agrupar WHEN 'FECHA' THEN t.fecha::text
                                WHEN 'CATEGORIA' THEN t.categoria_gasto_id::text
                                WHEN 'PROVEEDOR' THEN coalesce(t.proveedor_id::text, '')
                                ELSE t.origen END AS clave,
                 CASE p_agrupar WHEN 'FECHA' THEN to_char(t.fecha, 'DD/MM/YYYY')
                                WHEN 'CATEGORIA' THEN t.categoria
                                WHEN 'PROVEEDOR' THEN coalesce(t.proveedor, 'Sin proveedor')
                                ELSE t.origen END AS etiqueta,
                 CASE p_agrupar WHEN 'FECHA' THEN t.fecha::text
                                WHEN 'PROVEEDOR' THEN CASE WHEN t.proveedor_id IS NULL THEN '1' ELSE '0' END
                                WHEN 'ORIGEN' THEN CASE t.origen WHEN 'MANUAL' THEN '1' WHEN 'COMPRA' THEN '2'
                                                                 WHEN 'CONSUMO' THEN '3' ELSE '4' END
                                ELSE '' END AS orden,
                 count(*) AS cantidad, sum(t.monto) AS total
          FROM rep.fn_egresos_base(p_sucursal_id, p_desde, p_hasta, p_origen, p_categoria_gasto_id, p_proveedor_id) t
          GROUP BY 1, 2, 3) g;

    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'egresoId', x.egreso_id, 'fecha', x.fecha, 'origen', x.origen,
               'referencia', egr.fn_egreso_origen_referencia(x.origen, x.origen_id),
               'categoria', x.categoria, 'proveedor', x.proveedor, 'numeroDocumento', x.numero_documento,
               'descripcion', x.descripcion, 'monto', x.monto, 'sucursal', x.sucursal)
               ORDER BY x.fecha DESC, x.egreso_id DESC), '[]'::jsonb)
      INTO v_items
    FROM (SELECT * FROM rep.fn_egresos_base(p_sucursal_id, p_desde, p_hasta, p_origen, p_categoria_gasto_id, p_proveedor_id) b
          ORDER BY b.fecha DESC, b.egreso_id DESC LIMIT p_limite) x;

    RETURN jsonb_build_object(
        'sucursal', rep.fn_sucursal_filtro(p_sucursal_id),
        'desde', p_desde, 'hasta', p_hasta, 'origen', p_origen, 'agrupar', p_agrupar,
        'resumen', v_resumen, 'grupos', v_grupos,
        'detalle', jsonb_build_object('items', v_items, 'totalFilas', v_total, 'limite', p_limite,
                                      'truncado', v_total > p_limite));
END
$$;

-- ---------- REP-03 Utilidad (flujo de efectivo) ----------

-- La única consulta de REP-03 (pantalla y foto del cierre de mes): una fila por mes y sucursal con movimiento.
-- Ingresos sin ISV de documentos vigentes; egresos vigentes por origen. La utilidad la calcula rep.fn_utilidad_cifras.
CREATE FUNCTION rep.fn_utilidad_filas(p_desde date, p_hasta date)
RETURNS TABLE (mes date, sucursal_id integer, documentos bigint, ingresos_facturas numeric, ingresos_recibos numeric,
               isv_facturas numeric, isv_recibos numeric, gastos_manuales numeric, compras numeric,
               consumo_interno numeric, insumos_no_cobrados numeric)
LANGUAGE sql STABLE AS $$
    WITH ing AS (
        SELECT date_trunc('month', d.fecha)::date AS mes, d.sucursal_id, count(*) AS documentos,
               coalesce(sum(d.exento + d.gravado_15 + d.gravado_18) FILTER (WHERE d.tipo = 'FACTURA'), 0) AS ingresos_facturas,
               coalesce(sum(d.exento + d.gravado_15 + d.gravado_18) FILTER (WHERE d.tipo = 'RECIBO'), 0) AS ingresos_recibos,
               coalesce(sum(d.isv_15 + d.isv_18) FILTER (WHERE d.tipo = 'FACTURA'), 0) AS isv_facturas,
               coalesce(sum(d.isv_15 + d.isv_18) FILTER (WHERE d.tipo = 'RECIBO'), 0) AS isv_recibos
        FROM fac.documento d
        WHERE d.estado = 'VIGENTE' AND d.fecha >= p_desde AND d.fecha < p_hasta + 1
        GROUP BY 1, 2),
    gas AS (
        SELECT date_trunc('month', e.fecha)::date AS mes, e.sucursal_id,
               coalesce(sum(e.monto) FILTER (WHERE e.origen = 'MANUAL'), 0) AS gastos_manuales,
               coalesce(sum(e.monto) FILTER (WHERE e.origen = 'COMPRA'), 0) AS compras,
               coalesce(sum(e.monto) FILTER (WHERE e.origen = 'CONSUMO'), 0) AS consumo_interno,
               coalesce(sum(e.monto) FILTER (WHERE e.origen = 'DOCUMENTO'), 0) AS insumos_no_cobrados
        FROM egr.egreso e
        WHERE e.estado = 'VIGENTE' AND e.fecha BETWEEN p_desde AND p_hasta
        GROUP BY 1, 2)
    SELECT coalesce(i.mes, g.mes), coalesce(i.sucursal_id, g.sucursal_id), coalesce(i.documentos, 0),
           coalesce(i.ingresos_facturas, 0), coalesce(i.ingresos_recibos, 0), coalesce(i.isv_facturas, 0),
           coalesce(i.isv_recibos, 0), coalesce(g.gastos_manuales, 0), coalesce(g.compras, 0),
           coalesce(g.consumo_interno, 0), coalesce(g.insumos_no_cobrados, 0)
    FROM ing i
    FULL JOIN gas g ON g.mes = i.mes AND g.sucursal_id = i.sucursal_id
$$;

-- Las cifras de REP-03: utilidad = ingresos sin ISV − gastos manuales − compras. ISV y consumo, informativos.
CREATE FUNCTION rep.fn_utilidad_cifras(p_documentos bigint, p_ingresos_facturas numeric, p_ingresos_recibos numeric,
                                       p_isv_facturas numeric, p_isv_recibos numeric, p_gastos_manuales numeric,
                                       p_compras numeric, p_consumo_interno numeric, p_insumos_no_cobrados numeric)
RETURNS jsonb
LANGUAGE sql IMMUTABLE AS $$
    SELECT jsonb_build_object(
        'documentos', coalesce(p_documentos, 0),
        'ingresosFacturas', coalesce(p_ingresos_facturas, 0),
        'ingresosRecibos', coalesce(p_ingresos_recibos, 0),
        'ingresos', coalesce(p_ingresos_facturas, 0) + coalesce(p_ingresos_recibos, 0),
        'isvFacturas', coalesce(p_isv_facturas, 0),
        'isvRecibos', coalesce(p_isv_recibos, 0),
        'gastosManuales', coalesce(p_gastos_manuales, 0),
        'compras', coalesce(p_compras, 0),
        'utilidad', coalesce(p_ingresos_facturas, 0) + coalesce(p_ingresos_recibos, 0)
                    - coalesce(p_gastos_manuales, 0) - coalesce(p_compras, 0),
        'consumoInterno', coalesce(p_consumo_interno, 0),
        'insumosNoCobrados', coalesce(p_insumos_no_cobrados, 0),
        'consumoInsumos', coalesce(p_consumo_interno, 0) + coalesce(p_insumos_no_cobrados, 0))
$$;

-- REP-03 en pantalla: un mes por fila (con los meses sin movimiento en cero) y el total. Hasta 60 meses.
CREATE FUNCTION rep.fn_utilidad(p_sucursal_id integer, p_desde_mes date, p_hasta_mes date) RETURNS jsonb
LANGUAGE plpgsql STABLE AS $$
DECLARE
    v_desde date := date_trunc('month', p_desde_mes)::date;
    v_hasta date := date_trunc('month', p_hasta_mes)::date;
    v_meses jsonb;
    v_total jsonb;
BEGIN
    IF v_desde IS NULL OR v_hasta IS NULL OR v_hasta < v_desde OR v_hasta >= (v_desde + interval '60 months')::date THEN
        PERFORM cfg.fn_error('51807', 'Indique un rango de meses válido, de hasta 60 meses.');
    END IF;

    WITH f AS (SELECT * FROM rep.fn_utilidad_filas(v_desde, (v_hasta + interval '1 month')::date - 1) x
               WHERE p_sucursal_id IS NULL OR x.sucursal_id = p_sucursal_id),
         m AS (SELECT g::date AS mes FROM generate_series(v_desde, v_hasta, interval '1 month') g),
         pm AS (SELECT m.mes, sum(f.documentos) AS documentos, sum(f.ingresos_facturas) AS ingresos_facturas,
                       sum(f.ingresos_recibos) AS ingresos_recibos, sum(f.isv_facturas) AS isv_facturas,
                       sum(f.isv_recibos) AS isv_recibos, sum(f.gastos_manuales) AS gastos_manuales,
                       sum(f.compras) AS compras, sum(f.consumo_interno) AS consumo_interno,
                       sum(f.insumos_no_cobrados) AS insumos_no_cobrados
                FROM m LEFT JOIN f ON f.mes = m.mes
                GROUP BY m.mes)
    SELECT jsonb_agg(jsonb_build_object('anio', extract(year FROM pm.mes)::int, 'mes', extract(month FROM pm.mes)::int)
                     || rep.fn_utilidad_cifras(pm.documentos::bigint, pm.ingresos_facturas, pm.ingresos_recibos,
                                               pm.isv_facturas, pm.isv_recibos, pm.gastos_manuales, pm.compras,
                                               pm.consumo_interno, pm.insumos_no_cobrados) ORDER BY pm.mes),
           rep.fn_utilidad_cifras(sum(pm.documentos)::bigint, sum(pm.ingresos_facturas), sum(pm.ingresos_recibos),
                                  sum(pm.isv_facturas), sum(pm.isv_recibos), sum(pm.gastos_manuales), sum(pm.compras),
                                  sum(pm.consumo_interno), sum(pm.insumos_no_cobrados))
      INTO v_meses, v_total
    FROM pm;

    RETURN jsonb_build_object(
        'sucursal', rep.fn_sucursal_filtro(p_sucursal_id),
        'desde', v_desde, 'hasta', v_hasta, 'meses', v_meses, 'total', v_total);
END
$$;

-- Foto de REP-03 de un mes para el cierre (Fase 9): consolidada y por sucursal, con la misma consulta.
CREATE FUNCTION rep.fn_utilidad_mes_json(p_anio integer, p_mes integer) RETURNS jsonb
LANGUAGE plpgsql STABLE AS $$
DECLARE
    v_desde date := rep.fn_periodo_validar(p_anio, p_mes);
    v_hasta date := (make_date(p_anio, p_mes, 1) + interval '1 month')::date - 1;
BEGIN
    RETURN (
        WITH f AS (SELECT * FROM rep.fn_utilidad_filas(v_desde, v_hasta))
        SELECT jsonb_build_object(
            'anio', p_anio, 'mes', p_mes, 'generado', cfg.fn_ahora(),
            'consolidado', rep.fn_utilidad_cifras(
                (SELECT sum(documentos)::bigint FROM f), (SELECT sum(ingresos_facturas) FROM f),
                (SELECT sum(ingresos_recibos) FROM f), (SELECT sum(isv_facturas) FROM f), (SELECT sum(isv_recibos) FROM f),
                (SELECT sum(gastos_manuales) FROM f), (SELECT sum(compras) FROM f), (SELECT sum(consumo_interno) FROM f),
                (SELECT sum(insumos_no_cobrados) FROM f)),
            'sucursales', coalesce((SELECT jsonb_agg(jsonb_build_object('sucursalId', s.sucursal_id, 'codigo', s.codigo,
                                                                        'nombre', s.nombre)
                                                     || rep.fn_utilidad_cifras(f.documentos, f.ingresos_facturas,
                                                            f.ingresos_recibos, f.isv_facturas, f.isv_recibos,
                                                            f.gastos_manuales, f.compras, f.consumo_interno,
                                                            f.insumos_no_cobrados) ORDER BY s.codigo)
                                    FROM f JOIN cfg.sucursal s ON s.sucursal_id = f.sucursal_id), '[]'::jsonb)));
END
$$;

-- ---------- REP-04 Reporte para el contador (facturas SAR del mes por CAI) ----------

-- Saltos de un CAI que preceden a una factura del período: números del rango que no se emitieron.
CREATE FUNCTION rep.fn_cai_saltos(p_cai_id integer, p_desde date, p_hasta date)
RETURNS TABLE (desde integer, hasta integer)
LANGUAGE sql STABLE AS $$
    WITH d AS (SELECT x.numero, x.fecha, lag(x.numero) OVER (ORDER BY x.numero) AS previo
               FROM fac.documento x WHERE x.cai_id = p_cai_id)
    SELECT coalesce(d.previo, c.rango_inicial - 1) + 1, d.numero - 1
    FROM d CROSS JOIN cfg.cai c
    WHERE c.cai_id = p_cai_id
      AND d.fecha >= p_desde AND d.fecha < p_hasta + 1
      AND d.numero - coalesce(d.previo, c.rango_inicial - 1) > 1
    ORDER BY 1
$$;

CREATE FUNCTION rep.fn_contador_sar(p_sucursal_id integer, p_anio integer, p_mes integer) RETURNS jsonb
LANGUAGE plpgsql STABLE AS $$
DECLARE
    v_desde    date := rep.fn_periodo_validar(p_anio, p_mes);
    v_hasta    date := (make_date(p_anio, p_mes, 1) + interval '1 month')::date - 1;
    v_cais     jsonb;
    v_facturas jsonb;
    v_totales  jsonb;
BEGIN
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'documentoId', d.documento_id, 'caiId', d.cai_id, 'fecha', d.fecha, 'numero', d.numero,
               'numeroDocumento', d.numero_documento, 'clienteNombre', d.cliente_nombre, 'clienteRtn', d.cliente_rtn,
               'exento', CASE WHEN d.estado = 'VIGENTE' THEN d.exento ELSE 0 END,
               'gravado15', CASE WHEN d.estado = 'VIGENTE' THEN d.gravado_15 ELSE 0 END,
               'gravado18', CASE WHEN d.estado = 'VIGENTE' THEN d.gravado_18 ELSE 0 END,
               'isv15', CASE WHEN d.estado = 'VIGENTE' THEN d.isv_15 ELSE 0 END,
               'isv18', CASE WHEN d.estado = 'VIGENTE' THEN d.isv_18 ELSE 0 END,
               'total', CASE WHEN d.estado = 'VIGENTE' THEN d.total ELSE 0 END,
               'estado', d.estado, 'motivoAnulacion', d.motivo_anulacion, 'sucursal', s.nombre)
               ORDER BY d.cai_id, d.numero), '[]'::jsonb),
           jsonb_build_object(
               'emitidas', count(*), 'vigentes', count(*) FILTER (WHERE d.estado = 'VIGENTE'),
               'anuladas', count(*) FILTER (WHERE d.estado = 'ANULADO'),
               'exento', coalesce(sum(d.exento) FILTER (WHERE d.estado = 'VIGENTE'), 0),
               'gravado15', coalesce(sum(d.gravado_15) FILTER (WHERE d.estado = 'VIGENTE'), 0),
               'gravado18', coalesce(sum(d.gravado_18) FILTER (WHERE d.estado = 'VIGENTE'), 0),
               'isv15', coalesce(sum(d.isv_15) FILTER (WHERE d.estado = 'VIGENTE'), 0),
               'isv18', coalesce(sum(d.isv_18) FILTER (WHERE d.estado = 'VIGENTE'), 0),
               'total', coalesce(sum(d.total) FILTER (WHERE d.estado = 'VIGENTE'), 0))
      INTO v_facturas, v_totales
    FROM rep.fn_documentos(p_sucursal_id, v_desde, v_hasta, 'FACTURA') d
    JOIN cfg.sucursal s ON s.sucursal_id = d.sucursal_id;

    SELECT coalesce(jsonb_agg(x.cai ORDER BY x.orden), '[]'::jsonb)
      INTO v_cais
    FROM (SELECT min(d.fecha) AS orden,
                 jsonb_build_object(
                     'caiId', c.cai_id, 'cai', c.cai, 'sucursal', s.nombre,
                     'establecimiento', c.establecimiento, 'puntoEmision', c.punto_emision, 'tipo', c.tipo,
                     'rangoDesde', cfg.fn_numero_sar(c.establecimiento, c.punto_emision, c.tipo, c.rango_inicial),
                     'rangoHasta', cfg.fn_numero_sar(c.establecimiento, c.punto_emision, c.tipo, c.rango_final),
                     'fechaLimite', c.fecha_limite, 'activo', c.activo,
                     'primerNumero', cfg.fn_numero_sar(c.establecimiento, c.punto_emision, c.tipo, min(d.numero)),
                     'ultimoNumero', cfg.fn_numero_sar(c.establecimiento, c.punto_emision, c.tipo, max(d.numero)),
                     'emitidas', count(*), 'vigentes', count(*) FILTER (WHERE d.estado = 'VIGENTE'),
                     'anuladas', count(*) FILTER (WHERE d.estado = 'ANULADO'),
                     'exento', coalesce(sum(d.exento) FILTER (WHERE d.estado = 'VIGENTE'), 0),
                     'gravado15', coalesce(sum(d.gravado_15) FILTER (WHERE d.estado = 'VIGENTE'), 0),
                     'gravado18', coalesce(sum(d.gravado_18) FILTER (WHERE d.estado = 'VIGENTE'), 0),
                     'isv15', coalesce(sum(d.isv_15) FILTER (WHERE d.estado = 'VIGENTE'), 0),
                     'isv18', coalesce(sum(d.isv_18) FILTER (WHERE d.estado = 'VIGENTE'), 0),
                     'total', coalesce(sum(d.total) FILTER (WHERE d.estado = 'VIGENTE'), 0),
                     'saltos', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                                    'desde', cfg.fn_numero_sar(c.establecimiento, c.punto_emision, c.tipo, z.desde),
                                    'hasta', cfg.fn_numero_sar(c.establecimiento, c.punto_emision, c.tipo, z.hasta),
                                    'cantidad', z.hasta - z.desde + 1) ORDER BY z.desde), '[]'::jsonb)
                                FROM rep.fn_cai_saltos(c.cai_id, v_desde, v_hasta) z)) AS cai
          FROM rep.fn_documentos(p_sucursal_id, v_desde, v_hasta, 'FACTURA') d
          JOIN cfg.cai c ON c.cai_id = d.cai_id
          JOIN cfg.sucursal s ON s.sucursal_id = c.sucursal_id
          GROUP BY c.cai_id, s.nombre) x;

    RETURN jsonb_build_object(
        'sucursal', rep.fn_sucursal_filtro(p_sucursal_id),
        'anio', p_anio, 'mes', p_mes, 'desde', v_desde, 'hasta', v_hasta,
        'cais', v_cais, 'facturas', v_facturas, 'totales', v_totales);
END
$$;

-- ---------- REP-05 Recibos internos ----------

-- Saltos de la serie del recibo (todas las sucursales) que preceden a un recibo del período, y si coinciden con un
-- cambio del correlativo en CFG-03 (el cambio de A a B salta los números A..B-1).
CREATE FUNCTION rep.fn_recibo_saltos(p_tipo_documento_id integer, p_desde date, p_hasta date)
RETURNS TABLE (desde integer, hasta integer, cambio jsonb)
LANGUAGE sql STABLE AS $$
    WITH d AS (SELECT x.numero, x.fecha, lag(x.numero) OVER (ORDER BY x.numero) AS previo
               FROM fac.documento x WHERE x.tipo_documento_id = p_tipo_documento_id AND x.cai_id IS NULL),
         z AS (SELECT coalesce(d.previo, 0) + 1 AS desde, d.numero - 1 AS hasta
               FROM d
               WHERE d.fecha >= p_desde AND d.fecha < p_hasta + 1 AND d.numero - coalesce(d.previo, 0) > 1)
    SELECT z.desde, z.hasta,
           (SELECT jsonb_build_object('fecha', c.fecha, 'usuario', u.nombre_completo,
                                      'valorAnterior', c.anterior, 'valorNuevo', c.nuevo)
            FROM (SELECT x.fecha, x.usuario_id,
                         CASE WHEN x.valor_anterior ~ '^[0-9]{1,9}$' THEN x.valor_anterior::integer END AS anterior,
                         CASE WHEN x.valor_nuevo ~ '^[0-9]{1,9}$' THEN x.valor_nuevo::integer END AS nuevo
                  FROM cfg.tipo_documento_cambio x
                  WHERE x.tipo_documento_id = p_tipo_documento_id AND x.campo = 'NUMERO_SIGUIENTE') c
            LEFT JOIN seg.usuario u ON u.usuario_id = c.usuario_id
            WHERE c.anterior <= z.desde AND c.nuevo > z.hasta
            ORDER BY c.fecha DESC
            LIMIT 1)
    FROM z
    ORDER BY z.desde
$$;

CREATE FUNCTION rep.fn_recibos(p_sucursal_id integer, p_anio integer, p_mes integer) RETURNS jsonb
LANGUAGE plpgsql STABLE AS $$
DECLARE
    v_desde   date := rep.fn_periodo_validar(p_anio, p_mes);
    v_hasta   date := (make_date(p_anio, p_mes, 1) + interval '1 month')::date - 1;
    v_tipos   jsonb;
    v_recibos jsonb;
    v_totales jsonb;
BEGIN
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'documentoId', d.documento_id, 'tipoDocumentoId', d.tipo_documento_id, 'fecha', d.fecha,
               'numero', d.numero, 'numeroDocumento', d.numero_documento, 'clienteNombre', d.cliente_nombre,
               'ingresos', CASE WHEN d.estado = 'VIGENTE' THEN d.exento + d.gravado_15 + d.gravado_18 ELSE 0 END,
               'isv', CASE WHEN d.estado = 'VIGENTE' THEN d.isv_15 + d.isv_18 ELSE 0 END,
               'total', CASE WHEN d.estado = 'VIGENTE' THEN d.total ELSE 0 END,
               'estado', d.estado, 'motivoAnulacion', d.motivo_anulacion, 'sucursal', s.nombre)
               ORDER BY d.tipo_documento_id, d.numero), '[]'::jsonb),
           jsonb_build_object(
               'emitidos', count(*), 'vigentes', count(*) FILTER (WHERE d.estado = 'VIGENTE'),
               'anulados', count(*) FILTER (WHERE d.estado = 'ANULADO'),
               'ingresos', coalesce(sum(d.exento + d.gravado_15 + d.gravado_18) FILTER (WHERE d.estado = 'VIGENTE'), 0),
               'isv', coalesce(sum(d.isv_15 + d.isv_18) FILTER (WHERE d.estado = 'VIGENTE'), 0),
               'total', coalesce(sum(d.total) FILTER (WHERE d.estado = 'VIGENTE'), 0))
      INTO v_recibos, v_totales
    FROM rep.fn_documentos(p_sucursal_id, v_desde, v_hasta, 'RECIBO') d
    JOIN cfg.sucursal s ON s.sucursal_id = d.sucursal_id;

    -- Un bloque por tipo de recibo (hoy uno solo, "Recibo interno"), aunque no tenga recibos en el mes.
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'tipoDocumentoId', t.tipo_documento_id, 'nombre', t.nombre, 'prefijo', t.prefijo,
               'primerNumero', r.primer, 'ultimoNumero', r.ultimo,
               'emitidos', coalesce(r.emitidos, 0), 'vigentes', coalesce(r.vigentes, 0), 'anulados', coalesce(r.anulados, 0),
               'ingresos', coalesce(r.ingresos, 0), 'isv', coalesce(r.isv, 0), 'total', coalesce(r.total, 0),
               'saltos', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                              'desde', z.desde, 'hasta', z.hasta, 'cantidad', z.hasta - z.desde + 1,
                              'coincideCambio', z.cambio IS NOT NULL, 'cambio', z.cambio) ORDER BY z.desde), '[]'::jsonb)
                          FROM rep.fn_recibo_saltos(t.tipo_documento_id, v_desde, v_hasta) z))
               ORDER BY t.tipo_documento_id), '[]'::jsonb)
      INTO v_tipos
    FROM cfg.tipo_documento t
    LEFT JOIN (SELECT d.tipo_documento_id,
                      (array_agg(d.numero_documento ORDER BY d.numero))[1] AS primer,
                      (array_agg(d.numero_documento ORDER BY d.numero DESC))[1] AS ultimo,
                      count(*) AS emitidos, count(*) FILTER (WHERE d.estado = 'VIGENTE') AS vigentes,
                      count(*) FILTER (WHERE d.estado = 'ANULADO') AS anulados,
                      sum(d.exento + d.gravado_15 + d.gravado_18) FILTER (WHERE d.estado = 'VIGENTE') AS ingresos,
                      sum(d.isv_15 + d.isv_18) FILTER (WHERE d.estado = 'VIGENTE') AS isv,
                      sum(d.total) FILTER (WHERE d.estado = 'VIGENTE') AS total
               FROM rep.fn_documentos(p_sucursal_id, v_desde, v_hasta, 'RECIBO') d
               GROUP BY d.tipo_documento_id) r ON r.tipo_documento_id = t.tipo_documento_id
    WHERE t.codigo = 'RECIBO';

    RETURN jsonb_build_object(
        'sucursal', rep.fn_sucursal_filtro(p_sucursal_id),
        'anio', p_anio, 'mes', p_mes, 'desde', v_desde, 'hasta', v_hasta,
        'tipos', v_tipos, 'recibos', v_recibos, 'totales', v_totales);
END
$$;

-- ---------- REP-06 Historial financiero del paciente ----------

-- Facturas y recibos (con sus pagos) e insumos (consumo interno) del paciente, con tope por lista. Los anulados se
-- muestran marcados y no suman en los totales.
CREATE FUNCTION rep.fn_historial_financiero(p_sucursal_id integer, p_paciente_id integer, p_desde date, p_hasta date,
                                            p_limite integer)
RETURNS jsonb
LANGUAGE plpgsql STABLE AS $$
DECLARE
    v_paciente  jsonb;
    v_docs      jsonb;
    v_docs_n    bigint;
    v_consumos  jsonb;
    v_cons_n    bigint;
    v_totales   jsonb;
    v_pagos     jsonb;
BEGIN
    PERFORM rep.fn_rango_validar(p_desde, p_hasta);
    SELECT jsonb_build_object('pacienteId', p.paciente_id, 'nombre', p.nombres || ' ' || p.apellidos,
                              'identificacion', pac.fn_identificacion_mostrar(p.tipo_identificacion, p.numero_identificacion),
                              'rtn', p.rtn)
      INTO v_paciente
    FROM pac.paciente p WHERE p.paciente_id = p_paciente_id;
    IF v_paciente IS NULL THEN
        PERFORM cfg.fn_error('51301', 'El paciente no existe.', 'NO_ENCONTRADO');
    END IF;

    SELECT count(*) INTO v_docs_n
    FROM rep.fn_documentos(p_sucursal_id, p_desde, p_hasta, NULL) d WHERE d.paciente_id = p_paciente_id;

    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'documentoId', d.documento_id, 'tipo', d.tipo, 'numeroDocumento', d.numero_documento, 'fecha', d.fecha,
               'sucursal', s.nombre, 'medico', cat.fn_medico_nombre_mostrar(m.titulo, m.nombre),
               'total', d.total, 'estado', d.estado, 'motivoAnulacion', d.motivo_anulacion,
               'pagos', (SELECT coalesce(jsonb_agg(jsonb_build_object('formaPago', f.nombre, 'monto', pg.monto)
                                                   ORDER BY pg.orden), '[]'::jsonb)
                         FROM fac.documento_pago pg JOIN cat.forma_pago f ON f.forma_pago_id = pg.forma_pago_id
                         WHERE pg.documento_id = d.documento_id))
               ORDER BY d.fecha DESC, d.documento_id DESC), '[]'::jsonb)
      INTO v_docs
    FROM (SELECT * FROM rep.fn_documentos(p_sucursal_id, p_desde, p_hasta, NULL) x
          WHERE x.paciente_id = p_paciente_id
          ORDER BY x.fecha DESC, x.documento_id DESC LIMIT p_limite) d
    JOIN cfg.sucursal s ON s.sucursal_id = d.sucursal_id
    LEFT JOIN cat.medico m ON m.medico_id = d.medico_id;

    SELECT count(*) INTO v_cons_n
    FROM egr.consumo c
    WHERE c.paciente_id = p_paciente_id AND (p_sucursal_id IS NULL OR c.sucursal_id = p_sucursal_id)
      AND c.fecha BETWEEN p_desde AND p_hasta;

    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'consumoId', c.consumo_id, 'fecha', c.fecha, 'sucursal', s.nombre, 'total', c.total, 'estado', c.estado,
               'motivoAnulacion', c.motivo_anulacion,
               'lineas', (SELECT coalesce(jsonb_agg(jsonb_build_object('articulo', a.nombre, 'cantidad', l.cantidad,
                                                                       'importe', l.importe) ORDER BY l.orden), '[]'::jsonb)
                          FROM egr.consumo_linea l JOIN cat.articulo a ON a.articulo_id = l.articulo_id
                          WHERE l.consumo_id = c.consumo_id))
               ORDER BY c.fecha DESC, c.consumo_id DESC), '[]'::jsonb)
      INTO v_consumos
    FROM (SELECT * FROM egr.consumo x
          WHERE x.paciente_id = p_paciente_id AND (p_sucursal_id IS NULL OR x.sucursal_id = p_sucursal_id)
            AND x.fecha BETWEEN p_desde AND p_hasta
          ORDER BY x.fecha DESC, x.consumo_id DESC LIMIT p_limite) c
    JOIN cfg.sucursal s ON s.sucursal_id = c.sucursal_id;

    SELECT coalesce(jsonb_agg(jsonb_build_object('formaPago', g.nombre, 'monto', g.monto) ORDER BY g.nombre), '[]'::jsonb)
      INTO v_pagos
    FROM (SELECT f.nombre, sum(pg.monto) AS monto
          FROM rep.fn_documentos(p_sucursal_id, p_desde, p_hasta, NULL) d
          JOIN fac.documento_pago pg ON pg.documento_id = d.documento_id
          JOIN cat.forma_pago f ON f.forma_pago_id = pg.forma_pago_id
          WHERE d.paciente_id = p_paciente_id AND d.estado = 'VIGENTE'
          GROUP BY f.nombre) g;

    SELECT jsonb_build_object(
               'documentos', count(*) FILTER (WHERE d.estado = 'VIGENTE'),
               'anulados', count(*) FILTER (WHERE d.estado = 'ANULADO'),
               'facturas', coalesce(sum(d.total) FILTER (WHERE d.estado = 'VIGENTE' AND d.tipo = 'FACTURA'), 0),
               'recibos', coalesce(sum(d.total) FILTER (WHERE d.estado = 'VIGENTE' AND d.tipo = 'RECIBO'), 0),
               'total', coalesce(sum(d.total) FILTER (WHERE d.estado = 'VIGENTE'), 0),
               'pagos', v_pagos,
               'insumos', (SELECT coalesce(sum(c.total), 0) FROM egr.consumo c
                           WHERE c.paciente_id = p_paciente_id AND c.estado = 'VIGENTE'
                             AND (p_sucursal_id IS NULL OR c.sucursal_id = p_sucursal_id)
                             AND c.fecha BETWEEN p_desde AND p_hasta))
      INTO v_totales
    FROM rep.fn_documentos(p_sucursal_id, p_desde, p_hasta, NULL) d
    WHERE d.paciente_id = p_paciente_id;

    RETURN jsonb_build_object(
        'sucursal', rep.fn_sucursal_filtro(p_sucursal_id),
        'desde', p_desde, 'hasta', p_hasta, 'paciente', v_paciente,
        'documentos', jsonb_build_object('items', v_docs, 'totalFilas', v_docs_n, 'limite', p_limite,
                                         'truncado', v_docs_n > p_limite),
        'consumos', jsonb_build_object('items', v_consumos, 'totalFilas', v_cons_n, 'limite', p_limite,
                                       'truncado', v_cons_n > p_limite),
        'totales', v_totales);
END
$$;

-- REP-06 · IMPRIMIR: hasta 5000 por lista y la impresión en la bitácora (solo ids y filtros).
CREATE FUNCTION rep.fn_historial_financiero_imprimir(p_sucursal_id integer, p_paciente_id integer, p_desde date,
                                                     p_hasta date, p_usuario_accion_id integer,
                                                     p_direccion_ip varchar)
RETURNS jsonb
LANGUAGE plpgsql AS $$
DECLARE
    v_reporte jsonb := rep.fn_historial_financiero(p_sucursal_id, p_paciente_id, p_desde, p_hasta, 5000);
BEGIN
    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'REP-06', 'IMPRIMIR', 'pac.paciente', p_paciente_id,
        jsonb_build_object('desde', p_desde, 'hasta', p_hasta, 'sucursalId', p_sucursal_id), p_direccion_ip);
    RETURN v_reporte;
END
$$;

-- ---------- Pantallas ----------

UPDATE seg.pantalla SET habilitada = true WHERE codigo IN ('REP-01', 'REP-02', 'REP-03', 'REP-04', 'REP-05', 'REP-06');
