-- V030: Fase 4C. Agenda y expediente con la sucursal.
--   - pac.cita.sucursal_id y cli.atencion.sucursal_id, obligatorios; cli.adjunto.sucursal_id, informativo.
--     Lo existente pasa a Principal (PRI).
--   - Crear una cita o una atención toma la sucursal de la sesión (p_sucursal_id) y la verifica activa
--     (nivel 2 del orden de bloqueos). La atención que viene de una cita usa la sucursal de la cita.
--   - La agenda filtra por sucursal; el cruce de citas de un médico o de un paciente sigue siendo global
--     (las restricciones de exclusión de pac.cita no cambian).
--   - Las impresiones llevan la dirección y el teléfono de la sucursal de la sesión (si la sucursal no los
--     tiene, los del consultorio).
--   - Las versiones sin sucursal (pac.fn_cita_crear, pac.fn_cita_listar, cli.fn_atencion_crear,
--     cli.fn_adjunto_crear) quedan obsoletas: se quitan en la limpieza de la Fase 10, con autorización.

-- ---------- Columnas ----------
ALTER TABLE pac.cita ADD COLUMN sucursal_id integer;
UPDATE pac.cita SET sucursal_id = (SELECT s.sucursal_id FROM cfg.sucursal s WHERE s.codigo = 'PRI') WHERE sucursal_id IS NULL;
ALTER TABLE pac.cita ALTER COLUMN sucursal_id SET NOT NULL;
ALTER TABLE pac.cita ADD CONSTRAINT fk_cita_sucursal_id FOREIGN KEY (sucursal_id) REFERENCES cfg.sucursal (sucursal_id);
CREATE INDEX ix_cita_sucursal_inicio ON pac.cita (sucursal_id, inicio);

ALTER TABLE cli.atencion ADD COLUMN sucursal_id integer;
UPDATE cli.atencion SET sucursal_id = (SELECT s.sucursal_id FROM cfg.sucursal s WHERE s.codigo = 'PRI') WHERE sucursal_id IS NULL;
ALTER TABLE cli.atencion ALTER COLUMN sucursal_id SET NOT NULL;
ALTER TABLE cli.atencion ADD CONSTRAINT fk_atencion_sucursal_id FOREIGN KEY (sucursal_id) REFERENCES cfg.sucursal (sucursal_id);

ALTER TABLE cli.adjunto ADD COLUMN sucursal_id integer;
UPDATE cli.adjunto SET sucursal_id = (SELECT s.sucursal_id FROM cfg.sucursal s WHERE s.codigo = 'PRI') WHERE sucursal_id IS NULL;
ALTER TABLE cli.adjunto ADD CONSTRAINT fk_adjunto_sucursal_id FOREIGN KEY (sucursal_id) REFERENCES cfg.sucursal (sucursal_id);
COMMENT ON COLUMN cli.adjunto.sucursal_id IS 'Sucursal de la sesión en que se subió (informativo).';

-- ---------- Agenda ----------
CREATE OR REPLACE FUNCTION pac.fn_cita_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('pacienteId', c.paciente_id, 'medicoId', c.medico_id, 'inicio', c.inicio, 'fin', c.fin,
                              'motivo', c.motivo, 'estado', c.estado, 'motivoCancelacion', c.motivo_cancelacion,
                              'sucursalId', c.sucursal_id)
    FROM pac.cita c
    WHERE c.cita_id = p_id
$$;

