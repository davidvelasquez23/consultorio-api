-- Dashboard (DSH-01 e Inicio): indicadores con comparación contra el período anterior y tres gráficas.
--
-- REP-03 tenía su única consulta agrupada por mes (rep.fn_utilidad_filas). Esa consulta pasa a rep.fn_utilidad_dias,
-- por día, y rep.fn_utilidad_filas ahora la suma por mes: REP-03 y la foto del cierre dan lo mismo, y el dashboard usa
-- el mismo cálculo. Las cifras salen siempre de rep.fn_utilidad_cifras.
--
-- Decisiones del usuario (2026-12-12): semana de lunes a domingo; se compara el mismo tramo del período anterior; hoy se
-- compara hasta la hora actual contra ayer hasta la misma hora, menos los gastos, que no guardan hora (ayer completo);
-- los pacientes nuevos son de todo el consultorio (el paciente no tiene sucursal). Error 51812.

CREATE INDEX ix_atencion_sucursal_fecha ON cli.atencion (sucursal_id, fecha);
CREATE INDEX ix_paciente_fecha_creacion ON pac.paciente (fecha_creacion);

-- ---------- REP-03: la única consulta, ahora por día ----------

-- p_corte: si se indica, solo los documentos emitidos hasta esa hora de cada día. Los egresos no guardan hora: van
-- siempre completos.
CREATE FUNCTION rep.fn_utilidad_dias(p_desde date, p_hasta date, p_corte time DEFAULT NULL)
RETURNS TABLE (dia date, sucursal_id integer, documentos bigint, ingresos_facturas numeric, ingresos_recibos numeric,
               isv_facturas numeric, isv_recibos numeric, gastos_manuales numeric, compras numeric,
               consumo_interno numeric, insumos_no_cobrados numeric)
LANGUAGE sql STABLE AS $$
    WITH ing AS (
        SELECT d.fecha::date AS dia, d.sucursal_id, count(*) AS documentos,
               coalesce(sum(d.exento + d.gravado_15 + d.gravado_18) FILTER (WHERE d.tipo = 'FACTURA'), 0) AS ingresos_facturas,
               coalesce(sum(d.exento + d.gravado_15 + d.gravado_18) FILTER (WHERE d.tipo = 'RECIBO'), 0) AS ingresos_recibos,
               coalesce(sum(d.isv_15 + d.isv_18) FILTER (WHERE d.tipo = 'FACTURA'), 0) AS isv_facturas,
               coalesce(sum(d.isv_15 + d.isv_18) FILTER (WHERE d.tipo = 'RECIBO'), 0) AS isv_recibos
        FROM fac.documento d
        WHERE d.estado = 'VIGENTE' AND d.fecha >= p_desde AND d.fecha < p_hasta + 1
          AND (p_corte IS NULL OR d.fecha::time <= p_corte)
        GROUP BY 1, 2),
    gas AS (
        SELECT e.fecha AS dia, e.sucursal_id,
               coalesce(sum(e.monto) FILTER (WHERE e.origen = 'MANUAL'), 0) AS gastos_manuales,
               coalesce(sum(e.monto) FILTER (WHERE e.origen = 'COMPRA'), 0) AS compras,
               coalesce(sum(e.monto) FILTER (WHERE e.origen = 'CONSUMO'), 0) AS consumo_interno,
               coalesce(sum(e.monto) FILTER (WHERE e.origen = 'DOCUMENTO'), 0) AS insumos_no_cobrados
        FROM egr.egreso e
        WHERE e.estado = 'VIGENTE' AND e.fecha BETWEEN p_desde AND p_hasta
        GROUP BY 1, 2)
    SELECT coalesce(i.dia, g.dia), coalesce(i.sucursal_id, g.sucursal_id), coalesce(i.documentos, 0),
           coalesce(i.ingresos_facturas, 0), coalesce(i.ingresos_recibos, 0), coalesce(i.isv_facturas, 0),
           coalesce(i.isv_recibos, 0), coalesce(g.gastos_manuales, 0), coalesce(g.compras, 0),
           coalesce(g.consumo_interno, 0), coalesce(g.insumos_no_cobrados, 0)
    FROM ing i
    FULL JOIN gas g ON g.dia = i.dia AND g.sucursal_id = i.sucursal_id
$$;

-- Misma firma y mismo resultado que en V040: una fila por mes y sucursal.
CREATE OR REPLACE FUNCTION rep.fn_utilidad_filas(p_desde date, p_hasta date)
RETURNS TABLE (mes date, sucursal_id integer, documentos bigint, ingresos_facturas numeric, ingresos_recibos numeric,
               isv_facturas numeric, isv_recibos numeric, gastos_manuales numeric, compras numeric,
               consumo_interno numeric, insumos_no_cobrados numeric)
