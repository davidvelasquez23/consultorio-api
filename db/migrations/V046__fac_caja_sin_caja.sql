-- V046: Fase 9B. Corrige fac.fn_caja_detalle (V045): los documentos sin caja que advierte el cuadre (decisión 7)
-- se buscaban del dueño en la misma sucursal de la caja, pero mientras su caja está abierta todo lo que emite en esa
-- sucursal queda ligado a ella: la lista salía siempre vacía. El caso real es el de la decisión 8: con la caja
-- abierta en una sucursal, el dueño emite sin caja en otra. Ahora son los documentos del dueño emitidos sin caja en
-- CUALQUIER sucursal entre la apertura y el cierre, con el nombre de su sucursal. Lo demás no cambia.

-- Detalle de la sesión: lo esperado (en vivo si está abierta; congelado si está cerrada), documentos, salidas y
-- documentos del dueño emitidos sin caja (en cualquier sucursal) mientras estuvo abierta. Solo el dueño o el
-- administrador.
CREATE OR REPLACE FUNCTION fac.fn_caja_detalle(p_sucursal_id integer, p_id integer, p_usuario_id integer)
RETURNS jsonb
LANGUAGE plpgsql
STABLE
AS $$
DECLARE
    v_c       fac.caja_sesion;
    v_admin   boolean := seg.fn_usuario_es_administrador(p_usuario_id);
    v_formas  jsonb;
    v_salidas numeric;
    v_ef      numeric;
BEGIN
    v_c := fac.fn_caja_obtener(p_sucursal_id, p_id, p_usuario_id);
    SELECT coalesce(sum(s.monto), 0) INTO v_salidas FROM fac.caja_salida s
    WHERE s.caja_sesion_id = p_id AND s.estado = 'VIGENTE';

    IF v_c.estado = 'ABIERTA' THEN
        SELECT jsonb_agg(jsonb_build_object('formaPagoId', e.forma_pago_id, 'formaPago', e.forma_pago,
                                            'esEfectivo', e.es_efectivo, 'esperado', e.esperado, 'contado', NULL,
                                            'diferencia', NULL) ORDER BY e.es_efectivo DESC, e.forma_pago)
          INTO v_formas FROM fac.fn_caja_esperado(p_id) e;
        v_ef := fac.fn_caja_efectivo_esperado(p_id);
    ELSE
        SELECT jsonb_agg(jsonb_build_object('formaPagoId', d.forma_pago_id, 'formaPago', f.nombre,
                                            'esEfectivo', f.es_efectivo, 'esperado', d.esperado, 'contado', d.contado,
                                            'diferencia', d.diferencia) ORDER BY f.es_efectivo DESC, f.nombre)
          INTO v_formas
        FROM fac.caja_cierre_detalle d JOIN cat.forma_pago f ON f.forma_pago_id = d.forma_pago_id
        WHERE d.caja_sesion_id = p_id;
        SELECT d.esperado INTO v_ef
        FROM fac.caja_cierre_detalle d JOIN cat.forma_pago f ON f.forma_pago_id = d.forma_pago_id AND f.es_efectivo
        WHERE d.caja_sesion_id = p_id;
    END IF;

    RETURN jsonb_build_object(
        'cajaSesionId', v_c.caja_sesion_id,
        'sucursal', (SELECT s.nombre FROM cfg.sucursal s WHERE s.sucursal_id = v_c.sucursal_id),
        'usuarioId', v_c.usuario_id,
        'usuarioNombre', (SELECT u.nombre_completo FROM seg.usuario u WHERE u.usuario_id = v_c.usuario_id),
        'fechaApertura', v_c.fecha_apertura, 'montoApertura', v_c.monto_apertura, 'estado', v_c.estado,
        'fechaCierre', v_c.fecha_cierre,
        'usuarioCierre', (SELECT u.nombre_completo FROM seg.usuario u WHERE u.usuario_id = v_c.usuario_cierre_id),
        'observacionCierre', v_c.observacion_cierre,
        'esPropia', v_c.usuario_id = p_usuario_id,
        'puedeCerrar', v_c.estado = 'ABIERTA' AND (v_c.usuario_id = p_usuario_id OR v_admin),
        'puedeRegistrarSalidas', v_c.estado = 'ABIERTA' AND v_c.usuario_id = p_usuario_id,
        'puedeAnularSalidas', v_c.estado = 'ABIERTA' AND (v_c.usuario_id = p_usuario_id OR v_admin),
        -- Efectivo: lo cobrado se deduce del esperado (congelado al cerrar), para que el cuadre no cambie después.
        'efectivo', jsonb_build_object('apertura', v_c.monto_apertura, 'cobrado', v_ef - v_c.monto_apertura + v_salidas,
                                       'salidas', v_salidas, 'esperado', v_ef),
        'formas', coalesce(v_formas, '[]'::jsonb),
        'documentos', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'documentoId', d.documento_id, 'tipo', d.tipo, 'numeroDocumento', d.numero_documento,
                       'fecha', d.fecha, 'clienteNombre', d.cliente_nombre, 'total', d.total, 'estado', d.estado,
                       'efectivo', (SELECT coalesce(sum(x.monto), 0) FROM fac.documento_pago x
                                    JOIN cat.forma_pago f ON f.forma_pago_id = x.forma_pago_id AND f.es_efectivo
                                    WHERE x.documento_id = d.documento_id))
                     ORDER BY d.fecha, d.documento_id), '[]'::jsonb)
            FROM fac.documento d WHERE d.caja_sesion_id = p_id),
        'salidas', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'cajaSalidaId', s.caja_salida_id, 'tipo', s.tipo, 'fecha', s.fecha, 'monto', s.monto,
                       'concepto', s.concepto, 'estado', s.estado, 'motivoAnulacion', s.motivo_anulacion,
                       'documento', (SELECT fac.fn_documento_nombre(d.tipo, d.numero_documento)
                                     FROM fac.documento d WHERE d.documento_id = s.documento_id),
                       'egresoId', e.egreso_id, 'egresoEstado', e.estado, 'categoria', g.nombre)
                     ORDER BY s.fecha, s.caja_salida_id), '[]'::jsonb)
            FROM fac.caja_salida s
            LEFT JOIN egr.egreso e ON e.caja_salida_id = s.caja_salida_id
            LEFT JOIN cat.categoria_gasto g ON g.categoria_gasto_id = e.categoria_gasto_id
            WHERE s.caja_sesion_id = p_id),
        'sinCaja', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'documentoId', d.documento_id, 'tipo', d.tipo, 'numeroDocumento', d.numero_documento,
                       'fecha', d.fecha, 'clienteNombre', d.cliente_nombre, 'total', d.total, 'estado', d.estado,
                       'sucursal', su.nombre)
                     ORDER BY d.fecha, d.documento_id), '[]'::jsonb)
            FROM fac.documento d JOIN cfg.sucursal su ON su.sucursal_id = d.sucursal_id
            WHERE d.caja_sesion_id IS NULL AND d.usuario_creacion_id = v_c.usuario_id
              AND d.fecha >= v_c.fecha_apertura AND d.fecha <= coalesce(v_c.fecha_cierre, cfg.fn_ahora())));
END
$$;
