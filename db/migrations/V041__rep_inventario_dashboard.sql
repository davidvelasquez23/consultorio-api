-- V041: Fase 8B. Reportes de inventario y consumo (REP-07 a REP-10) y dashboard (DSH-01). Especificación §4.9 y §4.10.
-- Decisiones del usuario (2026-12-11):
--   - REP-07: solo la existencia actual, sin los artículos en cero; las negativas aparte y sin valor. Incluye los
--     artículos inactivos con existencia distinta de cero (como INV-01); los que no controlan inventario no salen;
--   - REP-09: solo los consumos internos de EGR-02 (no las líneas no cobradas de facturas y recibos);
--   - REP-10: "consumidos" = consumo interno + líneas no cobradas; ranking de 10, 20 o 50 artículos (20 por omisión);
--   - DSH-01: de la sucursal de la sesión. Cada bloque según su permiso (lo decide la API): ingresos (REP-01 · VER),
--     citas del día (PAC-02 · VER), existencias bajo mínimo (INV-05 · VER) y CAI (FAC-01 · VER o CFG-02 · VER). Si el
--     usuario está ligado a un médico, las citas se pueden limitar a las suyas ("Solo mis citas", marcada por omisión).
-- Mismo filtro de sucursal que la Fase 8A (rep.fn_sucursal_resolver: NULL = todas). Solo lectura: sin bloqueos ni
-- bitácora. Valor al costo: existencia × costo promedio actual (global, en el artículo); movimientos y consumos, con el
-- costo guardado en su momento. Errores 51809–51811.

-- ---------- Índices de apoyo (filtro "Todas": por fecha sin sucursal) ----------

CREATE INDEX ix_movimiento_fecha ON inv.movimiento (fecha);
CREATE INDEX ix_consumo_fecha ON egr.consumo (fecha);

-- ---------- REP-07 Existencias valorizadas ----------

-- Existencias distintas de cero de la sucursal (NULL = todas, una fila por sucursal), con su valor al costo promedio.
-- Las negativas llevan valor NULL: salen aparte y no suman.
CREATE FUNCTION rep.fn_existencias_base(p_sucursal_id integer, p_categoria_articulo_id integer, p_texto varchar)
RETURNS TABLE (articulo_id integer, sucursal_id integer, sucursal varchar, codigo varchar, nombre varchar,
               presentacion varchar, categoria_articulo_id integer, categoria varchar, activo boolean, cantidad integer,
               costo_promedio numeric, valor numeric, item jsonb)
LANGUAGE sql STABLE AS $$
    SELECT x.*, jsonb_build_object('articuloId', x.articulo_id, 'codigo', x.codigo, 'nombre', x.nombre,
                                   'presentacion', x.presentacion, 'categoria', x.categoria, 'activo', x.activo,
                                   'cantidad', x.cantidad, 'costoPromedio', x.costo_promedio, 'valor', x.valor,
                                   'sucursal', x.sucursal)
    FROM (
    SELECT a.articulo_id, e.sucursal_id, s.nombre AS sucursal, a.codigo, a.nombre, a.presentacion,
           a.categoria_articulo_id, c.nombre AS categoria, a.activo, e.cantidad, a.costo_promedio,
           CASE WHEN e.cantidad > 0 THEN round(e.cantidad * a.costo_promedio, 2) END AS valor
    FROM inv.existencia e
    JOIN cat.articulo a ON a.articulo_id = e.articulo_id
    JOIN cat.categoria_articulo c ON c.categoria_articulo_id = a.categoria_articulo_id
    JOIN cfg.sucursal s ON s.sucursal_id = e.sucursal_id
    WHERE e.cantidad <> 0
      AND a.controla_inventario
      AND (p_sucursal_id IS NULL OR e.sucursal_id = p_sucursal_id)
      AND (p_categoria_articulo_id IS NULL OR a.categoria_articulo_id = p_categoria_articulo_id)
      AND cfg.fn_texto_contiene(coalesce(a.codigo, '') || ' ' || a.nombre || ' ' || coalesce(a.presentacion, ''), p_texto)
    ) x
