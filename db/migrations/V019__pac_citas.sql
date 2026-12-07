-- V019: PAC-02 Agenda (especificación §4.4; decisiones F4A-6 a F4A-9).
--   - Cita: paciente, médico activo, inicio y fin (5 a 240 minutos, el mismo día), motivo opcional;
--     estado PROGRAMADA, ATENDIDA o CANCELADA (con motivo). Atendida o cancelada ya no cambia.
--   - Una cita programada no se cruza con otra programada del mismo médico ni del mismo paciente:
--     las funciones lo validan con un mensaje claro, y dos restricciones de exclusión (btree_gist)
--     lo garantizan también entre transacciones simultáneas (la segunda espera a la primera y,
--     si esta se confirma, falla con el mismo error de negocio).
--   - Dentro de AGENDA_HORA_INICIO y AGENDA_HORA_FIN, en un día de AGENDA_DIAS, y nunca en el
--     pasado (hora de Honduras) al crear o reprogramar.
--   - No aplica el bloqueo por mes cerrado (D7).
-- Errores 513xx.

CREATE EXTENSION IF NOT EXISTS btree_gist;

CREATE TABLE pac.cita (
    cita_id                 integer      GENERATED ALWAYS AS IDENTITY,
    paciente_id             integer      NOT NULL,
    medico_id               integer      NOT NULL,
    inicio                  timestamp(0) NOT NULL,
    fin                     timestamp(0) NOT NULL,
    motivo                  varchar(300),
    estado                  varchar(10)  NOT NULL DEFAULT 'PROGRAMADA',
    motivo_cancelacion      varchar(300),
    fecha_creacion          timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_cita PRIMARY KEY (cita_id),
    CONSTRAINT fk_cita_paciente_id FOREIGN KEY (paciente_id) REFERENCES pac.paciente (paciente_id),
    CONSTRAINT fk_cita_medico_id FOREIGN KEY (medico_id) REFERENCES cat.medico (medico_id),
    CONSTRAINT fk_cita_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_cita_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_cita_estado CHECK (estado IN ('PROGRAMADA', 'ATENDIDA', 'CANCELADA')),
    CONSTRAINT ck_cita_horas CHECK (fin > inicio AND fin::date = inicio::date
                                    AND fin - inicio BETWEEN interval '5 minutes' AND interval '240 minutes'),
    CONSTRAINT ck_cita_motivo CHECK (btrim(motivo) <> ''),
    CONSTRAINT ck_cita_cancelacion CHECK ((estado = 'CANCELADA') = (coalesce(btrim(motivo_cancelacion), '') <> '')),
    CONSTRAINT ex_cita_medico EXCLUDE USING gist (medico_id WITH =, tsrange(inicio, fin) WITH &&)
        WHERE (estado = 'PROGRAMADA'),
    CONSTRAINT ex_cita_paciente EXCLUDE USING gist (paciente_id WITH =, tsrange(inicio, fin) WITH &&)
        WHERE (estado = 'PROGRAMADA')
);

CREATE INDEX ix_cita_inicio ON pac.cita (inicio);

COMMENT ON TABLE pac.cita IS
    'Citas (PAC-02). Las programadas no se cruzan por médico ni por paciente (ex_cita_medico, ex_cita_paciente).';

CREATE FUNCTION pac.fn_cita_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('pacienteId', c.paciente_id, 'medicoId', c.medico_id, 'inicio', c.inicio, 'fin', c.fin,
                              'motivo', c.motivo, 'estado', c.estado, 'motivoCancelacion', c.motivo_cancelacion)
    FROM pac.cita c
    WHERE c.cita_id = p_id
$$;

-- Citas que empiezan entre p_desde y p_hasta (fechas incluidas), por médico, paciente o estado.
CREATE FUNCTION pac.fn_cita_listar(p_desde date, p_hasta date, p_medico_id integer, p_paciente_id integer,
                                   p_estado varchar, p_limite integer, p_id integer DEFAULT NULL)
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
    total_filas             bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT c.cita_id, c.paciente_id, (p.nombres || ' ' || p.apellidos)::varchar,
           pac.fn_identificacion_mostrar(p.tipo_identificacion, p.numero_identificacion), p.telefono,
           c.medico_id, cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), c.inicio, c.fin, c.motivo, c.estado,
           c.motivo_cancelacion, count(*) OVER ()
    FROM pac.cita c
    JOIN pac.paciente p ON p.paciente_id = c.paciente_id
    JOIN cat.medico m ON m.medico_id = c.medico_id
    WHERE (p_id IS NOT NULL AND c.cita_id = p_id)
       OR (p_id IS NULL
           AND c.inicio >= p_desde AND c.inicio < p_hasta + 1
           AND (p_medico_id IS NULL OR c.medico_id = p_medico_id)
           AND (p_paciente_id IS NULL OR c.paciente_id = p_paciente_id)
           AND (p_estado IS NULL OR c.estado = p_estado))
    ORDER BY c.inicio, c.medico_id, c.cita_id
    LIMIT p_limite
