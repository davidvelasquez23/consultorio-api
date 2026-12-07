-- V021: CLI-01 Antecedentes y CLI-02 Atención (especificación §4.5; decisiones F4B-1 a F4B-5, F4B-10, F4B-12).
--   - Antecedentes por paciente: alergias (alerta al abrir el expediente), crónicas, cirugías y
--     medicamentos. No se borran: un antecedente que ya no aplica se marca no vigente.
--   - Atención: motivo, signos vitales, examen, diagnóstico (CIE-10 en texto libre) y tratamiento.
--     No requiere cita; si viene de una cita programada del mismo paciente, la cita pasa a
--     ATENDIDA en la misma transacción (pac.fn_cita_atender). Una cita, una atención.
--   - Si el usuario está ligado a un médico, la atención queda a nombre de ese médico.
--   - Se edita solo el mismo día, y solo por el médico que la hizo o el administrador.
--   - Las atenciones no se anulan. El mes cerrado no aplica a datos clínicos.
--   - Signos vitales opcionales con rangos amplios de captura en una sola tabla (cli.signo_vital).
-- Errores 514xx.

-- "Administrador" en las reglas = usuario activo con un rol activo es_sistema (V007).
CREATE FUNCTION seg.fn_usuario_es_administrador(p_usuario_id integer)
RETURNS boolean
LANGUAGE sql
STABLE
AS $$
    SELECT EXISTS (
        SELECT 1 FROM seg.usuario u JOIN seg.rol r ON r.rol_id = u.rol_id
        WHERE u.usuario_id = p_usuario_id AND u.activo AND r.activo AND r.es_sistema)
$$;

-- ---------------------------------------------------------------------------
-- CLI-01 Antecedentes
-- ---------------------------------------------------------------------------

CREATE TABLE cli.antecedente (
    antecedente_id          integer      GENERATED ALWAYS AS IDENTITY,
    paciente_id             integer      NOT NULL,
    tipo                    varchar(12)  NOT NULL,
    descripcion             varchar(300) NOT NULL,
    notas                   varchar(500),
    vigente                 boolean      NOT NULL DEFAULT true,
    fecha_creacion          timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_antecedente PRIMARY KEY (antecedente_id),
    CONSTRAINT fk_antecedente_paciente_id FOREIGN KEY (paciente_id) REFERENCES pac.paciente (paciente_id),
    CONSTRAINT fk_antecedente_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_antecedente_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_antecedente_tipo CHECK (tipo IN ('ALERGIA', 'CRONICA', 'CIRUGIA', 'MEDICAMENTO')),
    CONSTRAINT ck_antecedente_descripcion CHECK (btrim(descripcion) <> '')
);

CREATE INDEX ix_antecedente_paciente_id ON cli.antecedente (paciente_id);

COMMENT ON TABLE cli.antecedente IS
    'Antecedentes del paciente (CLI-01): ALERGIA, CRONICA, CIRUGIA, MEDICAMENTO. No se borran; vigente = false si ya no aplica.';

CREATE FUNCTION cli.fn_antecedente_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('pacienteId', a.paciente_id, 'tipo', a.tipo, 'descripcion', a.descripcion,
                              'notas', a.notas, 'vigente', a.vigente)
    FROM cli.antecedente a
    WHERE a.antecedente_id = p_id
$$;

-- Antecedentes del paciente: alergias primero, luego por tipo; vigentes antes que no vigentes.
CREATE FUNCTION cli.fn_antecedente_listar(p_paciente_id integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    antecedente_id     integer,
    paciente_id        integer,
    tipo               varchar,
    descripcion        varchar,
    notas              varchar,
    vigente            boolean,
    fecha_creacion     timestamp,
    fecha_modificacion timestamp
)
LANGUAGE sql
STABLE
AS $$
    SELECT a.antecedente_id, a.paciente_id, a.tipo, a.descripcion, a.notas, a.vigente, a.fecha_creacion, a.fecha_modificacion
    FROM cli.antecedente a
    WHERE (p_id IS NOT NULL AND a.antecedente_id = p_id)
       OR (p_id IS NULL AND a.paciente_id = p_paciente_id)
    ORDER BY array_position(ARRAY['ALERGIA', 'CRONICA', 'CIRUGIA', 'MEDICAMENTO']::varchar[], a.tipo),
             NOT a.vigente, a.antecedente_id
$$;