$$;

-- REP-07: resumen, totales por categoría (solo las positivas), existencias positivas y negativas (cada lista con tope).
CREATE FUNCTION rep.fn_existencias_valorizadas(p_sucursal_id integer, p_categoria_articulo_id integer, p_texto varchar,
                                               p_limite integer)
RETURNS jsonb
LANGUAGE plpgsql STABLE AS $$
DECLARE
    v_resumen    jsonb;
    v_categorias jsonb;
    v_pos        jsonb;
    v_pos_n      bigint;
    v_neg        jsonb;
    v_neg_n      bigint;
BEGIN
    SELECT count(*) FILTER (WHERE b.cantidad > 0), count(*) FILTER (WHERE b.cantidad < 0),
           jsonb_build_object(
               'articulos', count(*) FILTER (WHERE b.cantidad > 0),
               'unidades', coalesce(sum(b.cantidad) FILTER (WHERE b.cantidad > 0), 0),
               'valor', coalesce(sum(b.valor), 0),
               'negativas', count(*) FILTER (WHERE b.cantidad < 0),
               'unidadesNegativas', coalesce(sum(b.cantidad) FILTER (WHERE b.cantidad < 0), 0))
      INTO v_pos_n, v_neg_n, v_resumen
    FROM rep.fn_existencias_base(p_sucursal_id, p_categoria_articulo_id, p_texto) b;

    SELECT coalesce(jsonb_agg(jsonb_build_object('categoria', g.categoria, 'articulos', g.articulos,
                                                 'unidades', g.unidades, 'valor', g.valor)
                              ORDER BY cfg.fn_texto_clave(g.categoria)), '[]'::jsonb)
      INTO v_categorias
    FROM (SELECT b.categoria, count(*) AS articulos, sum(b.cantidad) AS unidades, sum(b.valor) AS valor
          FROM rep.fn_existencias_base(p_sucursal_id, p_categoria_articulo_id, p_texto) b
          WHERE b.cantidad > 0
          GROUP BY b.categoria) g;

    SELECT coalesce(jsonb_agg(x.item ORDER BY x.orden), '[]'::jsonb)
      INTO v_pos
    FROM (SELECT b.*, row_number() OVER (ORDER BY cfg.fn_texto_clave(b.categoria), cfg.fn_texto_clave(b.nombre),
                                                  b.articulo_id, b.sucursal) AS orden
          FROM rep.fn_existencias_base(p_sucursal_id, p_categoria_articulo_id, p_texto) b
          WHERE b.cantidad > 0
          ORDER BY orden LIMIT p_limite) x;

    SELECT coalesce(jsonb_agg(x.item ORDER BY x.orden), '[]'::jsonb)
      INTO v_neg
    FROM (SELECT b.*, row_number() OVER (ORDER BY b.cantidad, cfg.fn_texto_clave(b.nombre), b.articulo_id,
                                                  b.sucursal) AS orden
          FROM rep.fn_existencias_base(p_sucursal_id, p_categoria_articulo_id, p_texto) b
          WHERE b.cantidad < 0
          ORDER BY orden LIMIT p_limite) x;

    RETURN jsonb_build_object(
        'sucursal', rep.fn_sucursal_filtro(p_sucursal_id),
        'categoria', (SELECT jsonb_build_object('categoriaArticuloId', c.categoria_articulo_id, 'nombre', c.nombre)
                      FROM cat.categoria_articulo c WHERE c.categoria_articulo_id = p_categoria_articulo_id),
        'texto', nullif(btrim(coalesce(p_texto, '')), ''),
        'resumen', v_resumen, 'categorias', v_categorias,
        'existencias', jsonb_build_object('items', v_pos, 'totalFilas', v_pos_n, 'limite', p_limite,
                                          'truncado', v_pos_n > p_limite),
        'negativas', jsonb_build_object('items', v_neg, 'totalFilas', v_neg_n, 'limite', p_limite,
                                        'truncado', v_neg_n > p_limite));
END
$$;

-- ---------- REP-08 Movimientos de inventario ----------