LANGUAGE sql STABLE AS $$
    SELECT date_trunc('month', x.dia)::date, x.sucursal_id, sum(x.documentos)::bigint, sum(x.ingresos_facturas),
           sum(x.ingresos_recibos), sum(x.isv_facturas), sum(x.isv_recibos), sum(x.gastos_manuales), sum(x.compras),
           sum(x.consumo_interno), sum(x.insumos_no_cobrados)
    FROM rep.fn_utilidad_dias(p_desde, p_hasta) x
    GROUP BY 1, 2
$$;

-- ---------- Piezas del dashboard ----------

-- {documentos, ingresos, gastos, utilidad} de un rango (NULL = todas las sucursales). gastos = manuales + compras.
CREATE FUNCTION rep.fn_dashboard_cifras(p_sucursal_id integer, p_desde date, p_hasta date, p_corte time DEFAULT NULL)
RETURNS jsonb
LANGUAGE sql STABLE AS $$
    SELECT jsonb_build_object(
               'documentos', c.j -> 'documentos',
               'ingresos', c.j -> 'ingresos',
               'gastos', (c.j ->> 'gastosManuales')::numeric + (c.j ->> 'compras')::numeric,
               'utilidad', c.j -> 'utilidad')
    FROM (SELECT rep.fn_utilidad_cifras(sum(x.documentos)::bigint, sum(x.ingresos_facturas), sum(x.ingresos_recibos),
                                        sum(x.isv_facturas), sum(x.isv_recibos), sum(x.gastos_manuales), sum(x.compras),
                                        sum(x.consumo_interno), sum(x.insumos_no_cobrados)) AS j
          FROM rep.fn_utilidad_dias(p_desde, p_hasta, p_corte) x
          WHERE p_sucursal_id IS NULL OR x.sucursal_id = p_sucursal_id) c
$$;

-- Personas distintas atendidas en el rango; con p_corte, solo hasta esa hora de cada día.
CREATE FUNCTION rep.fn_dashboard_atendidos(p_sucursal_id integer, p_desde date, p_hasta date, p_corte time DEFAULT NULL)
RETURNS integer
LANGUAGE sql STABLE AS $$
    SELECT count(DISTINCT a.paciente_id)::integer
    FROM cli.atencion a
    WHERE (p_sucursal_id IS NULL OR a.sucursal_id = p_sucursal_id)
      AND a.fecha >= p_desde AND a.fecha < p_hasta + 1
      AND (p_corte IS NULL OR a.fecha::time <= p_corte)
$$;

-- Los períodos de una gráfica, con el actual hasta hoy: 30 días, 12 semanas (de lunes a domingo) o 12 meses.
CREATE FUNCTION rep.fn_dashboard_periodos(p_periodo varchar, p_hoy date) RETURNS TABLE (desde date, hasta date)
LANGUAGE plpgsql STABLE AS $$
BEGIN
    IF p_periodo = 'DIA' THEN
        RETURN QUERY SELECT p_hoy - g, p_hoy - g FROM generate_series(29, 0, -1) g;
    ELSIF p_periodo = 'SEMANA' THEN
        RETURN QUERY
            SELECT s.ini, least(s.ini + 6, p_hoy)
            FROM (SELECT date_trunc('week', p_hoy::timestamp)::date - 7 * g AS ini FROM generate_series(11, 0, -1) g) s;
    ELSIF p_periodo = 'MES' THEN
        RETURN QUERY
            SELECT m.ini, least((m.ini + interval '1 month')::date - 1, p_hoy)
            FROM (SELECT (date_trunc('month', p_hoy::timestamp) - make_interval(months => g))::date AS ini
                  FROM generate_series(11, 0, -1) g) m;
    ELSE
        PERFORM cfg.fn_error('51812', 'Elija ver la gráfica por día, semana o mes.');
    END IF;
END
$$;

-- ---------- Indicadores ----------

-- Día, semana y mes hasta hoy, contra el mismo tramo del período anterior. Cada indicador en NULL si el rol no puede
-- verlo. p_ahora existe para las pruebas: la API no lo manda.
CREATE FUNCTION rep.fn_dashboard_indicadores(p_sucursal_id integer, p_pacientes boolean, p_ingresos boolean,
                                             p_utilidad boolean, p_ahora timestamp DEFAULT cfg.fn_ahora())
