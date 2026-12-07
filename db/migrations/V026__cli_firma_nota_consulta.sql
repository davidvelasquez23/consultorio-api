-- Fase 4B (revisión del usuario): la nota de consulta (IMP-02) lleva la firma del médico igual que
-- la receta: la imagen si la tiene (si no, la pantalla pone una línea para firmar), con nombre y
-- colegiación. Se agrega 'medico' (con firma) al resultado; lo demás no cambia.

CREATE OR REPLACE FUNCTION cli.fn_atencion_imprimir(p_id integer, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS jsonb
LANGUAGE plpgsql
AS $$
DECLARE
    v_paciente integer;
    v_medico   integer;
BEGIN
    SELECT paciente_id, medico_id INTO v_paciente, v_medico FROM cli.atencion WHERE atencion_id = p_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51410', 'La atención no existe.', 'NO_ENCONTRADO');
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-02', 'IMPRIMIR', 'cli.atencion', p_id, NULL, p_direccion_ip);

    RETURN jsonb_build_object(
        'encabezado', cli.fn_encabezado_impresion(),
        'paciente', cli.fn_paciente_impresion(v_paciente),
        'alergias', cli.fn_alergias(v_paciente),
        'atencion', cli.fn_atencion_impresion(p_id),
        'medico', cli.fn_medico_impresion(v_medico, true));
END
$$;