CREATE FUNCTION rep.fn_movimientos_base(p_sucursal_id integer, p_desde date, p_hasta date, p_tipo varchar,
                                        p_articulo_id integer)
RETURNS TABLE (movimiento_id bigint, fecha timestamp, sucursal varchar, articulo_id integer, codigo varchar,
               nombre varchar, presentacion varchar, tipo varchar, origen_tabla varchar, origen_id integer,
               cantidad integer, costo_unitario numeric, valor numeric, existencia_resultante integer, usuario varchar)
LANGUAGE sql STABLE AS $$
    SELECT m.movimiento_id, m.fecha, s.nombre, a.articulo_id, a.codigo, a.nombre, a.presentacion, m.tipo,
           m.origen_tabla, m.origen_id, m.cantidad, m.costo_unitario, round(abs(m.cantidad) * m.costo_unitario, 2),
           m.existencia_resultante, u.nombre_usuario
    FROM inv.movimiento m
    JOIN cat.articulo a ON a.articulo_id = m.articulo_id
    JOIN cfg.sucursal s ON s.sucursal_id = m.sucursal_id
    LEFT JOIN seg.usuario u ON u.usuario_id = m.usuario_id
    WHERE (p_sucursal_id IS NULL OR m.sucursal_id = p_sucursal_id)
      AND m.fecha >= p_desde AND m.fecha < p_hasta + 1
      AND (p_tipo IS NULL OR m.tipo = p_tipo)
      AND (p_articulo_id IS NULL OR m.articulo_id = p_articulo_id)
$$;

-- REP-08: por fecha, tipo y artículo. Resumen por tipo (todos los tipos, en orden fijo) y detalle cronológico con tope.
CREATE FUNCTION rep.fn_movimientos_inventario(p_sucursal_id integer, p_desde date, p_hasta date, p_tipo varchar,
                                              p_articulo_id integer, p_limite integer)
RETURNS jsonb
LANGUAGE plpgsql STABLE AS $$
DECLARE
    v_articulo jsonb;
    v_resumen  jsonb;
    v_tipos    jsonb;
    v_items    jsonb;
    v_total    bigint;
