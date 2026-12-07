-- V031: Fase 4C. Cambiar el estado de una sucursal ya no bloquea todas las sucursales.
--   V028 tomaba FOR UPDATE todas las sucursales para que dos desactivaciones simultáneas no dejaran el
--   sistema sin ninguna; eso esperaba (y podía entrar en deadlock) con cualquier operación en curso en otra
--   sucursal, que la tiene FOR SHARE. Ahora dos cambios de estado se ordenan con un candado de transacción
--   (pg_advisory_xact_lock) y solo se bloquea la sucursal que cambia, FOR UPDATE: espera a las operaciones
--   en curso en ella (nivel 2 del orden de bloqueos). La regla "no la última activa" se revisa después del
--   candado, con lo que ya confirmó el otro cambio.

CREATE OR REPLACE FUNCTION cfg.fn_sucursal_cambiar_estado(p_id integer, p_activo boolean, p_usuario_accion_id integer,
                                                          p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_s     cfg.sucursal;
    v_antes jsonb;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('cfg.fn_sucursal_cambiar_estado'));
    SELECT * INTO v_s FROM cfg.sucursal WHERE sucursal_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51136', 'La sucursal no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_s.activo = p_activo THEN
        RETURN;
    END IF;
    IF NOT p_activo AND NOT EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.activo AND s.sucursal_id <> p_id) THEN
        PERFORM cfg.fn_error('51138', 'Es la única sucursal activa: no se puede desactivar.');
    END IF;
    -- Fase 9: no se desactiva una sucursal con una caja abierta.

    v_antes := cfg.fn_sucursal_json(p_id);
    UPDATE cfg.sucursal
       SET activo = p_activo, fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE sucursal_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CFG-06', CASE WHEN p_activo THEN 'ACTIVAR' ELSE 'DESACTIVAR' END,
        'cfg.sucursal', p_id, jsonb_build_object('antes', v_antes, 'despues', cfg.fn_sucursal_json(p_id)), p_direccion_ip);
END
$$;
