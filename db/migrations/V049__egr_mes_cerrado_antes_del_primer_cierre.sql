-- Fase 9C: la ayuda "mes cerrado" de EGR-01 sigue la misma regla que cfg.fn_periodo_verificar_abierto (V048).
-- Un mes está cerrado si su fila está CERRADO o si es anterior al primer mes con fila de cierre. Solo para mostrar:
-- las operaciones siguen validando con cfg.fn_periodo_verificar_abierto.

CREATE OR REPLACE FUNCTION egr.fn_mes_cerrado(p_fecha date)
RETURNS boolean
LANGUAGE sql
STABLE
AS $$
    SELECT EXISTS (SELECT 1 FROM cfg.cierre_mes c
                   WHERE c.anio = extract(year FROM p_fecha) AND c.mes = extract(month FROM p_fecha) AND c.estado = 'CERRADO')
        OR COALESCE(cfg.fn_periodo_clave(p_fecha) < (SELECT min(c.anio * 100 + c.mes) FROM cfg.cierre_mes c), false)
$$;

COMMENT ON FUNCTION egr.fn_mes_cerrado(date) IS
    'Ayuda de pantalla: el mes de la fecha está cerrado (fila CERRADO o anterior al primer cierre). Las operaciones usan cfg.fn_periodo_verificar_abierto.';