BEGIN
    PERFORM rep.fn_rango_validar(p_desde, p_hasta);
    IF p_tipo IS NOT NULL
       AND p_tipo NOT IN ('COMPRA', 'ANULA_COMPRA', 'VENTA', 'CONSUMO', 'AJUSTE', 'DEV_ANULACION') THEN
        PERFORM cfg.fn_error('51809', 'El tipo de movimiento no es válido.');
    END IF;
    IF p_articulo_id IS NOT NULL THEN
        SELECT jsonb_build_object('articuloId', a.articulo_id, 'codigo', a.codigo, 'nombre', a.nombre,
                                  'presentacion', a.presentacion)
          INTO v_articulo
        FROM cat.articulo a WHERE a.articulo_id = p_articulo_id;
        IF v_articulo IS NULL THEN
            PERFORM cfg.fn_error('51811', 'El artículo no existe.', 'NO_ENCONTRADO');
        END IF;
    END IF;

    SELECT count(*), jsonb_build_object(
               'movimientos', count(*),
               'entradas', coalesce(sum(b.cantidad) FILTER (WHERE b.cantidad > 0), 0),
               'salidas', coalesce(-sum(b.cantidad) FILTER (WHERE b.cantidad < 0), 0),
               'valorEntradas', coalesce(sum(b.valor) FILTER (WHERE b.cantidad > 0), 0),
               'valorSalidas', coalesce(sum(b.valor) FILTER (WHERE b.cantidad < 0), 0))
      INTO v_total, v_resumen
    FROM rep.fn_movimientos_base(p_sucursal_id, p_desde, p_hasta, p_tipo, p_articulo_id) b;

    SELECT jsonb_agg(jsonb_build_object('tipo', t.tipo, 'movimientos', coalesce(x.movimientos, 0),
                                        'entradas', coalesce(x.entradas, 0), 'salidas', coalesce(x.salidas, 0),
                                        'valor', coalesce(x.valor, 0)) ORDER BY t.orden)
      INTO v_tipos
    FROM (VALUES ('COMPRA', 1), ('ANULA_COMPRA', 2), ('VENTA', 3), ('CONSUMO', 4), ('AJUSTE', 5),
                 ('DEV_ANULACION', 6)) t(tipo, orden)
    LEFT JOIN (SELECT b.tipo, count(*) AS movimientos,
                      coalesce(sum(b.cantidad) FILTER (WHERE b.cantidad > 0), 0) AS entradas,
                      coalesce(-sum(b.cantidad) FILTER (WHERE b.cantidad < 0), 0) AS salidas,
                      sum(b.valor) AS valor
               FROM rep.fn_movimientos_base(p_sucursal_id, p_desde, p_hasta, p_tipo, p_articulo_id) b
               GROUP BY b.tipo) x ON x.tipo = t.tipo;

    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'movimientoId', x.movimiento_id, 'fecha', x.fecha, 'sucursal', x.sucursal, 'articuloId', x.articulo_id,
               'codigo', x.codigo, 'nombre', x.nombre, 'presentacion', x.presentacion, 'tipo', x.tipo,
               'documento', inv.fn_movimiento_documento(x.origen_tabla, x.origen_id),
               'entrada', CASE WHEN x.cantidad > 0 THEN x.cantidad END,
               'salida', CASE WHEN x.cantidad < 0 THEN -x.cantidad END,
               'costoUnitario', x.costo_unitario, 'valor', x.valor, 'existencia', x.existencia_resultante,
               'usuario', x.usuario) ORDER BY x.fecha, x.movimiento_id), '[]'::jsonb)
      INTO v_items
    FROM (SELECT * FROM rep.fn_movimientos_base(p_sucursal_id, p_desde, p_hasta, p_tipo, p_articulo_id) b
          ORDER BY b.fecha, b.movimiento_id LIMIT p_limite) x;

    RETURN jsonb_build_object(
        'sucursal', rep.fn_sucursal_filtro(p_sucursal_id),
        'desde', p_desde, 'hasta', p_hasta, 'tipo', p_tipo, 'articulo', v_articulo,
        'resumen', v_resumen, 'tipos', v_tipos,
        'detalle', jsonb_build_object('items', v_items, 'totalFilas', v_total, 'limite', p_limite,
                                      'truncado', v_total > p_limite));
END
$$;

-- ---------- REP-09 Consumo interno ----------

-- Líneas de los consumos internos (EGR-02) vigentes del rango. No incluye las líneas no cobradas de facturas y recibos.
CREATE FUNCTION rep.fn_consumos_base(p_sucursal_id integer, p_desde date, p_hasta date)
RETURNS TABLE (consumo_id integer, fecha date, sucursal varchar, paciente_id integer, paciente varchar,
               identificacion varchar, orden smallint, articulo_id integer, codigo varchar, nombre varchar,
               presentacion varchar, cantidad integer, costo_unitario numeric, importe numeric)
LANGUAGE sql STABLE AS $$
    SELECT c.consumo_id, c.fecha, s.nombre, c.paciente_id, (p.nombres || ' ' || p.apellidos)::varchar,
           pac.fn_identificacion_mostrar(p.tipo_identificacion, p.numero_identificacion),
           l.orden, a.articulo_id, a.codigo, a.nombre, a.presentacion, l.cantidad, l.costo_unitario, l.importe
    FROM egr.consumo c
    JOIN egr.consumo_linea l ON l.consumo_id = c.consumo_id
    JOIN cat.articulo a ON a.articulo_id = l.articulo_id
    JOIN cfg.sucursal s ON s.sucursal_id = c.sucursal_id
    LEFT JOIN pac.paciente p ON p.paciente_id = c.paciente_id
    WHERE c.estado = 'VIGENTE'
      AND (p_sucursal_id IS NULL OR c.sucursal_id = p_sucursal_id)
      AND c.fecha BETWEEN p_desde AND p_hasta
$$;

