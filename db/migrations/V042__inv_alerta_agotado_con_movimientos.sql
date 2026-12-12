-- V042: revisión de la Fase 8B. Decisión del usuario (2026-12-12): en INV-05 y en el bloque de existencias de DSH-01,
-- un artículo cuenta como "agotado" solo si alguna vez tuvo movimientos en esa sucursal. Los que nunca tuvieron
-- existencia ahí no aparecen como agotados. "Bajo mínimo" sigue igual.
-- Solo cambia el filtro ALERTA de inv.fn_existencia_listar (lo usan INV-05 y rep.fn_dashboard). El estado de cada
-- fila y los demás filtros (INV-01) no cambian. Misma firma: CREATE OR REPLACE.

CREATE OR REPLACE FUNCTION inv.fn_existencia_listar(p_sucursal_id integer, p_texto varchar, p_categoria_articulo_id integer,
                                                    p_estado varchar, p_limite integer, p_articulo_id integer DEFAULT NULL)
RETURNS TABLE (articulo_id integer, codigo varchar, nombre varchar, presentacion varchar, categoria_nombre varchar,
               activo boolean, existencia integer, existencia_minima integer, costo_promedio numeric, estado varchar,
               total_filas bigint)
LANGUAGE sql STABLE AS $$
    SELECT x.articulo_id, x.codigo, x.nombre, x.presentacion, x.categoria_nombre, x.activo, x.existencia,
           x.existencia_minima, x.costo_promedio, x.estado, count(*) OVER ()
    FROM (
        SELECT a.articulo_id, a.codigo, a.nombre, a.presentacion, c.nombre AS categoria_nombre, a.activo,
               coalesce(e.cantidad, 0) AS existencia, a.existencia_minima, a.costo_promedio,
               inv.fn_existencia_estado(coalesce(e.cantidad, 0), a.existencia_minima) AS estado
        FROM cat.articulo a
        JOIN cat.categoria_articulo c ON c.categoria_articulo_id = a.categoria_articulo_id
        LEFT JOIN inv.existencia e ON e.articulo_id = a.articulo_id AND e.sucursal_id = p_sucursal_id
        WHERE a.controla_inventario
          AND (a.activo OR coalesce(e.cantidad, 0) <> 0)
          AND (p_articulo_id IS NULL OR a.articulo_id = p_articulo_id)
          AND (p_categoria_articulo_id IS NULL OR a.categoria_articulo_id = p_categoria_articulo_id)
          AND cfg.fn_texto_contiene(coalesce(a.codigo, '') || ' ' || a.nombre || ' ' || coalesce(a.presentacion, ''), p_texto)
    ) x
    WHERE p_estado IS NULL
       OR x.estado = p_estado
       OR (p_estado = 'ALERTA' AND x.activo
           AND (x.estado = 'BAJO_MINIMO'
                OR (x.estado = 'AGOTADO'
                    AND EXISTS (SELECT 1 FROM inv.movimiento m
                                WHERE m.articulo_id = x.articulo_id AND m.sucursal_id = p_sucursal_id))))
    ORDER BY CASE WHEN p_estado = 'ALERTA' THEN CASE x.estado WHEN 'AGOTADO' THEN 0 ELSE 1 END END,
             cfg.fn_texto_clave(x.nombre), x.articulo_id
    LIMIT p_limite
$$;
