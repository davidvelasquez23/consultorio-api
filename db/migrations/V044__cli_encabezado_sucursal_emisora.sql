-- Fase 9A (revisión del usuario, 2026-12-12): las impresiones clínicas muestran en el encabezado la dirección y el
-- teléfono de la sucursal donde se EMITIÓ el documento, no la de quien imprime:
--   IMP-04 (constancia e incapacidad): la sucursal guardada en la constancia;
--   IMP-01 (receta) e IMP-02 (atención): la sucursal de la atención;
--   IMP-03 (expediente): la sucursal de la sesión (abarca varias atenciones), sin cambios.
-- Facturas, reportes y demás impresiones siguen con la sucursal de la sesión (cli.fn_encabezado_impresion()).

-- Encabezado de una sucursal dada; sin dirección o teléfono propios, los del consultorio.
CREATE FUNCTION cli.fn_encabezado_impresion(p_sucursal_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
        'nombre', c.nombre,
        'direccion', coalesce(s.direccion, c.direccion),
        'telefonos', coalesce(s.telefono, c.telefonos),
        'correo', c.correo,
        'logo', CASE WHEN c.logo_login IS NULL THEN NULL
                     ELSE jsonb_build_object('tipoMime', c.logo_login_tipo_mime, 'base64', encode(c.logo_login, 'base64')) END,
        'colorPrimario', c.color_primario, 'colorSecundario', c.color_secundario)
    FROM cfg.consultorio c
    LEFT JOIN cfg.sucursal s ON s.sucursal_id = p_sucursal_id
    LIMIT 1
$$;

-- Sin parámetro: la sucursal de la sesión (igual que antes).
CREATE OR REPLACE FUNCTION cli.fn_encabezado_impresion()
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT cli.fn_encabezado_impresion(cfg.fn_sucursal_sesion())
$$;

-- IMP-01: la sucursal de la atención de la receta.
CREATE OR REPLACE FUNCTION cli.fn_receta_imprimir(p_id integer, p_usuario_accion_id integer, p_direccion_ip character varying)
RETURNS jsonb
LANGUAGE plpgsql
AS $$
DECLARE
    v_r cli.receta;
    v_a cli.atencion;
BEGIN
    SELECT * INTO v_r FROM cli.receta WHERE receta_id = p_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51424', 'La receta no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_r.estado = 'ANULADA' THEN
        PERFORM cfg.fn_error('51428', 'La receta está anulada: no se imprime.');
    END IF;
    SELECT * INTO v_a FROM cli.atencion WHERE atencion_id = v_r.atencion_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-03', 'IMPRIMIR', 'cli.receta', p_id,
        jsonb_build_object('numero', v_r.numero), p_direccion_ip);

    RETURN jsonb_build_object(
        'encabezado', cli.fn_encabezado_impresion(v_a.sucursal_id),
        'receta', jsonb_build_object('recetaId', v_r.receta_id, 'numero', v_r.numero, 'fecha', v_r.fecha,
                                     'atencionId', v_r.atencion_id, 'lineas', cli.fn_receta_lineas_json(v_r.receta_id)),
        'paciente', cli.fn_paciente_impresion(v_a.paciente_id),
        'medico', cli.fn_medico_impresion(v_a.medico_id, true));
END
$$;

-- IMP-02: la sucursal de la atención.
CREATE OR REPLACE FUNCTION cli.fn_atencion_imprimir(p_id integer, p_usuario_accion_id integer, p_direccion_ip character varying)
RETURNS jsonb
LANGUAGE plpgsql
AS $$
DECLARE
    v_paciente integer;
    v_medico   integer;
    v_sucursal integer;
BEGIN
    SELECT paciente_id, medico_id, sucursal_id INTO v_paciente, v_medico, v_sucursal FROM cli.atencion WHERE atencion_id = p_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51410', 'La atención no existe.', 'NO_ENCONTRADO');
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-02', 'IMPRIMIR', 'cli.atencion', p_id, NULL, p_direccion_ip);

    RETURN jsonb_build_object(
        'encabezado', cli.fn_encabezado_impresion(v_sucursal),
        'paciente', cli.fn_paciente_impresion(v_paciente),
        'alergias', cli.fn_alergias(v_paciente),
        'atencion', cli.fn_atencion_impresion(p_id),
        'medico', cli.fn_medico_impresion(v_medico, true),
        'recetas', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'numero', r.numero, 'estado', r.estado, 'motivoAnulacion', r.motivo_anulacion,
                       'lineas', CASE WHEN r.estado = 'VIGENTE' THEN cli.fn_receta_lineas_json(r.receta_id) ELSE '[]'::jsonb END)
                     ORDER BY r.numero), '[]'::jsonb)
            FROM cli.receta r WHERE r.atencion_id = p_id),
        'adjuntos', (
            SELECT coalesce(jsonb_agg(jsonb_build_object('nombreArchivo', d.nombre_archivo, 'tipoMime', d.tipo_mime,
                                                         'fecha', d.fecha_creacion) ORDER BY d.adjunto_id), '[]'::jsonb)
            FROM cli.adjunto d WHERE d.atencion_id = p_id AND d.estado = 'VIGENTE'));
END
$$;

-- IMP-04: la sucursal guardada en la constancia (donde se emitió).
CREATE OR REPLACE FUNCTION cli.fn_constancia_imprimir(p_id integer, p_usuario_accion_id integer, p_direccion_ip character varying)
RETURNS jsonb
LANGUAGE plpgsql
AS $$
DECLARE
    v_c cli.constancia;
    v_atencion_fecha timestamp;
BEGIN
    SELECT * INTO v_c FROM cli.constancia WHERE constancia_id = p_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51462', 'La constancia no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_c.estado = 'ANULADA' THEN
        PERFORM cfg.fn_error('51466', 'La constancia está anulada: no se imprime.');
    END IF;
    SELECT a.fecha INTO v_atencion_fecha FROM cli.atencion a WHERE a.atencion_id = v_c.atencion_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-02', 'IMPRIMIR', 'cli.constancia', p_id,
        jsonb_build_object('numero', v_c.numero, 'tipo', v_c.tipo), p_direccion_ip);

    RETURN jsonb_build_object(
        'encabezado', cli.fn_encabezado_impresion(v_c.sucursal_id),
        'constancia', jsonb_build_object(
            'constanciaId', v_c.constancia_id, 'numero', v_c.numero, 'tipo', v_c.tipo, 'fecha', v_c.fecha,
            'atencionId', v_c.atencion_id, 'atencionFecha', v_atencion_fecha, 'texto', v_c.texto,
            'diasReposo', v_c.dias_reposo, 'fechaInicio', v_c.fecha_inicio, 'fechaFin', v_c.fecha_fin),
        'paciente', cli.fn_paciente_impresion(v_c.paciente_id),
        'medico', cli.fn_medico_impresion(v_c.medico_id, true) || (
            SELECT jsonb_build_object('sello', CASE WHEN m.sello IS NOT NULL
                       THEN jsonb_build_object('tipoMime', m.sello_tipo_mime, 'base64', encode(m.sello, 'base64')) END)
            FROM cat.medico m WHERE m.medico_id = v_c.medico_id));
END
$$;