-- REP-09: agrupado por ARTICULO (de mayor a menor valor) o PACIENTE (por nombre, "Sin paciente" al final); detalle de
-- líneas con tope; los anulados, aparte como dato.
CREATE FUNCTION rep.fn_consumo_interno(p_sucursal_id integer, p_desde date, p_hasta date, p_agrupar varchar,
                                       p_limite integer)
RETURNS jsonb
LANGUAGE plpgsql STABLE AS $$
DECLARE
    v_resumen  jsonb;
    v_anulados jsonb;
    v_grupos   jsonb;
    v_items    jsonb;
    v_total    bigint;
BEGIN
    PERFORM rep.fn_rango_validar(p_desde, p_hasta);
    IF p_agrupar IS NULL OR p_agrupar NOT IN ('ARTICULO', 'PACIENTE') THEN
        PERFORM cfg.fn_error('51805', 'Elija cómo agrupar el reporte.');
    END IF;

    SELECT count(*), jsonb_build_object(
               'consumos', count(DISTINCT b.consumo_id),
               'lineas', count(*),
               'unidades', coalesce(sum(b.cantidad), 0),
               'valor', coalesce(sum(b.importe), 0))
      INTO v_total, v_resumen
    FROM rep.fn_consumos_base(p_sucursal_id, p_desde, p_hasta) b;

    SELECT jsonb_build_object('cantidad', count(*), 'total', coalesce(sum(c.total), 0))
      INTO v_anulados
    FROM egr.consumo c
    WHERE c.estado = 'ANULADO'
      AND (p_sucursal_id IS NULL OR c.sucursal_id = p_sucursal_id)
      AND c.fecha BETWEEN p_desde AND p_hasta;

    IF p_agrupar = 'ARTICULO' THEN
        SELECT coalesce(jsonb_agg(jsonb_build_object(
                   'clave', g.articulo_id::text, 'etiqueta', g.nombre, 'codigo', g.codigo,
                   'presentacion', g.presentacion, 'consumos', g.consumos, 'unidades', g.unidades, 'valor', g.valor)
                   ORDER BY g.valor DESC, cfg.fn_texto_clave(g.nombre), g.articulo_id), '[]'::jsonb)
          INTO v_grupos
        FROM (SELECT b.articulo_id, b.codigo, b.nombre, b.presentacion, count(DISTINCT b.consumo_id) AS consumos,
                     sum(b.cantidad) AS unidades, sum(b.importe) AS valor
              FROM rep.fn_consumos_base(p_sucursal_id, p_desde, p_hasta) b
              GROUP BY b.articulo_id, b.codigo, b.nombre, b.presentacion) g;
    ELSE
        SELECT coalesce(jsonb_agg(jsonb_build_object(
                   'clave', coalesce(g.paciente_id::text, ''), 'etiqueta', coalesce(g.paciente, 'Sin paciente'),
                   'identificacion', g.identificacion, 'consumos', g.consumos, 'unidades', g.unidades,
                   'valor', g.valor)
                   ORDER BY g.paciente_id IS NULL, cfg.fn_texto_clave(g.paciente), g.paciente_id), '[]'::jsonb)
          INTO v_grupos
        FROM (SELECT b.paciente_id, b.paciente, b.identificacion, count(DISTINCT b.consumo_id) AS consumos,
                     sum(b.cantidad) AS unidades, sum(b.importe) AS valor
              FROM rep.fn_consumos_base(p_sucursal_id, p_desde, p_hasta) b
              GROUP BY b.paciente_id, b.paciente, b.identificacion) g;
    END IF;

    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'consumoId', x.consumo_id, 'fecha', x.fecha, 'sucursal', x.sucursal, 'paciente', x.paciente,
               'articuloId', x.articulo_id, 'codigo', x.codigo, 'nombre', x.nombre, 'presentacion', x.presentacion,
               'cantidad', x.cantidad, 'costoUnitario', x.costo_unitario, 'importe', x.importe)
               ORDER BY x.fecha DESC, x.consumo_id DESC, x.orden), '[]'::jsonb)
      INTO v_items
    FROM (SELECT * FROM rep.fn_consumos_base(p_sucursal_id, p_desde, p_hasta) b
          ORDER BY b.fecha DESC, b.consumo_id DESC, b.orden LIMIT p_limite) x;

    RETURN jsonb_build_object(
        'sucursal', rep.fn_sucursal_filtro(p_sucursal_id),
        'desde', p_desde, 'hasta', p_hasta, 'agrupar', p_agrupar,
        'resumen', v_resumen, 'anulados', v_anulados, 'grupos', v_grupos,
        'detalle', jsonb_build_object('items', v_items, 'totalFilas', v_total, 'limite', p_limite,
                                      'truncado', v_total > p_limite));
