-- V024: CLI-05 Historial e impresiones IMP-01 a IMP-03 (especificación §4.5; decisiones F4B-6 a F4B-8, F4B-12).
--   - Historial: línea de tiempo del paciente. En la Fase 4: consultas y recetas; las fases 6, 7 y 9
--     agregan facturas, pagos, insumos, notas y constancias a esta misma función.
--   - Impresiones: cada función arma los datos (encabezado del consultorio con el logo del login y
--     sus colores, sin montos) y registra la impresión en la bitácora en la misma transacción.
-- Errores 514xx.

-- Encabezado de las impresiones clínicas: nombre, datos de contacto, logo del login y colores.
CREATE FUNCTION cli.fn_encabezado_impresion()
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
        'nombre', c.nombre, 'direccion', c.direccion, 'telefonos', c.telefonos, 'correo', c.correo,
        'logo', CASE WHEN c.logo_login IS NULL THEN NULL
                     ELSE jsonb_build_object('tipoMime', c.logo_login_tipo_mime, 'base64', encode(c.logo_login, 'base64')) END,
        'colorPrimario', c.color_primario, 'colorSecundario', c.color_secundario)
    FROM cfg.consultorio c
    LIMIT 1
$$;

-- Paciente para las impresiones (sin RTN: es dato de facturación).
CREATE FUNCTION cli.fn_paciente_impresion(p_paciente_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
        'pacienteId', p.paciente_id, 'nombre', p.nombres || ' ' || p.apellidos,
        'identificacion', pac.fn_identificacion_mostrar(p.tipo_identificacion, p.numero_identificacion),
        'tipoIdentificacion', p.tipo_identificacion, 'fechaNacimiento', p.fecha_nacimiento, 'sexo', p.sexo,
        'tipoSangre', p.tipo_sangre, 'telefono', p.telefono, 'direccion', p.direccion)
    FROM pac.paciente p
    WHERE p.paciente_id = p_paciente_id
$$;

-- Médico para las impresiones; con p_firma, la imagen de su firma si la tiene (F4B-7).
CREATE FUNCTION cli.fn_medico_impresion(p_medico_id integer, p_firma boolean)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
        'medicoId', m.medico_id, 'nombre', cat.fn_medico_nombre_mostrar(m.titulo, m.nombre),
        'especialidad', m.especialidad, 'numeroColegiacion', m.numero_colegiacion,
        'firma', CASE WHEN p_firma AND m.firma IS NOT NULL
                      THEN jsonb_build_object('tipoMime', m.firma_tipo_mime, 'base64', encode(m.firma, 'base64')) END)
    FROM cat.medico m
    WHERE m.medico_id = p_medico_id
$$;

-- Alergias vigentes del paciente (texto para la alerta y las impresiones).
CREATE FUNCTION cli.fn_alergias(p_paciente_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object('descripcion', a.descripcion, 'notas', a.notas) ORDER BY a.antecedente_id),
                    '[]'::jsonb)
    FROM cli.antecedente a
    WHERE a.paciente_id = p_paciente_id AND a.tipo = 'ALERGIA' AND a.vigente
$$;

-- Atención completa para imprimir (IMP-02 y dentro de IMP-03).
CREATE FUNCTION cli.fn_atencion_impresion(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
        'atencionId', a.atencion_id, 'fecha', a.fecha, 'medico', cli.fn_medico_impresion(a.medico_id, false),
        'motivo', a.motivo, 'signos', cli.fn_atencion_signos(a.atencion_id), 'examen', a.examen,
        'diagnostico', a.diagnostico, 'tratamiento', a.tratamiento,
        -- Fase 9: notas aclaratorias de la atención
        'notas', '[]'::jsonb)
    FROM cli.atencion a
    WHERE a.atencion_id = p_id
$$;

-- ---------------------------------------------------------------------------
-- CLI-05 Historial
-- ---------------------------------------------------------------------------

-- Línea de tiempo del paciente entre dos fechas (incluidas), de lo más reciente a lo más antiguo.
-- tipo: ATENCION | RECETA (las fases 6, 7 y 9 agregan los demás).
CREATE FUNCTION cli.fn_historial_listar(p_paciente_id integer, p_desde date, p_hasta date, p_limite integer)
RETURNS TABLE (
    fecha         timestamp,
    tipo          varchar,
    referencia_id integer,
    titulo        varchar,
    detalle       varchar,
    medico_nombre varchar,
    estado        varchar,
    total_filas   bigint
)
LANGUAGE sql
STABLE
AS $$
    WITH eventos AS (
        SELECT a.fecha, 'ATENCION'::varchar AS tipo, a.atencion_id AS referencia_id, a.motivo AS titulo,
               a.diagnostico AS detalle, cat.fn_medico_nombre_mostrar(m.titulo, m.nombre) AS medico_nombre,
               NULL::varchar AS estado
        FROM cli.atencion a
        JOIN cat.medico m ON m.medico_id = a.medico_id
        WHERE a.paciente_id = p_paciente_id
        UNION ALL
        SELECT r.fecha, 'RECETA', r.receta_id, ('Receta n.º ' || r.numero)::varchar,
               (SELECT string_agg(l.medicamento, ', ' ORDER BY l.orden) FROM cli.receta_linea l WHERE l.receta_id = r.receta_id)::varchar,
               cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), r.estado
        FROM cli.receta r
        JOIN cli.atencion a ON a.atencion_id = r.atencion_id
        JOIN cat.medico m ON m.medico_id = a.medico_id
        WHERE a.paciente_id = p_paciente_id
    )
    SELECT e.fecha, e.tipo, e.referencia_id, e.titulo, e.detalle, e.medico_nombre, e.estado, count(*) OVER ()
    FROM eventos e
    WHERE e.fecha::date BETWEEN p_desde AND p_hasta
    ORDER BY e.fecha DESC, e.tipo, e.referencia_id DESC
    LIMIT p_limite