RETURNS jsonb
LANGUAGE sql STABLE AS $$
    WITH h AS (SELECT p_ahora::date AS hoy, date_trunc('week', p_ahora)::date AS lunes,
                      date_trunc('month', p_ahora)::date AS mes),
    r AS (SELECT 'dia' AS periodo, h.hoy AS desde, h.hoy AS hasta, h.hoy - 1 AS desde_ant, h.hoy - 1 AS hasta_ant,
                 p_ahora::time AS corte FROM h
          UNION ALL
          SELECT 'semana', h.lunes, h.hoy, h.lunes - 7, h.hoy - 7, NULL FROM h
          UNION ALL
          -- El mismo día del mes anterior o, si no existe (31 contra un mes de 30), su último día
          SELECT 'mes', h.mes, h.hoy, (h.mes - interval '1 month')::date, (h.hoy - interval '1 month')::date, NULL FROM h),
    c AS (SELECT r.*,
                 CASE WHEN p_ingresos OR p_utilidad
                      THEN rep.fn_dashboard_cifras(p_sucursal_id, r.desde, r.hasta, r.corte) END AS act,
                 CASE WHEN p_ingresos OR p_utilidad
                      THEN rep.fn_dashboard_cifras(p_sucursal_id, r.desde_ant, r.hasta_ant, r.corte) END AS ant
          FROM r)
    SELECT jsonb_build_object(
        'hoy', p_ahora::date, 'hora', to_char(p_ahora, 'HH24:MI'),
        'sucursal', rep.fn_sucursal_filtro(p_sucursal_id),
        'periodos', jsonb_object_agg(c.periodo, jsonb_build_object(
            'desde', c.desde, 'hasta', c.hasta, 'desdeAnterior', c.desde_ant, 'hastaAnterior', c.hasta_ant,
            'pacientes', CASE WHEN p_pacientes THEN jsonb_build_object(
                'actual', rep.fn_dashboard_atendidos(p_sucursal_id, c.desde, c.hasta, c.corte),
                'anterior', rep.fn_dashboard_atendidos(p_sucursal_id, c.desde_ant, c.hasta_ant, c.corte)) END,
            'ingresos', CASE WHEN p_ingresos THEN jsonb_build_object(
                'actual', c.act -> 'ingresos', 'anterior', c.ant -> 'ingresos', 'documentos', c.act -> 'documentos') END,
            'gastos', CASE WHEN p_utilidad THEN jsonb_build_object(
                'actual', c.act -> 'gastos', 'anterior', c.ant -> 'gastos') END,
            'utilidad', CASE WHEN p_utilidad THEN jsonb_build_object(
                'actual', c.act -> 'utilidad', 'anterior', c.ant -> 'utilidad') END)))
    FROM c
$$;

-- ---------- Gráficas ----------

-- Atenciones de la sucursal por período y pacientes registrados en todo el consultorio.
CREATE FUNCTION rep.fn_dashboard_pacientes(p_sucursal_id integer, p_periodo varchar, p_ahora timestamp DEFAULT cfg.fn_ahora())
RETURNS jsonb
LANGUAGE sql STABLE AS $$
    SELECT jsonb_build_object(
        'periodo', p_periodo, 'sucursal', rep.fn_sucursal_filtro(p_sucursal_id),
        'items', jsonb_agg(jsonb_build_object(
            'desde', p.desde, 'hasta', p.hasta,
            'atenciones', (SELECT count(*) FROM cli.atencion a
                           WHERE (p_sucursal_id IS NULL OR a.sucursal_id = p_sucursal_id)
                             AND a.fecha >= p.desde AND a.fecha < p.hasta + 1),
            'nuevos', (SELECT count(*) FROM pac.paciente x
                       WHERE x.fecha_creacion >= p.desde AND x.fecha_creacion < p.hasta + 1)) ORDER BY p.desde))
    FROM rep.fn_dashboard_periodos(p_periodo, p_ahora::date) p
$$;

-- Ingresos por período (REP-01); con p_gastos (REP-03), también los gastos y la utilidad.
CREATE FUNCTION rep.fn_dashboard_ingresos(p_sucursal_id integer, p_periodo varchar, p_gastos boolean,
                                          p_ahora timestamp DEFAULT cfg.fn_ahora())
RETURNS jsonb
LANGUAGE sql STABLE AS $$
    SELECT jsonb_build_object(
        'periodo', p_periodo, 'sucursal', rep.fn_sucursal_filtro(p_sucursal_id),
        'items', jsonb_agg(jsonb_build_object('desde', p.desde, 'hasta', p.hasta)
                           || CASE WHEN p_gastos THEN c.j ELSE c.j - 'gastos' - 'utilidad' END ORDER BY p.desde))
    FROM rep.fn_dashboard_periodos(p_periodo, p_ahora::date) p
    CROSS JOIN LATERAL (SELECT rep.fn_dashboard_cifras(p_sucursal_id, p.desde, p.hasta) AS j) c
$$;