CREATE FUNCTION cli.fn_antecedente_validar(p_tipo varchar, p_descripcion varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    IF p_tipo IS NULL OR upper(btrim(p_tipo)) NOT IN ('ALERGIA', 'CRONICA', 'CIRUGIA', 'MEDICAMENTO') THEN
        PERFORM cfg.fn_error('51402', 'El tipo de antecedente debe ser alergia, enfermedad crónica, cirugía o medicamento.');
    END IF;
    IF nullif(btrim(p_descripcion), '') IS NULL THEN
        PERFORM cfg.fn_error('51403', 'La descripción del antecedente es obligatoria.');
    END IF;
END
$$;

-- CLI-01 · CREAR
CREATE FUNCTION cli.fn_antecedente_crear(p_paciente_id integer, p_tipo varchar, p_descripcion varchar, p_notas varchar,
                                         p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_id integer;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pac.paciente WHERE paciente_id = p_paciente_id) THEN
        PERFORM cfg.fn_error('51301', 'El paciente no existe.', 'NO_ENCONTRADO');
    END IF;
    PERFORM cli.fn_antecedente_validar(p_tipo, p_descripcion);

    INSERT INTO cli.antecedente (paciente_id, tipo, descripcion, notas, usuario_creacion_id)
    VALUES (p_paciente_id, upper(btrim(p_tipo)), btrim(p_descripcion), nullif(btrim(p_notas), ''), p_usuario_accion_id)
    RETURNING antecedente_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-01', 'CREAR', 'cli.antecedente', v_id,
        jsonb_build_object('antes', NULL, 'despues', cli.fn_antecedente_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- CLI-01 · EDITAR: tipo, descripción, notas y vigencia. El paciente no cambia.
CREATE FUNCTION cli.fn_antecedente_editar(p_id integer, p_tipo varchar, p_descripcion varchar, p_notas varchar,
                                          p_vigente boolean, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_antes jsonb;
BEGIN
    PERFORM 1 FROM cli.antecedente WHERE antecedente_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51401', 'El antecedente no existe.', 'NO_ENCONTRADO');
    END IF;
    PERFORM cli.fn_antecedente_validar(p_tipo, p_descripcion);

    v_antes := cli.fn_antecedente_json(p_id);
    UPDATE cli.antecedente
       SET tipo = upper(btrim(p_tipo)), descripcion = btrim(p_descripcion), notas = nullif(btrim(p_notas), ''),
           vigente = coalesce(p_vigente, true), fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE antecedente_id = p_id;

    IF v_antes <> cli.fn_antecedente_json(p_id) THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-01', 'EDITAR', 'cli.antecedente', p_id,
            jsonb_build_object('antes', v_antes, 'despues', cli.fn_antecedente_json(p_id)), p_direccion_ip);
    END IF;
END
$$;

-- ---------------------------------------------------------------------------
-- Signos vitales: rangos de captura en un solo lugar (F4B-2)
-- ---------------------------------------------------------------------------

-- Una fila por signo; "codigo" es la columna de cli.atencion y la clave del JSON que reciben las
-- funciones. Rangos amplios para atrapar errores de digitación, no reglas clínicas. Para
-- ajustarlos: una migración con UPDATE de esta tabla.
CREATE TABLE cli.signo_vital (
    codigo    varchar(30)   NOT NULL,
    nombre    varchar(50)   NOT NULL,
    unidad    varchar(10)   NOT NULL,
    minimo    numeric(7, 2) NOT NULL,
    maximo    numeric(7, 2) NOT NULL,
    decimales smallint      NOT NULL,
    orden     smallint      NOT NULL,
    CONSTRAINT pk_signo_vital PRIMARY KEY (codigo),
    CONSTRAINT ck_signo_vital_rango CHECK (minimo < maximo),
    CONSTRAINT ck_signo_vital_decimales CHECK (decimales BETWEEN 0 AND 2)
);

COMMENT ON TABLE cli.signo_vital IS
    'Signos vitales de la atención y sus rangos de captura (F4B-2). codigo = columna de cli.atencion.';

INSERT INTO cli.signo_vital (codigo, nombre, unidad, minimo, maximo, decimales, orden) VALUES
    ('presion_sistolica',       'Presión sistólica',       'mmHg',  40,  300, 0, 1),
    ('presion_diastolica',      'Presión diastólica',      'mmHg',  20,  200, 0, 2),
    ('frecuencia_cardiaca',     'Frecuencia cardíaca',     'lpm',   20,  250, 0, 3),
    ('frecuencia_respiratoria', 'Frecuencia respiratoria', 'rpm',    5,   80, 0, 4),
    ('temperatura',             'Temperatura',             '°C',    30,   45, 1, 5),
    ('peso',                    'Peso',                    'kg',   0.5,  400, 2, 6),
    ('talla',                   'Talla',                   'cm',    30,  250, 1, 7),
    ('saturacion_o2',           'Saturación de O₂',        '%',     50,  100, 0, 8),
    ('glucosa_capilar',         'Glucosa capilar',         'mg/dL', 10, 1000, 0, 9);

-- Valida los signos que vengan (todos opcionales) contra cli.signo_vital. 51405 si un valor no es
-- número, está fuera de rango o tiene más decimales; 51413 si la presión viene incompleta.
CREATE FUNCTION cli.fn_signos_validar(p_signos jsonb)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    r       cli.signo_vital;
    v_texto text;
    v_valor numeric;
BEGIN
    IF p_signos IS NULL THEN
        RETURN;
    END IF;
    FOR r IN SELECT * FROM cli.signo_vital ORDER BY orden LOOP
        v_texto := nullif(btrim(p_signos ->> r.codigo), '');
        CONTINUE WHEN v_texto IS NULL;
        BEGIN
            v_valor := v_texto::numeric;
        EXCEPTION WHEN invalid_text_representation THEN
            PERFORM cfg.fn_error('51405', r.nombre || ' debe ser un número.');
        END;
        IF v_valor < r.minimo OR v_valor > r.maximo THEN
            PERFORM cfg.fn_error('51405', r.nombre || ' debe estar entre ' || trim_scale(r.minimo) || ' y '
                || trim_scale(r.maximo) || ' ' || r.unidad || '. Revise el valor digitado.');
        END IF;
        IF scale(trim_scale(v_valor)) > r.decimales THEN
            PERFORM cfg.fn_error('51405', r.nombre || CASE r.decimales WHEN 0 THEN ' va sin decimales.'
                ELSE ' admite hasta ' || r.decimales || ' decimal' || CASE WHEN r.decimales > 1 THEN 'es' ELSE '' END || '.' END);
        END IF;
    END LOOP;
    IF (nullif(btrim(p_signos ->> 'presion_sistolica'), '') IS NULL) <> (nullif(btrim(p_signos ->> 'presion_diastolica'), '') IS NULL) THEN
        PERFORM cfg.fn_error('51413', 'La presión arterial lleva los dos valores: sistólica y diastólica.');
    END IF;
END
$$;

-- Valor numérico de un signo del JSON (NULL si no viene).
CREATE FUNCTION cli.fn_signo(p_signos jsonb, p_codigo text)
RETURNS numeric
LANGUAGE sql
IMMUTABLE
AS $$
    SELECT nullif(btrim(p_signos ->> p_codigo), '')::numeric
$$;

-- ---------------------------------------------------------------------------
-- CLI-02 Atención
-- ---------------------------------------------------------------------------

CREATE TABLE cli.atencion (
    atencion_id             integer       GENERATED ALWAYS AS IDENTITY,
    paciente_id             integer       NOT NULL,
    medico_id               integer       NOT NULL,
    cita_id                 integer,
    fecha                   timestamp(0)  NOT NULL DEFAULT cfg.fn_ahora(),
    motivo                  varchar(1000) NOT NULL,
    presion_sistolica       integer,
    presion_diastolica      integer,
    frecuencia_cardiaca     integer,
    frecuencia_respiratoria integer,
    temperatura             numeric(4, 1),
    peso                    numeric(5, 2),
    talla                   numeric(4, 1),
    imc                     numeric(5, 1) GENERATED ALWAYS AS (
                                CASE WHEN peso IS NOT NULL AND talla IS NOT NULL
                                     THEN round(peso / ((talla / 100.0) * (talla / 100.0)), 1) END) STORED,
    saturacion_o2           integer,
    glucosa_capilar         integer,
    examen                  varchar(4000),
    diagnostico             varchar(1000),
    tratamiento             varchar(4000),
    fecha_creacion          timestamp(0)  NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_atencion PRIMARY KEY (atencion_id),
    CONSTRAINT uq_atencion_cita UNIQUE (cita_id),
    CONSTRAINT fk_atencion_paciente_id FOREIGN KEY (paciente_id) REFERENCES pac.paciente (paciente_id),
    CONSTRAINT fk_atencion_medico_id FOREIGN KEY (medico_id) REFERENCES cat.medico (medico_id),
    CONSTRAINT fk_atencion_cita_id FOREIGN KEY (cita_id) REFERENCES pac.cita (cita_id),
    CONSTRAINT fk_atencion_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_atencion_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_atencion_motivo CHECK (btrim(motivo) <> ''),
    CONSTRAINT ck_atencion_presion CHECK ((presion_sistolica IS NULL) = (presion_diastolica IS NULL))
);

CREATE INDEX ix_atencion_paciente_id_fecha ON cli.atencion (paciente_id, fecha);
CREATE INDEX ix_atencion_medico_id_fecha ON cli.atencion (medico_id, fecha);

COMMENT ON TABLE cli.atencion IS
    'Atenciones (CLI-02). No requieren cita; una cita, una atención. Se editan solo el mismo día. No se anulan. '
    'Las notas aclaratorias y constancias (Fase 9) se ligan a esta tabla.';

CREATE FUNCTION cli.fn_atencion_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
        'pacienteId', a.paciente_id, 'medicoId', a.medico_id, 'citaId', a.cita_id, 'fecha', a.fecha, 'motivo', a.motivo,
        'presionSistolica', a.presion_sistolica, 'presionDiastolica', a.presion_diastolica,
        'frecuenciaCardiaca', a.frecuencia_cardiaca, 'frecuenciaRespiratoria', a.frecuencia_respiratoria,
        'temperatura', a.temperatura, 'peso', a.peso, 'talla', a.talla, 'saturacionO2', a.saturacion_o2,
        'glucosaCapilar', a.glucosa_capilar, 'examen', a.examen, 'diagnostico', a.diagnostico, 'tratamiento', a.tratamiento)
    FROM cli.atencion a
    WHERE a.atencion_id = p_id
$$;

-- Signos registrados en la atención, para mostrar e imprimir: [{codigo, nombre, valor, unidad}] en
-- el orden de cli.signo_vital, más el IMC calculado.
CREATE FUNCTION cli.fn_atencion_signos(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    WITH a AS (SELECT to_jsonb(x) AS j, x.imc FROM cli.atencion x WHERE x.atencion_id = p_id)
    SELECT coalesce(jsonb_agg(s.item ORDER BY s.orden), '[]'::jsonb)
    FROM (
        SELECT sv.orden, jsonb_build_object('codigo', sv.codigo, 'nombre', sv.nombre,
                                            'valor', trim_scale((a.j ->> sv.codigo)::numeric), 'unidad', sv.unidad) AS item
        FROM cli.signo_vital sv CROSS JOIN a
        WHERE a.j ->> sv.codigo IS NOT NULL
        UNION ALL
        SELECT 100, jsonb_build_object('codigo', 'imc', 'nombre', 'IMC', 'valor', trim_scale(a.imc), 'unidad', 'kg/m²')
        FROM a WHERE a.imc IS NOT NULL
    ) s
$$;

-- Atenciones de un paciente (o una, con p_id), de la más reciente a la más antigua.
-- puede_editar: del día de hoy y el usuario es el médico de la atención o el administrador.
CREATE FUNCTION cli.fn_atencion_listar(p_paciente_id integer, p_limite integer, p_id integer DEFAULT NULL,
                                       p_usuario_id integer DEFAULT NULL)
RETURNS TABLE (
    atencion_id             integer,
    paciente_id             integer,
    paciente_nombre         varchar,
    medico_id               integer,
    medico_nombre           varchar,
    cita_id                 integer,
    fecha                   timestamp,
    motivo                  varchar,
    presion_sistolica       integer,
    presion_diastolica      integer,
    frecuencia_cardiaca     integer,
    frecuencia_respiratoria integer,
    temperatura             numeric,
    peso                    numeric,
    talla                   numeric,
    imc                     numeric,
    saturacion_o2           integer,
    glucosa_capilar         integer,
    examen                  varchar,
    diagnostico             varchar,
    tratamiento             varchar,
    puede_editar            boolean,
    total_filas             bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT a.atencion_id, a.paciente_id, (p.nombres || ' ' || p.apellidos)::varchar, a.medico_id,
           cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), a.cita_id, a.fecha, a.motivo,
           a.presion_sistolica, a.presion_diastolica, a.frecuencia_cardiaca, a.frecuencia_respiratoria,
           a.temperatura, a.peso, a.talla, a.imc, a.saturacion_o2, a.glucosa_capilar, a.examen, a.diagnostico, a.tratamiento,
           a.fecha::date = cfg.fn_ahora()::date
               AND (seg.fn_usuario_es_administrador(p_usuario_id)
                    OR a.medico_id = (SELECT u.medico_id FROM seg.usuario u WHERE u.usuario_id = p_usuario_id)),
           count(*) OVER ()
    FROM cli.atencion a
    JOIN pac.paciente p ON p.paciente_id = a.paciente_id
    JOIN cat.medico m ON m.medico_id = a.medico_id
    WHERE (p_id IS NOT NULL AND a.atencion_id = p_id)
       OR (p_id IS NULL AND a.paciente_id = p_paciente_id)
    ORDER BY a.fecha DESC, a.atencion_id DESC
    LIMIT p_limite
$$;

CREATE FUNCTION cli.fn_atencion_validar_textos(p_motivo varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    IF nullif(btrim(p_motivo), '') IS NULL THEN
        PERFORM cfg.fn_error('51409', 'El motivo de la consulta es obligatorio.');
    END IF;
END
$$;

-- CLI-02 · CREAR. p_signos: {"presion_sistolica": 120, "temperatura": 36.5, ...} (claves = cli.signo_vital.codigo).
-- Médico: si el usuario está ligado a uno, ese (51407 si se pide otro); si no, p_medico_id. Activo (51406).
-- Cita (opcional): programada (51310/51319), del mismo paciente (51408), no de un día futuro (51321);
-- pasa a ATENDIDA en esta transacción.
CREATE FUNCTION cli.fn_atencion_crear(
    p_paciente_id integer, p_medico_id integer, p_cita_id integer, p_motivo varchar, p_signos jsonb,
    p_examen varchar, p_diagnostico varchar, p_tratamiento varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_medico_usuario integer;
    v_medico         integer;
    v_activo         boolean;
    v_cita           pac.cita;
    v_id             integer;
BEGIN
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

    INSERT INTO cli.atencion (paciente_id, medico_id, cita_id, motivo,
                              presion_sistolica, presion_diastolica, frecuencia_cardiaca, frecuencia_respiratoria,
                              temperatura, peso, talla, saturacion_o2, glucosa_capilar,
                              examen, diagnostico, tratamiento, usuario_creacion_id)
    VALUES (p_paciente_id, v_medico, p_cita_id, btrim(p_motivo),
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

-- CLI-02 · EDITAR: solo el mismo día (51411) y solo el médico de la atención o el administrador
-- (51412, 403). El paciente, el médico y la cita no cambian.
CREATE FUNCTION cli.fn_atencion_editar(
    p_id integer, p_motivo varchar, p_signos jsonb, p_examen varchar, p_diagnostico varchar, p_tratamiento varchar,
    p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_a     cli.atencion;
    v_antes jsonb;
BEGIN
    SELECT * INTO v_a FROM cli.atencion WHERE atencion_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51410', 'La atención no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_a.fecha::date <> cfg.fn_ahora()::date THEN
        PERFORM cfg.fn_error('51411', 'La atención solo se edita el mismo día. Para aclarar algo, use una nota aclaratoria.');
    END IF;
    IF NOT seg.fn_usuario_es_administrador(p_usuario_accion_id)
       AND v_a.medico_id IS DISTINCT FROM (SELECT u.medico_id FROM seg.usuario u WHERE u.usuario_id = p_usuario_accion_id) THEN
        PERFORM cfg.fn_error('51412', 'Solo el médico que hizo la atención o el administrador pueden editarla.', 'NO_AUTORIZADO');
    END IF;
    PERFORM cli.fn_atencion_validar_textos(p_motivo);
    PERFORM cli.fn_signos_validar(p_signos);

    v_antes := cli.fn_atencion_json(p_id);
    UPDATE cli.atencion
       SET motivo = btrim(p_motivo),
           presion_sistolica = cli.fn_signo(p_signos, 'presion_sistolica'),
           presion_diastolica = cli.fn_signo(p_signos, 'presion_diastolica'),
           frecuencia_cardiaca = cli.fn_signo(p_signos, 'frecuencia_cardiaca'),
           frecuencia_respiratoria = cli.fn_signo(p_signos, 'frecuencia_respiratoria'),
           temperatura = cli.fn_signo(p_signos, 'temperatura'),
           peso = cli.fn_signo(p_signos, 'peso'),
           talla = cli.fn_signo(p_signos, 'talla'),
           saturacion_o2 = cli.fn_signo(p_signos, 'saturacion_o2'),
           glucosa_capilar = cli.fn_signo(p_signos, 'glucosa_capilar'),
           examen = nullif(btrim(p_examen), ''),
           diagnostico = nullif(btrim(p_diagnostico), ''),
           tratamiento = nullif(btrim(p_tratamiento), ''),
           fecha_modificacion = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE atencion_id = p_id;

    IF v_antes <> cli.fn_atencion_json(p_id) THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-02', 'EDITAR', 'cli.atencion', p_id,
            jsonb_build_object('antes', v_antes, 'despues', cli.fn_atencion_json(p_id)), p_direccion_ip);
    END IF;
END
$$;