$$;

-- ---------------------------------------------------------------------------
-- Impresiones (cada una queda en la bitácora con la acción IMPRIMIR)
-- ---------------------------------------------------------------------------

-- IMP-01 Receta (CLI-03 · IMPRIMIR). Una receta anulada no se imprime (51428).
CREATE FUNCTION cli.fn_receta_imprimir(p_id integer, p_usuario_accion_id integer, p_direccion_ip varchar)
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
        'encabezado', cli.fn_encabezado_impresion(),
        'receta', jsonb_build_object('recetaId', v_r.receta_id, 'numero', v_r.numero, 'fecha', v_r.fecha,
                                     'atencionId', v_r.atencion_id, 'lineas', cli.fn_receta_lineas_json(v_r.receta_id)),
        'paciente', cli.fn_paciente_impresion(v_a.paciente_id),
        'medico', cli.fn_medico_impresion(v_a.medico_id, true));
END
$$;

-- IMP-02 Nota de consulta con sus notas aclaratorias (CLI-02 · IMPRIMIR).
CREATE FUNCTION cli.fn_atencion_imprimir(p_id integer, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS jsonb
LANGUAGE plpgsql
AS $$
DECLARE
    v_paciente integer;
BEGIN
    SELECT paciente_id INTO v_paciente FROM cli.atencion WHERE atencion_id = p_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51410', 'La atención no existe.', 'NO_ENCONTRADO');
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-02', 'IMPRIMIR', 'cli.atencion', p_id, NULL, p_direccion_ip);

    RETURN jsonb_build_object(
        'encabezado', cli.fn_encabezado_impresion(),
        'paciente', cli.fn_paciente_impresion(v_paciente),
        'alergias', cli.fn_alergias(v_paciente),
        'atencion', cli.fn_atencion_impresion(p_id));
END
$$;

-- IMP-03 Expediente completo por rango de fechas (CLI-05 · IMPRIMIR): datos generales,
-- antecedentes, atenciones del rango con sus recetas, y la lista de adjuntos del rango.
CREATE FUNCTION cli.fn_expediente_imprimir(p_paciente_id integer, p_desde date, p_hasta date,
                                           p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS jsonb
LANGUAGE plpgsql
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pac.paciente WHERE paciente_id = p_paciente_id) THEN
        PERFORM cfg.fn_error('51301', 'El paciente no existe.', 'NO_ENCONTRADO');
    END IF;
    IF p_desde IS NULL OR p_hasta IS NULL OR p_hasta < p_desde THEN
        PERFORM cfg.fn_error('51440', 'Indique un rango de fechas válido (desde no puede ser posterior a hasta).');
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-05', 'IMPRIMIR', 'pac.paciente', p_paciente_id,
        jsonb_build_object('desde', p_desde, 'hasta', p_hasta), p_direccion_ip);

    RETURN jsonb_build_object(
        'encabezado', cli.fn_encabezado_impresion(),
        'desde', p_desde,
        'hasta', p_hasta,
        'paciente', cli.fn_paciente_impresion(p_paciente_id),
        'antecedentes', (
            SELECT coalesce(jsonb_agg(jsonb_build_object('tipo', a.tipo, 'descripcion', a.descripcion, 'notas', a.notas,
                                                         'vigente', a.vigente)
                                      ORDER BY array_position(ARRAY['ALERGIA', 'CRONICA', 'CIRUGIA', 'MEDICAMENTO']::varchar[], a.tipo),
                                               NOT a.vigente, a.antecedente_id), '[]'::jsonb)
            FROM cli.antecedente a WHERE a.paciente_id = p_paciente_id),
        'atenciones', (
            SELECT coalesce(jsonb_agg(cli.fn_atencion_impresion(a.atencion_id) || jsonb_build_object('recetas', (
                       SELECT coalesce(jsonb_agg(jsonb_build_object('numero', r.numero, 'estado', r.estado,
                                                                    'motivoAnulacion', r.motivo_anulacion,
                                                                    'lineas', cli.fn_receta_lineas_json(r.receta_id))
                                                 ORDER BY r.numero), '[]'::jsonb)
                       FROM cli.receta r WHERE r.atencion_id = a.atencion_id))
                   ORDER BY a.fecha, a.atencion_id), '[]'::jsonb)
            FROM cli.atencion a
            WHERE a.paciente_id = p_paciente_id AND a.fecha::date BETWEEN p_desde AND p_hasta),
        'adjuntos', (
            SELECT coalesce(jsonb_agg(jsonb_build_object('nombreArchivo', d.nombre_archivo, 'descripcion', d.descripcion,
                                                         'fecha', d.fecha_creacion, 'estado', d.estado)
                                      ORDER BY d.fecha_creacion, d.adjunto_id), '[]'::jsonb)
            FROM cli.adjunto d
            WHERE d.paciente_id = p_paciente_id AND d.fecha_creacion::date BETWEEN p_desde AND p_hasta));
END
$$;