CREATE FUNCTION pac.fn_cita_crear(p_sucursal_id integer, p_paciente_id integer, p_medico_id integer, p_inicio timestamp,
                                  p_duracion_minutos integer, p_motivo varchar, p_usuario_accion_id integer,
                                  p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_inicio      timestamp := date_trunc('minute', p_inicio);
    v_fin         timestamp;
    v_id          integer;
    v_restriccion text;
BEGIN
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);
    v_fin := pac.fn_cita_validar(NULL, p_paciente_id, p_medico_id, v_inicio, p_duracion_minutos);
    BEGIN
        INSERT INTO pac.cita (sucursal_id, paciente_id, medico_id, inicio, fin, motivo, usuario_creacion_id)
        VALUES (p_sucursal_id, p_paciente_id, p_medico_id, v_inicio, v_fin, nullif(btrim(p_motivo), ''), p_usuario_accion_id)
        RETURNING cita_id INTO v_id;
    EXCEPTION WHEN exclusion_violation THEN
        GET STACKED DIAGNOSTICS v_restriccion = CONSTRAINT_NAME;
        PERFORM pac.fn_cita_error_cruce(v_restriccion);
    END;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'PAC-02', 'CREAR', 'pac.cita', v_id,
        jsonb_build_object('antes', NULL, 'despues', pac.fn_cita_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- Con p_id, la cita sin filtrar por sucursal. p_sucursal_id NULL: todas las sucursales.
CREATE FUNCTION pac.fn_cita_listar(p_sucursal_id integer, p_desde date, p_hasta date, p_medico_id integer,
                                   p_paciente_id integer, p_estado varchar, p_limite integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    cita_id                 integer,
    paciente_id             integer,
    paciente_nombre         varchar,
    paciente_identificacion varchar,
    paciente_telefono       varchar,
    medico_id               integer,
    medico_nombre           varchar,
    inicio                  timestamp,
    fin                     timestamp,
    motivo                  varchar,
    estado                  varchar,
    motivo_cancelacion      varchar,
    sucursal_id             integer,
    sucursal_nombre         varchar,
    total_filas             bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT c.cita_id, c.paciente_id, (p.nombres || ' ' || p.apellidos)::varchar,
           pac.fn_identificacion_mostrar(p.tipo_identificacion, p.numero_identificacion), p.telefono,
           c.medico_id, cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), c.inicio, c.fin, c.motivo, c.estado,
           c.motivo_cancelacion, c.sucursal_id, s.nombre, count(*) OVER ()
    FROM pac.cita c
    JOIN pac.paciente p ON p.paciente_id = c.paciente_id
    JOIN cat.medico m ON m.medico_id = c.medico_id
    JOIN cfg.sucursal s ON s.sucursal_id = c.sucursal_id
    WHERE (p_id IS NOT NULL AND c.cita_id = p_id)
       OR (p_id IS NULL
           AND (p_sucursal_id IS NULL OR c.sucursal_id = p_sucursal_id)
           AND c.inicio >= p_desde AND c.inicio < p_hasta + 1
           AND (p_medico_id IS NULL OR c.medico_id = p_medico_id)
           AND (p_paciente_id IS NULL OR c.paciente_id = p_paciente_id)
           AND (p_estado IS NULL OR c.estado = p_estado))
    ORDER BY c.inicio, c.medico_id, c.cita_id
    LIMIT p_limite
$$;

-- ---------- Expediente ----------
CREATE FUNCTION cli.fn_atencion_crear(p_sucursal_id integer, p_paciente_id integer, p_medico_id integer,
                                      p_cita_id integer, p_motivo varchar, p_signos jsonb, p_examen varchar,
                                      p_diagnostico varchar, p_tratamiento varchar, p_usuario_accion_id integer,
                                      p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_sucursal       integer := p_sucursal_id;
    v_medico_usuario integer;
    v_medico         integer;
    v_activo         boolean;
    v_cita           pac.cita;
    v_id             integer;
BEGIN
    -- La atención que viene de una cita queda en la sucursal de la cita (la sucursal de una cita no cambia).
    IF p_cita_id IS NOT NULL THEN
        SELECT c.sucursal_id INTO v_sucursal FROM pac.cita c WHERE c.cita_id = p_cita_id;
        v_sucursal := coalesce(v_sucursal, p_sucursal_id);
    END IF;
    -- Orden de bloqueos: sucursal → cita
    PERFORM cfg.fn_sucursal_verificar_activa(v_sucursal);

    -- La cita primero: su bloqueo ordena dos atenciones simultáneas de la misma cita.
    IF p_cita_id IS NOT NULL THEN
        v_cita := pac.fn_cita_bloquear_programada(p_cita_id);
        IF v_cita.paciente_id IS DISTINCT FROM p_paciente_id THEN
            PERFORM cfg.fn_error('51408', 'La cita es de otro paciente.');
        END IF;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pac.paciente WHERE paciente_id = p_paciente_id) THEN
        PERFORM cfg.fn_error('51301', 'El paciente no existe.', 'NO_ENCONTRADO');
    END IF;

    SELECT u.medico_id INTO v_medico_usuario FROM seg.usuario u WHERE u.usuario_id = p_usuario_accion_id;
    IF v_medico_usuario IS NOT NULL THEN
        IF p_medico_id IS NOT NULL AND p_medico_id <> v_medico_usuario THEN
            PERFORM cfg.fn_error('51407', 'Su usuario está ligado a un médico: la atención queda a su nombre.');
        END IF;
        v_medico := v_medico_usuario;
    ELSE
        v_medico := p_medico_id;
    END IF;
    IF v_medico IS NULL THEN
        PERFORM cfg.fn_error('51406', 'Elija el médico que atiende.');
    END IF;
    SELECT m.activo INTO v_activo FROM cat.medico m WHERE m.medico_id = v_medico FOR SHARE;
    IF NOT coalesce(v_activo, false) THEN
        PERFORM cfg.fn_error('51406', 'El médico no existe o está inactivo.');
    END IF;

    PERFORM cli.fn_atencion_validar_textos(p_motivo);
    PERFORM cli.fn_signos_validar(p_signos);

    IF p_cita_id IS NOT NULL THEN
        PERFORM pac.fn_cita_atender(p_cita_id, p_usuario_accion_id, p_direccion_ip); -- 51321 si es de un día futuro
    END IF;

    INSERT INTO cli.atencion (sucursal_id, paciente_id, medico_id, cita_id, motivo,
                              presion_sistolica, presion_diastolica, frecuencia_cardiaca, frecuencia_respiratoria,
                              temperatura, peso, talla, saturacion_o2, glucosa_capilar,
                              examen, diagnostico, tratamiento, usuario_creacion_id)
    VALUES (v_sucursal, p_paciente_id, v_medico, p_cita_id, btrim(p_motivo),
            cli.fn_signo(p_signos, 'presion_sistolica'), cli.fn_signo(p_signos, 'presion_diastolica'),
            cli.fn_signo(p_signos, 'frecuencia_cardiaca'), cli.fn_signo(p_signos, 'frecuencia_respiratoria'),
            cli.fn_signo(p_signos, 'temperatura'), cli.fn_signo(p_signos, 'peso'), cli.fn_signo(p_signos, 'talla'),
            cli.fn_signo(p_signos, 'saturacion_o2'), cli.fn_signo(p_signos, 'glucosa_capilar'),
            nullif(btrim(p_examen), ''), nullif(btrim(p_diagnostico), ''), nullif(btrim(p_tratamiento), ''),
            p_usuario_accion_id)
    RETURNING atencion_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-02', 'CREAR', 'cli.atencion', v_id,
        jsonb_build_object('antes', NULL, 'despues', cli.fn_atencion_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

CREATE FUNCTION cli.fn_adjunto_crear(p_sucursal_id integer, p_paciente_id integer, p_atencion_id integer,
                                     p_nombre_archivo varchar, p_tipo_mime varchar, p_tamano_bytes integer,
                                     p_clave varchar, p_descripcion varchar, p_usuario_accion_id integer,
                                     p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_id integer;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pac.paciente WHERE paciente_id = p_paciente_id) THEN
        PERFORM cfg.fn_error('51301', 'El paciente no existe.', 'NO_ENCONTRADO');
    END IF;
    IF p_atencion_id IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM cli.atencion WHERE atencion_id = p_atencion_id AND paciente_id = p_paciente_id) THEN
        PERFORM cfg.fn_error('51431', 'La atención no existe o es de otro paciente.');
    END IF;
    IF p_tipo_mime IS NULL OR p_tipo_mime NOT IN ('application/pdf', 'image/jpeg', 'image/png') THEN
        PERFORM cfg.fn_error('51432', 'El archivo debe ser PDF, JPG o PNG.');
    END IF;
    IF p_tamano_bytes IS NULL OR p_tamano_bytes < 1 OR p_tamano_bytes > 10485760 THEN
        PERFORM cfg.fn_error('51433', 'El archivo no puede estar vacío ni pesar más de 10 MB.');
    END IF;
    IF nullif(btrim(p_nombre_archivo), '') IS NULL OR nullif(btrim(p_clave), '') IS NULL THEN
        PERFORM cfg.fn_error('51432', 'El archivo no tiene nombre.');
    END IF;

    INSERT INTO cli.adjunto (sucursal_id, paciente_id, atencion_id, nombre_archivo, tipo_mime, tamano_bytes, clave,
                             descripcion, usuario_creacion_id)
    VALUES (p_sucursal_id, p_paciente_id, p_atencion_id, left(btrim(p_nombre_archivo), 255), p_tipo_mime, p_tamano_bytes,
            p_clave, nullif(btrim(p_descripcion), ''), p_usuario_accion_id)
    RETURNING adjunto_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-04', 'CREAR', 'cli.adjunto', v_id,
        jsonb_build_object('antes', NULL, 'despues', cli.fn_adjunto_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- ---------- Impresiones: dirección y teléfono de la sucursal de la sesión ----------
CREATE OR REPLACE FUNCTION cli.fn_encabezado_impresion()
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
    LEFT JOIN cfg.sucursal s ON s.sucursal_id = cfg.fn_sucursal_sesion()
    LIMIT 1
$$;