END
$$;

-- ---------- REP-10 Artículos más vendidos y consumidos ----------

-- REP-10: dos rankings del rango. Vendidos: líneas cobradas de artículos en documentos vigentes (cantidad e ingresos
-- sin ISV). Consumidos: consumo interno vigente + líneas no cobradas de documentos vigentes (cantidad y valor al costo
-- guardado). p_top: 10, 20 o 50.
CREATE FUNCTION rep.fn_articulos_mas_movidos(p_sucursal_id integer, p_desde date, p_hasta date, p_top integer)
RETURNS jsonb
LANGUAGE plpgsql STABLE AS $$
DECLARE
    v_vendidos      jsonb;
    v_consumidos    jsonb;
    v_res_vendidos  jsonb;
    v_res_consumo   jsonb;
BEGIN
    PERFORM rep.fn_rango_validar(p_desde, p_hasta);
    IF p_top IS NULL OR p_top NOT IN (10, 20, 50) THEN
        PERFORM cfg.fn_error('51810', 'El ranking debe ser de 10, 20 o 50 artículos.');
    END IF;

    WITH v AS (
        SELECT l.articulo_id, sum(l.cantidad) AS cantidad, sum(l.importe) AS ingresos,
               count(DISTINCT d.documento_id) AS documentos
        FROM rep.fn_documentos(p_sucursal_id, p_desde, p_hasta, NULL) d
        JOIN fac.documento_linea l ON l.documento_id = d.documento_id
        WHERE d.estado = 'VIGENTE' AND l.articulo_id IS NOT NULL AND NOT l.no_cobrado
        GROUP BY l.articulo_id),
    r AS (SELECT v.*, a.codigo, a.nombre, a.presentacion,
                 row_number() OVER (ORDER BY v.cantidad DESC, v.ingresos DESC, cfg.fn_texto_clave(a.nombre),
                                             v.articulo_id) AS posicion
          FROM v JOIN cat.articulo a ON a.articulo_id = v.articulo_id)
    SELECT coalesce((SELECT jsonb_agg(jsonb_build_object(
                         'posicion', r.posicion, 'articuloId', r.articulo_id, 'codigo', r.codigo, 'nombre', r.nombre,
                         'presentacion', r.presentacion, 'cantidad', r.cantidad, 'ingresos', r.ingresos,
                         'documentos', r.documentos) ORDER BY r.posicion)
                     FROM r WHERE r.posicion <= p_top), '[]'::jsonb),
           jsonb_build_object('articulos', (SELECT count(*) FROM v),
                              'unidades', (SELECT coalesce(sum(v.cantidad), 0) FROM v),
                              'ingresos', (SELECT coalesce(sum(v.ingresos), 0) FROM v))
      INTO v_vendidos, v_res_vendidos;

    WITH lineas AS (
        SELECT b.articulo_id, b.cantidad, 0 AS no_cobrada, b.importe AS valor
        FROM rep.fn_consumos_base(p_sucursal_id, p_desde, p_hasta) b
        UNION ALL
        SELECT l.articulo_id, 0, l.cantidad, round(l.cantidad * l.costo_unitario, 2)
        FROM rep.fn_documentos(p_sucursal_id, p_desde, p_hasta, NULL) d
        JOIN fac.documento_linea l ON l.documento_id = d.documento_id
        WHERE d.estado = 'VIGENTE' AND l.articulo_id IS NOT NULL AND l.no_cobrado),
    c AS (
        SELECT x.articulo_id, sum(x.cantidad + x.no_cobrada) AS cantidad, sum(x.cantidad) AS cantidad_consumo,
               sum(x.no_cobrada) AS cantidad_no_cobrada, sum(x.valor) AS valor
        FROM lineas x GROUP BY x.articulo_id),
    r AS (SELECT c.*, a.codigo, a.nombre, a.presentacion,
                 row_number() OVER (ORDER BY c.cantidad DESC, c.valor DESC, cfg.fn_texto_clave(a.nombre),
                                             c.articulo_id) AS posicion
          FROM c JOIN cat.articulo a ON a.articulo_id = c.articulo_id)
    SELECT coalesce((SELECT jsonb_agg(jsonb_build_object(
                         'posicion', r.posicion, 'articuloId', r.articulo_id, 'codigo', r.codigo, 'nombre', r.nombre,
                         'presentacion', r.presentacion, 'cantidad', r.cantidad,
                         'cantidadConsumo', r.cantidad_consumo, 'cantidadNoCobrada', r.cantidad_no_cobrada,
                         'valor', r.valor) ORDER BY r.posicion)
                     FROM r WHERE r.posicion <= p_top), '[]'::jsonb),
           jsonb_build_object('articulos', (SELECT count(*) FROM c),
                              'unidades', (SELECT coalesce(sum(c.cantidad), 0) FROM c),
                              'valor', (SELECT coalesce(sum(c.valor), 0) FROM c))
      INTO v_consumidos, v_res_consumo;

    RETURN jsonb_build_object(
        'sucursal', rep.fn_sucursal_filtro(p_sucursal_id),
        'desde', p_desde, 'hasta', p_hasta, 'top', p_top,
        'vendidos', jsonb_build_object('resumen', v_res_vendidos, 'items', v_vendidos),
        'consumidos', jsonb_build_object('resumen', v_res_consumo, 'items', v_consumidos));
