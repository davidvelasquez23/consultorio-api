-- Fase 9B (revisión): limpieza de las pruebas de concurrencia de caja.
--
-- Autorizado por el usuario (2026-12-12), con estas condiciones:
--   - la protección se levanta solo con una variable de la propia transacción
--     (fac.limpiando_pruebas_concurrencia = 'si', puesta con set_config(..., true)), nunca de forma global;
--   - solo se permite BORRAR filas de cajas de una sucursal cuyo nombre empieza con "[CONCURRENCIA] " (la marca de
--     Concurrencia.Marca() en las pruebas); todo lo demás (UPDATE no permitido, TRUNCATE, otras sucursales) sigue
--     rechazado con 51660;
--   - la Fase 10 revisa este mecanismo antes de producción (docs/plan.md).
--
-- Ninguna función de la aplicación pone esa variable.

CREATE OR REPLACE FUNCTION fac.fn_caja_proteger()
RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    v_cierre    text[] := ARRAY['estado', 'fecha_cierre', 'usuario_cierre_id', 'observacion_cierre'];
    v_anulacion text[] := ARRAY['estado', 'motivo_anulacion', 'fecha_anulacion', 'usuario_anulacion_id'];
    v_sucursal  integer;
BEGIN
    -- Limpieza de las pruebas de concurrencia (V047): solo DELETE, solo con la variable de la transacción y solo en
    -- sucursales marcadas [CONCURRENCIA].
    IF TG_OP = 'DELETE' AND current_setting('fac.limpiando_pruebas_concurrencia', true) = 'si' THEN
        IF TG_TABLE_NAME = 'caja_sesion' THEN
            v_sucursal := OLD.sucursal_id;
        ELSE
            SELECT c.sucursal_id INTO v_sucursal FROM fac.caja_sesion c WHERE c.caja_sesion_id = OLD.caja_sesion_id;
        END IF;
        IF EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.sucursal_id = v_sucursal AND s.nombre LIKE '[CONCURRENCIA] %') THEN
            RETURN OLD;
        END IF;
    END IF;

    IF TG_OP = 'UPDATE' AND TG_TABLE_NAME = 'caja_sesion' THEN
        IF OLD.estado = 'ABIERTA' AND NEW.estado = 'CERRADA' AND (to_jsonb(NEW) - v_cierre) = (to_jsonb(OLD) - v_cierre) THEN
            RETURN NEW;
        END IF;
    END IF;
    IF TG_OP = 'UPDATE' AND TG_TABLE_NAME = 'caja_salida' THEN
        IF OLD.estado = 'VIGENTE' AND NEW.estado = 'ANULADA'
           AND (to_jsonb(NEW) - v_anulacion) = (to_jsonb(OLD) - v_anulacion) THEN
            RETURN NEW;
        END IF;
    END IF;
    PERFORM cfg.fn_error('51660', 'Las cajas, sus salidas y sus cuadres no se modifican ni se borran: las cajas se '
        || 'cierran y las salidas se anulan.');
    RETURN NULL;
END
$$;

COMMENT ON FUNCTION fac.fn_caja_proteger() IS
    'FAC-05: protege caja_sesion, caja_salida y caja_cierre_detalle (51660). Única excepción (V047): DELETE con '
    'fac.limpiando_pruebas_concurrencia = ''si'' en la transacción, solo en sucursales "[CONCURRENCIA] …" (pruebas). '
    'Revisar en la Fase 10.';