$$;

-- Valida médico, fecha, hora y cruces de una cita programada; devuelve el fin.
-- p_cita_id: la cita que se reprograma (se excluye de los cruces), o NULL al crear.
CREATE FUNCTION pac.fn_cita_validar(p_cita_id integer, p_paciente_id integer, p_medico_id integer,
                                    p_inicio timestamp, p_duracion_minutos integer)
RETURNS timestamp
LANGUAGE plpgsql
AS $$
DECLARE
    v_fin     timestamp;
    v_activo  boolean;
    v_hora_i  time := cfg.fn_parametro_valor('AGENDA_HORA_INICIO')::time;
    v_hora_f  time := cfg.fn_parametro_valor('AGENDA_HORA_FIN')::time;
    v_cruce   record;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pac.paciente WHERE paciente_id = p_paciente_id) THEN
        PERFORM cfg.fn_error('51301', 'El paciente no existe.', 'NO_ENCONTRADO');
    END IF;
    SELECT activo INTO v_activo FROM cat.medico WHERE medico_id = p_medico_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51311', 'El médico no existe.');
    END IF;
    IF NOT v_activo THEN
        PERFORM cfg.fn_error('51311', 'El médico está inactivo: elija otro.');
    END IF;
    IF p_inicio IS NULL THEN
        PERFORM cfg.fn_error('51312', 'La fecha y la hora de la cita son obligatorias.');
    END IF;
    IF p_duracion_minutos IS NULL OR p_duracion_minutos NOT BETWEEN 5 AND 240 THEN
        PERFORM cfg.fn_error('51313', 'La duración de la cita debe estar entre 5 y 240 minutos.');
    END IF;
    v_fin := p_inicio + make_interval(mins => p_duracion_minutos);

    IF p_inicio < cfg.fn_ahora() THEN
        PERFORM cfg.fn_error('51314', 'No se puede agendar una cita en una fecha u hora que ya pasó.');
    END IF;
    IF NOT cfg.fn_agenda_atiende(p_inicio::date) THEN
        PERFORM cfg.fn_error('51315', 'No se atiende los ' || cfg.fn_dia_nombre(p_inicio::date)
            || ': elija otro día (parámetro Días de atención).');
    END IF;
    IF p_inicio::time < v_hora_i OR v_fin::date <> p_inicio::date OR v_fin::time > v_hora_f THEN
        PERFORM cfg.fn_error('51316', 'La cita debe quedar dentro del horario de la agenda, de '
            || to_char(v_hora_i, 'HH24:MI') || ' a ' || to_char(v_hora_f, 'HH24:MI') || '.');
    END IF;

    SELECT c.inicio, c.fin INTO v_cruce
      FROM pac.cita c
     WHERE c.medico_id = p_medico_id AND c.estado = 'PROGRAMADA' AND c.cita_id IS DISTINCT FROM p_cita_id
       AND tsrange(c.inicio, c.fin) && tsrange(p_inicio, v_fin)
     ORDER BY c.inicio LIMIT 1;
    IF FOUND THEN
        PERFORM cfg.fn_error('51317', 'El médico ya tiene una cita de ' || to_char(v_cruce.inicio, 'HH24:MI')
            || ' a ' || to_char(v_cruce.fin, 'HH24:MI') || ' ese día.');
    END IF;

    SELECT c.inicio, c.fin, cat.fn_medico_nombre_mostrar(m.titulo, m.nombre) AS medico INTO v_cruce
      FROM pac.cita c JOIN cat.medico m ON m.medico_id = c.medico_id
     WHERE c.paciente_id = p_paciente_id AND c.estado = 'PROGRAMADA' AND c.cita_id IS DISTINCT FROM p_cita_id
       AND tsrange(c.inicio, c.fin) && tsrange(p_inicio, v_fin)
     ORDER BY c.inicio LIMIT 1;
    IF FOUND THEN
        PERFORM cfg.fn_error('51318', 'El paciente ya tiene una cita de ' || to_char(v_cruce.inicio, 'HH24:MI')
            || ' a ' || to_char(v_cruce.fin, 'HH24:MI') || ' ese día con ' || v_cruce.medico || '.');
    END IF;

    RETURN v_fin;
END
$$;

-- Traduce el choque de una restricción de exclusión (otra transacción agendó al mismo tiempo).
CREATE FUNCTION pac.fn_cita_error_cruce(p_restriccion text)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    IF p_restriccion = 'ex_cita_paciente' THEN
        PERFORM cfg.fn_error('51318', 'El paciente ya tiene otra cita en ese horario (se acaba de agendar). Recargue la agenda.');
    END IF;
    PERFORM cfg.fn_error('51317', 'El médico ya tiene otra cita en ese horario (se acaba de agendar). Recargue la agenda.');
END
$$;