END
$$;

-- ---------- DSH-01 Dashboard ----------

-- Bloques de la sucursal de la sesión; los que el rol no puede ver llegan en NULL (la API decide con los permisos).
-- El CAI llega con sus datos crudos: el estado y las alertas los calcula la API con la misma regla de CFG-02 y FAC-01.
-- p_solo_mis_citas: si el usuario está ligado a un médico, solo las citas de ese médico.
CREATE FUNCTION rep.fn_dashboard(p_sucursal_id integer, p_usuario_id integer, p_ingresos boolean, p_citas boolean,
                                 p_existencias boolean, p_cai boolean, p_solo_mis_citas boolean, p_limite_citas integer,
                                 p_limite_existencias integer)
RETURNS jsonb
LANGUAGE plpgsql STABLE AS $$
DECLARE
    v_hoy         date := cfg.fn_ahora()::date;
    v_mes         date := date_trunc('month', cfg.fn_ahora())::date;
    v_medico_id   integer;
    v_filtro      integer;
    v_ingresos    jsonb;
    v_citas       jsonb;
    v_existencias jsonb;
    v_cai         jsonb;
BEGIN
    IF p_ingresos THEN
        SELECT jsonb_build_object(
                   'dia', jsonb_build_object(
                       'documentos', count(*) FILTER (WHERE d.fecha >= v_hoy),
                       'ingresos', coalesce(sum(d.exento + d.gravado_15 + d.gravado_18) FILTER (WHERE d.fecha >= v_hoy), 0),
                       'cobrado', coalesce(sum(d.total) FILTER (WHERE d.fecha >= v_hoy), 0)),
                   'mes', jsonb_build_object(
                       'documentos', count(*),
                       'ingresos', coalesce(sum(d.exento + d.gravado_15 + d.gravado_18), 0),
                       'cobrado', coalesce(sum(d.total), 0)),
                   'desde', v_mes, 'hasta', v_hoy)
          INTO v_ingresos
        FROM rep.fn_documentos(p_sucursal_id, v_mes, v_hoy, NULL) d
        WHERE d.estado = 'VIGENTE';
    END IF;

    IF p_citas THEN
        SELECT u.medico_id INTO v_medico_id FROM seg.usuario u WHERE u.usuario_id = p_usuario_id;
        v_filtro := CASE WHEN coalesce(p_solo_mis_citas, false) THEN v_medico_id END;
        SELECT jsonb_build_object(
                   'medicoUsuario', v_medico_id IS NOT NULL,
                   'soloMias', v_filtro IS NOT NULL,
                   'total', count(*),
                   'programadas', count(*) FILTER (WHERE c.estado = 'PROGRAMADA'),
                   'atendidas', count(*) FILTER (WHERE c.estado = 'ATENDIDA'),
                   'canceladas', count(*) FILTER (WHERE c.estado = 'CANCELADA'),
                   'items', coalesce((SELECT jsonb_agg(jsonb_build_object(
                                          'citaId', x.cita_id, 'inicio', x.inicio, 'fin', x.fin,
                                          'paciente', x.paciente_nombre, 'medico', x.medico_nombre,
                                          'motivo', x.motivo, 'estado', x.estado) ORDER BY x.inicio, x.medico_id, x.cita_id)
                                      FROM pac.fn_cita_listar(p_sucursal_id, v_hoy, v_hoy, v_filtro, NULL, NULL,
                                                              p_limite_citas) x), '[]'::jsonb),
                   'limite', p_limite_citas,
                   'truncado', count(*) > p_limite_citas)
          INTO v_citas
        FROM pac.cita c
        WHERE c.sucursal_id = p_sucursal_id
          AND c.inicio >= v_hoy AND c.inicio < v_hoy + 1
          AND (v_filtro IS NULL OR c.medico_id = v_filtro);
    END IF;

    IF p_existencias THEN
        SELECT jsonb_build_object(
                   'agotados', count(*) FILTER (WHERE x.estado = 'AGOTADO'),
                   'bajoMinimo', count(*) FILTER (WHERE x.estado = 'BAJO_MINIMO'),
                   'items', coalesce((SELECT jsonb_agg(jsonb_build_object(
                                          'articuloId', y.articulo_id, 'codigo', y.codigo, 'nombre', y.nombre,
                                          'presentacion', y.presentacion, 'existencia', y.existencia,
                                          'existenciaMinima', y.existencia_minima, 'estado', y.estado))
                                      FROM inv.fn_existencia_listar(p_sucursal_id, NULL, NULL, 'ALERTA',
                                                                    p_limite_existencias) y), '[]'::jsonb),
                   'limite', p_limite_existencias,
                   'truncado', count(*) > p_limite_existencias)
          INTO v_existencias
        FROM inv.fn_existencia_listar(p_sucursal_id, NULL, NULL, 'ALERTA', 2147483647) x;
    END IF;

    IF p_cai THEN
        SELECT jsonb_build_object(
                   'alertaDias', cfg.fn_parametro_valor('CAI_ALERTA_DIAS')::integer,
                   'alertaNumeros', cfg.fn_parametro_valor('CAI_ALERTA_NUMEROS')::integer,
                   'activo', (SELECT jsonb_build_object(
                                  'caiId', c.cai_id, 'numeroSiguiente', c.numero_siguiente, 'rangoFinal', c.rango_final,
                                  'fechaLimite', c.fecha_limite,
                                  'proximoNumero', cfg.fn_numero_sar(c.establecimiento, c.punto_emision, c.tipo,
                                                                     least(c.numero_siguiente, c.rango_final)))
                              FROM cfg.cai c
                              JOIN cfg.tipo_documento t ON t.tipo_documento_id = c.tipo_documento_id
                                                       AND t.codigo = 'FACTURA'
                              WHERE c.sucursal_id = p_sucursal_id AND c.activo))
          INTO v_cai;
    END IF;

    RETURN jsonb_build_object(
        'hoy', v_hoy,
        'sucursal', rep.fn_sucursal_filtro(p_sucursal_id),
        'ingresos', v_ingresos, 'citas', v_citas, 'existencias', v_existencias, 'cai', v_cai);
END
$$;

-- ---------- Pantallas ----------

UPDATE seg.pantalla SET habilitada = true WHERE codigo IN ('REP-07', 'REP-08', 'REP-09', 'REP-10', 'DSH-01');