-- PAC-02 · CREAR
CREATE FUNCTION pac.fn_cita_crear(p_paciente_id integer, p_medico_id integer, p_inicio timestamp, p_duracion_minutos integer,
                                  p_motivo varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_inicio      timestamp := date_trunc('minute', p_inicio);
    v_fin         timestamp;
    v_id          integer;
    v_restriccion text;
BEGIN
    v_fin := pac.fn_cita_validar(NULL, p_paciente_id, p_medico_id, v_inicio, p_duracion_minutos);
    BEGIN
        INSERT INTO pac.cita (paciente_id, medico_id, inicio, fin, motivo, usuario_creacion_id)
        VALUES (p_paciente_id, p_medico_id, v_inicio, v_fin, nullif(btrim(p_motivo), ''), p_usuario_accion_id)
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

-- Bloquea una cita programada (51310 si no existe, 51319 si ya no está programada).
CREATE FUNCTION pac.fn_cita_bloquear_programada(p_id integer)
RETURNS pac.cita
LANGUAGE plpgsql
AS $$
DECLARE
    v_c pac.cita;
BEGIN
    SELECT * INTO v_c FROM pac.cita WHERE cita_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51310', 'La cita no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_c.estado <> 'PROGRAMADA' THEN
        PERFORM cfg.fn_error('51319', 'La cita ya está ' || lower(v_c.estado) || ': no se puede cambiar.');
    END IF;
    RETURN v_c;
END
$$;

-- PAC-02 · EDITAR: reprogramar (médico, inicio, duración) o cambiar el motivo. Si cambia el
-- horario o el médico, se valida como una cita nueva; si solo cambia el motivo, no.
CREATE FUNCTION pac.fn_cita_reprogramar(p_id integer, p_medico_id integer, p_inicio timestamp, p_duracion_minutos integer,
                                        p_motivo varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_c           pac.cita := pac.fn_cita_bloquear_programada(p_id);
    v_inicio      timestamp := date_trunc('minute', p_inicio);
    v_fin         timestamp;
    v_antes       jsonb := pac.fn_cita_json(p_id);
    v_restriccion text;
    v_horario     boolean;
BEGIN
    v_horario := p_medico_id IS DISTINCT FROM v_c.medico_id OR v_inicio IS DISTINCT FROM v_c.inicio
                 OR p_duracion_minutos IS DISTINCT FROM (extract(epoch FROM v_c.fin - v_c.inicio) / 60)::integer;
    IF v_horario THEN
        v_fin := pac.fn_cita_validar(p_id, v_c.paciente_id, p_medico_id, v_inicio, p_duracion_minutos);
    ELSE
        v_fin := v_c.fin;
    END IF;

    BEGIN
        UPDATE pac.cita
           SET medico_id = p_medico_id, inicio = v_inicio, fin = v_fin, motivo = nullif(btrim(p_motivo), ''),
               fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
         WHERE cita_id = p_id;
    EXCEPTION WHEN exclusion_violation THEN
        GET STACKED DIAGNOSTICS v_restriccion = CONSTRAINT_NAME;
        PERFORM pac.fn_cita_error_cruce(v_restriccion);
    END;

    IF v_antes <> pac.fn_cita_json(p_id) THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'PAC-02', CASE WHEN v_horario THEN 'REPROGRAMAR' ELSE 'EDITAR' END,
            'pac.cita', p_id, jsonb_build_object('antes', v_antes, 'despues', pac.fn_cita_json(p_id)), p_direccion_ip);
    END IF;
END
$$;

-- PAC-02 · EDITAR: cancelar con motivo.
CREATE FUNCTION pac.fn_cita_cancelar(p_id integer, p_motivo varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_antes jsonb;
BEGIN
    PERFORM pac.fn_cita_bloquear_programada(p_id);
    IF nullif(btrim(p_motivo), '') IS NULL THEN
        PERFORM cfg.fn_error('51320', 'El motivo de la cancelación es obligatorio.');
    END IF;

    v_antes := pac.fn_cita_json(p_id);
    UPDATE pac.cita
       SET estado = 'CANCELADA', motivo_cancelacion = btrim(p_motivo),
           fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE cita_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'PAC-02', 'CANCELAR', 'pac.cita', p_id,
        jsonb_build_object('antes', v_antes, 'despues', pac.fn_cita_json(p_id)), p_direccion_ip);
END
$$;

-- PAC-02 · EDITAR: marcar atendida (F4A-8). No una cita de un día futuro.
CREATE FUNCTION pac.fn_cita_atender(p_id integer, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_c     pac.cita := pac.fn_cita_bloquear_programada(p_id);
    v_antes jsonb := pac.fn_cita_json(p_id);
BEGIN
    IF v_c.inicio::date > cfg.fn_ahora()::date THEN
        PERFORM cfg.fn_error('51321', 'Una cita de un día futuro no se puede marcar como atendida.');
    END IF;

    UPDATE pac.cita
       SET estado = 'ATENDIDA', fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE cita_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'PAC-02', 'ATENDER', 'pac.cita', p_id,
        jsonb_build_object('antes', v_antes, 'despues', pac.fn_cita_json(p_id)), p_direccion_ip);
END
$$;
