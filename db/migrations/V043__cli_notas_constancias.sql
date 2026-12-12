-- V043 (Fase 9A): notas aclaratorias, constancias e incapacidades (CLI-02, IMP-04).
-- Especificación §4.5 y decisiones del usuario (2026-12-12):
--   Notas aclaratorias:
--     - solo para atenciones de días anteriores (la de hoy se edita), con CLI-02 · EDITAR;
--     - las crea solo el médico de la atención (usuario ligado a ese médico) o el administrador;
--     - no se editan ni se anulan (un trigger lo garantiza); salen en IMP-02, IMP-03 y el historial.
--   Constancias e incapacidades (una sola serie de números, por secuencia: puede tener huecos):
--     - las emite un médico ligado y activo, a su nombre, con CLI-02 · CREAR;
--     - la constancia común, cualquier médico ligado y activo, sobre cualquier atención (sin límite de fecha);
--     - la incapacidad, solo el médico que hizo la atención, para atenciones de hoy y los 7 días anteriores,
--       de 1 a 90 días; inicio por omisión la fecha de la atención, no antes de ella ni más de 7 días después;
--       fin = inicio + días − 1;
--     - se anulan con motivo (CLI-02 · ANULAR), por quien la emitió o el administrador; una anulada no se imprime.
--   Son datos clínicos: no aplica el mes cerrado (F4B-10), su bitácora guarda solo ids, número, tipo, estado
--   y motivo (V027), y "Eliminar historial clínico" las borra.
-- Errores 51450–51467.

-- ---------------------------------------------------------------------------
-- Notas aclaratorias
-- ---------------------------------------------------------------------------
CREATE TABLE cli.nota_aclaratoria (
    nota_aclaratoria_id integer       GENERATED ALWAYS AS IDENTITY,
    atencion_id         integer       NOT NULL,
    texto               varchar(2000) NOT NULL,
    medico_id           integer,
    fecha               timestamp(0)  NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id integer       NOT NULL,
    CONSTRAINT pk_nota_aclaratoria PRIMARY KEY (nota_aclaratoria_id),
    CONSTRAINT fk_nota_aclaratoria_atencion_id FOREIGN KEY (atencion_id) REFERENCES cli.atencion (atencion_id),
    CONSTRAINT fk_nota_aclaratoria_medico_id FOREIGN KEY (medico_id) REFERENCES cat.medico (medico_id),
    CONSTRAINT fk_nota_aclaratoria_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_nota_aclaratoria_texto CHECK (btrim(texto) <> '')
);

CREATE INDEX ix_nota_aclaratoria_atencion_id ON cli.nota_aclaratoria (atencion_id);

COMMENT ON TABLE cli.nota_aclaratoria IS
    'Notas aclaratorias de una atención de un día anterior (CLI-02). No se editan ni se anulan. medico_id: el del autor si está ligado.';

-- ---------------------------------------------------------------------------
-- Constancias e incapacidades
-- ---------------------------------------------------------------------------
CREATE SEQUENCE cli.constancia_numero_seq AS bigint START 1;

CREATE TABLE cli.constancia (
    constancia_id        integer       GENERATED ALWAYS AS IDENTITY,
    numero               bigint        NOT NULL DEFAULT nextval('cli.constancia_numero_seq'),
    tipo                 varchar(12)   NOT NULL,
    atencion_id          integer       NOT NULL,
    paciente_id          integer       NOT NULL,
    medico_id            integer       NOT NULL,
    sucursal_id          integer       NOT NULL,
    fecha                timestamp(0)  NOT NULL DEFAULT cfg.fn_ahora(),
    texto                varchar(2000),
    dias_reposo          smallint,
    fecha_inicio         date,
    fecha_fin            date,
    estado               varchar(10)   NOT NULL DEFAULT 'VIGENTE',
    motivo_anulacion     varchar(500),
    fecha_anulacion      timestamp(0),
    usuario_anulacion_id integer,
    usuario_creacion_id  integer       NOT NULL,
    CONSTRAINT pk_constancia PRIMARY KEY (constancia_id),
    CONSTRAINT uq_constancia_numero UNIQUE (numero),
    CONSTRAINT fk_constancia_atencion_id FOREIGN KEY (atencion_id) REFERENCES cli.atencion (atencion_id),
    CONSTRAINT fk_constancia_paciente_id FOREIGN KEY (paciente_id) REFERENCES pac.paciente (paciente_id),
    CONSTRAINT fk_constancia_medico_id FOREIGN KEY (medico_id) REFERENCES cat.medico (medico_id),
    CONSTRAINT fk_constancia_sucursal_id FOREIGN KEY (sucursal_id) REFERENCES cfg.sucursal (sucursal_id),
    CONSTRAINT fk_constancia_usuario_anulacion_id FOREIGN KEY (usuario_anulacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_constancia_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_constancia_tipo CHECK (tipo IN ('CONSTANCIA', 'INCAPACIDAD')),
    CONSTRAINT ck_constancia_contenido CHECK (
        (tipo = 'CONSTANCIA' AND btrim(texto) <> '' AND dias_reposo IS NULL AND fecha_inicio IS NULL AND fecha_fin IS NULL)
        OR (tipo = 'INCAPACIDAD' AND dias_reposo BETWEEN 1 AND 90 AND fecha_inicio IS NOT NULL
            AND fecha_fin = fecha_inicio + dias_reposo - 1 AND (texto IS NULL OR btrim(texto) <> ''))),
    CONSTRAINT ck_constancia_estado CHECK (estado IN ('VIGENTE', 'ANULADA')),
    CONSTRAINT ck_constancia_anulacion CHECK (
        (estado = 'VIGENTE' AND motivo_anulacion IS NULL AND fecha_anulacion IS NULL)
        OR (estado = 'ANULADA' AND btrim(motivo_anulacion) <> '' AND fecha_anulacion IS NOT NULL))
);

ALTER SEQUENCE cli.constancia_numero_seq OWNED BY cli.constancia.numero;

CREATE INDEX ix_constancia_atencion_id ON cli.constancia (atencion_id);
CREATE INDEX ix_constancia_paciente_id ON cli.constancia (paciente_id, fecha);

COMMENT ON TABLE cli.constancia IS
    'Constancias e incapacidades (IMP-04). No se editan: se anulan con motivo. Una sola serie de números por secuencia.';

-- ---------------------------------------------------------------------------
-- Protecciones: la nota no cambia; la constancia solo pasa de VIGENTE a ANULADA.
-- El borrado solo lo hace "Eliminar historial clínico" (cli.eliminando_historial = 'si' en su transacción).
-- (Condiciones anidadas: PL/pgSQL no garantiza el corto circuito.)
-- ---------------------------------------------------------------------------
CREATE FUNCTION cli.fn_nota_aclaratoria_proteger()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF TG_OP = 'DELETE' AND current_setting('cli.eliminando_historial', true) = 'si' THEN
        RETURN OLD;
    END IF;
    PERFORM cfg.fn_error('51453', 'La nota aclaratoria no se edita ni se borra; si hace falta, agregue otra nota.');
    RETURN NULL;
END
$$;

CREATE TRIGGER tg_nota_aclaratoria_proteger BEFORE UPDATE OR DELETE ON cli.nota_aclaratoria
    FOR EACH ROW EXECUTE FUNCTION cli.fn_nota_aclaratoria_proteger();

CREATE FUNCTION cli.fn_constancia_proteger()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF TG_OP = 'DELETE' AND current_setting('cli.eliminando_historial', true) = 'si' THEN
        RETURN OLD;
    END IF;
    IF TG_OP = 'UPDATE' THEN
        IF OLD.estado = 'VIGENTE' AND NEW.estado = 'ANULADA'
           AND (NEW.numero, NEW.tipo, NEW.atencion_id, NEW.paciente_id, NEW.medico_id, NEW.sucursal_id, NEW.fecha,
                NEW.texto, NEW.dias_reposo, NEW.fecha_inicio, NEW.fecha_fin, NEW.usuario_creacion_id)
               IS NOT DISTINCT FROM
               (OLD.numero, OLD.tipo, OLD.atencion_id, OLD.paciente_id, OLD.medico_id, OLD.sucursal_id, OLD.fecha,
                OLD.texto, OLD.dias_reposo, OLD.fecha_inicio, OLD.fecha_fin, OLD.usuario_creacion_id) THEN
            RETURN NEW;
        END IF;
    END IF;
    PERFORM cfg.fn_error('51467', 'La constancia no se edita ni se borra; si tiene un error, anúlela y emita otra.');
    RETURN NULL;
END
$$;

CREATE TRIGGER tg_constancia_proteger BEFORE UPDATE OR DELETE ON cli.constancia
    FOR EACH ROW EXECUTE FUNCTION cli.fn_constancia_proteger();

-- ---------------------------------------------------------------------------
-- Qué puede hacer el usuario sobre una atención (lo usan la pantalla y las funciones de abajo).
--   puede_nota:        atención de un día anterior y (médico de la atención o administrador)
--   puede_constancia:  médico ligado y activo
--   puede_incapacidad: médico ligado y activo, el mismo de la atención, y atención de hoy o de los 7 días anteriores
--   inicio_minimo / inicio_maximo: rango de la fecha de inicio de la incapacidad
-- ---------------------------------------------------------------------------
CREATE FUNCTION cli.fn_atencion_acciones(p_atencion_id integer, p_usuario_id integer)
RETURNS TABLE (
    atencion_id       integer,
    medico_usuario_id integer,
    medico_activo     boolean,
    es_administrador  boolean,
    puede_nota        boolean,
    puede_constancia  boolean,
    puede_incapacidad boolean,
    inicio_minimo     date,
    inicio_maximo     date
)
LANGUAGE sql
STABLE
AS $$
    WITH u AS (
        SELECT u.medico_id, coalesce(m.activo, false) AS medico_activo, seg.fn_usuario_es_administrador(p_usuario_id) AS admin
        FROM seg.usuario u
        LEFT JOIN cat.medico m ON m.medico_id = u.medico_id
        WHERE u.usuario_id = p_usuario_id
    )
    SELECT a.atencion_id, u.medico_id, coalesce(u.medico_activo, false), coalesce(u.admin, false),
           a.fecha::date < cfg.fn_ahora()::date AND (coalesce(u.admin, false) OR a.medico_id = u.medico_id),
           coalesce(u.medico_activo, false),
           coalesce(u.medico_activo, false) AND a.medico_id = u.medico_id AND a.fecha::date >= cfg.fn_ahora()::date - 7,
           a.fecha::date, a.fecha::date + 7
    FROM cli.atencion a
    LEFT JOIN u ON true
    WHERE a.atencion_id = p_atencion_id
$$;

-- ---------------------------------------------------------------------------
-- Notas aclaratorias: crear y listar
-- ---------------------------------------------------------------------------
CREATE FUNCTION cli.fn_nota_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('atencionId', n.atencion_id, 'medicoId', n.medico_id)
    FROM cli.nota_aclaratoria n
    WHERE n.nota_aclaratoria_id = p_id
$$;

-- Notas de una atención (o una, con p_id), de la más antigua a la más reciente.
-- autor: el médico si el autor está ligado; si no, el nombre del usuario (administrador).
CREATE FUNCTION cli.fn_nota_listar(p_atencion_id integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    nota_aclaratoria_id integer,
    atencion_id         integer,
    texto               varchar,
    fecha               timestamp,
    autor               varchar
)
LANGUAGE sql
STABLE
AS $$
    SELECT n.nota_aclaratoria_id, n.atencion_id, n.texto, n.fecha,
           coalesce(cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), u.nombre_completo)::varchar
    FROM cli.nota_aclaratoria n
    JOIN seg.usuario u ON u.usuario_id = n.usuario_creacion_id
    LEFT JOIN cat.medico m ON m.medico_id = n.medico_id
    WHERE (p_id IS NOT NULL AND n.nota_aclaratoria_id = p_id)
       OR (p_id IS NULL AND n.atencion_id = p_atencion_id)
    ORDER BY n.fecha, n.nota_aclaratoria_id
$$;

-- CLI-02 · EDITAR. 51410 si la atención no existe, 51450 si es de hoy, 51451 si no es su médico ni el
-- administrador, 51452 sin texto o con más de 2000 caracteres.
CREATE FUNCTION cli.fn_nota_crear(p_atencion_id integer, p_texto varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_a     cli.atencion;
    v_admin boolean;
    v_medico integer;
    v_id    integer;
BEGIN
    -- FOR KEY SHARE: "Eliminar historial clínico" (que toma la atención FOR UPDATE) espera o termina antes.
    SELECT * INTO v_a FROM cli.atencion WHERE atencion_id = p_atencion_id FOR KEY SHARE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51410', 'La atención no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_a.fecha::date >= cfg.fn_ahora()::date THEN
        PERFORM cfg.fn_error('51450', 'La nota aclaratoria es para atenciones de días anteriores; la de hoy se edita directamente.');
    END IF;
    SELECT u.medico_id INTO v_medico FROM seg.usuario u WHERE u.usuario_id = p_usuario_accion_id;
    v_admin := seg.fn_usuario_es_administrador(p_usuario_accion_id);
    IF NOT v_admin AND v_medico IS DISTINCT FROM v_a.medico_id THEN
        PERFORM cfg.fn_error('51451', 'Solo el médico que hizo la atención o el administrador pueden agregar notas aclaratorias.',
            'NO_AUTORIZADO');
    END IF;
    IF nullif(btrim(p_texto), '') IS NULL OR length(btrim(p_texto)) > 2000 THEN
        PERFORM cfg.fn_error('51452', 'Escriba la nota aclaratoria (hasta 2000 caracteres).');
    END IF;

    INSERT INTO cli.nota_aclaratoria (atencion_id, texto, medico_id, usuario_creacion_id)
    VALUES (p_atencion_id, btrim(p_texto), v_medico, p_usuario_accion_id)
    RETURNING nota_aclaratoria_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-02', 'CREAR', 'cli.nota_aclaratoria', v_id,
        jsonb_build_object('antes', NULL, 'despues', cli.fn_nota_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- ---------------------------------------------------------------------------
-- Constancias: crear, anular, listar e imprimir
-- ---------------------------------------------------------------------------
CREATE FUNCTION cli.fn_constancia_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('numero', c.numero, 'tipo', c.tipo, 'atencionId', c.atencion_id, 'medicoId', c.medico_id,
                              'estado', c.estado, 'motivoAnulacion', c.motivo_anulacion)
    FROM cli.constancia c
    WHERE c.constancia_id = p_id
$$;

-- Constancias de un paciente o de una atención (o una, con p_id), de la más reciente a la más antigua.
-- puede_anular: vigente y el usuario la emitió o es administrador.
CREATE FUNCTION cli.fn_constancia_listar(p_paciente_id integer, p_atencion_id integer, p_limite integer, p_id integer DEFAULT NULL,
                                         p_usuario_id integer DEFAULT NULL)
RETURNS TABLE (
    constancia_id    integer,
    numero           bigint,
    tipo             varchar,
    atencion_id      integer,
    atencion_fecha   timestamp,
    paciente_id      integer,
    medico_id        integer,
    medico_nombre    varchar,
    fecha            timestamp,
    texto            varchar,
    dias_reposo      smallint,
    fecha_inicio     date,
    fecha_fin        date,
    estado           varchar,
    motivo_anulacion varchar,
    fecha_anulacion  timestamp,
    puede_anular     boolean,
    total_filas      bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT c.constancia_id, c.numero, c.tipo, c.atencion_id, a.fecha, c.paciente_id, c.medico_id,
           cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), c.fecha, c.texto, c.dias_reposo, c.fecha_inicio, c.fecha_fin,
           c.estado, c.motivo_anulacion, c.fecha_anulacion,
           c.estado = 'VIGENTE' AND (c.usuario_creacion_id = p_usuario_id OR seg.fn_usuario_es_administrador(p_usuario_id)),
           count(*) OVER ()
    FROM cli.constancia c
    JOIN cli.atencion a ON a.atencion_id = c.atencion_id
    JOIN cat.medico m ON m.medico_id = c.medico_id
    WHERE (p_id IS NOT NULL AND c.constancia_id = p_id)
       OR (p_id IS NULL AND (p_paciente_id IS NULL OR c.paciente_id = p_paciente_id)
                        AND (p_atencion_id IS NULL OR c.atencion_id = p_atencion_id)
                        AND (p_paciente_id IS NOT NULL OR p_atencion_id IS NOT NULL))
    ORDER BY c.fecha DESC, c.constancia_id DESC
    LIMIT p_limite
$$;

-- CLI-02 · CREAR. El médico es siempre el del usuario (nunca se recibe).
--   p_tipo CONSTANCIA: texto obligatorio; días e inicio se ignoran.
--   p_tipo INCAPACIDAD: días 1–90; inicio (por omisión la fecha de la atención) entre la atención y 7 días después;
--   texto opcional.
-- 51139 sucursal inactiva, 51410 atención, 51455 sin médico ligado y activo, 51456 incapacidad de otro médico,
-- 51457 tipo, 51458 texto, 51459 atención de hace más de 7 días, 51460 días, 51461 inicio.
CREATE FUNCTION cli.fn_constancia_crear(p_sucursal_id integer, p_atencion_id integer, p_tipo varchar, p_texto varchar,
                                        p_dias_reposo integer, p_fecha_inicio date, p_usuario_accion_id integer,
                                        p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_a      cli.atencion;
    v_medico integer;
    v_activo boolean;
    v_tipo   varchar := upper(btrim(coalesce(p_tipo, '')));
    v_texto  varchar := nullif(btrim(p_texto), '');
    v_inicio date;
    v_id     integer;
BEGIN
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);
    SELECT * INTO v_a FROM cli.atencion WHERE atencion_id = p_atencion_id FOR KEY SHARE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51410', 'La atención no existe.', 'NO_ENCONTRADO');
    END IF;

    -- El médico del usuario, FOR SHARE: no se desactiva mientras se emite.
    SELECT m.medico_id, m.activo INTO v_medico, v_activo
      FROM seg.usuario u JOIN cat.medico m ON m.medico_id = u.medico_id
     WHERE u.usuario_id = p_usuario_accion_id
       FOR SHARE OF m;
    IF v_medico IS NULL OR NOT v_activo THEN
        PERFORM cfg.fn_error('51455', 'Solo un médico ligado a su usuario y activo emite constancias e incapacidades.',
            'NO_AUTORIZADO');
    END IF;

    IF v_tipo NOT IN ('CONSTANCIA', 'INCAPACIDAD') THEN
        PERFORM cfg.fn_error('51457', 'El tipo debe ser constancia o incapacidad.');
    END IF;
    IF length(v_texto) > 2000 THEN
        PERFORM cfg.fn_error('51458', 'El texto no puede tener más de 2000 caracteres.');
    END IF;

    IF v_tipo = 'CONSTANCIA' THEN
        IF v_texto IS NULL THEN
            PERFORM cfg.fn_error('51458', 'Escriba el texto de la constancia.');
        END IF;
        INSERT INTO cli.constancia (tipo, atencion_id, paciente_id, medico_id, sucursal_id, texto, usuario_creacion_id)
        VALUES ('CONSTANCIA', p_atencion_id, v_a.paciente_id, v_medico, p_sucursal_id, v_texto, p_usuario_accion_id)
        RETURNING constancia_id INTO v_id;
    ELSE
        IF v_a.medico_id <> v_medico THEN
            PERFORM cfg.fn_error('51456', 'La incapacidad la emite solo el médico que hizo la atención.', 'NO_AUTORIZADO');
        END IF;
        IF v_a.fecha::date < cfg.fn_ahora()::date - 7 THEN
            PERFORM cfg.fn_error('51459', 'La incapacidad se emite solo para atenciones de los últimos 7 días.');
        END IF;
        IF p_dias_reposo IS NULL OR p_dias_reposo NOT BETWEEN 1 AND 90 THEN
            PERFORM cfg.fn_error('51460', 'Los días de reposo deben ser de 1 a 90.');
        END IF;
        v_inicio := coalesce(p_fecha_inicio, v_a.fecha::date);
        IF v_inicio < v_a.fecha::date OR v_inicio > v_a.fecha::date + 7 THEN
            PERFORM cfg.fn_error('51461', 'La fecha de inicio va desde la fecha de la atención hasta 7 días después ('
                || to_char(v_a.fecha::date, 'DD/MM/YYYY') || ' a ' || to_char(v_a.fecha::date + 7, 'DD/MM/YYYY') || ').');
        END IF;
        INSERT INTO cli.constancia (tipo, atencion_id, paciente_id, medico_id, sucursal_id, texto, dias_reposo, fecha_inicio,
                                    fecha_fin, usuario_creacion_id)
        VALUES ('INCAPACIDAD', p_atencion_id, v_a.paciente_id, v_medico, p_sucursal_id, v_texto, p_dias_reposo, v_inicio,
                v_inicio + p_dias_reposo - 1, p_usuario_accion_id)
        RETURNING constancia_id INTO v_id;
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-02', 'CREAR', 'cli.constancia', v_id,
        jsonb_build_object('antes', NULL, 'despues', cli.fn_constancia_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- CLI-02 · ANULAR con motivo. 51462 no existe, 51463 ya anulada, 51464 motivo, 51465 ni el emisor ni el administrador.
CREATE FUNCTION cli.fn_constancia_anular(p_id integer, p_motivo varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_c     cli.constancia;
    v_antes jsonb;
BEGIN
    SELECT * INTO v_c FROM cli.constancia WHERE constancia_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51462', 'La constancia no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_c.usuario_creacion_id <> p_usuario_accion_id AND NOT seg.fn_usuario_es_administrador(p_usuario_accion_id) THEN
        PERFORM cfg.fn_error('51465', 'Solo quien emitió la constancia o el administrador pueden anularla.', 'NO_AUTORIZADO');
    END IF;
    IF v_c.estado = 'ANULADA' THEN
        PERFORM cfg.fn_error('51463', 'La constancia ya está anulada.');
    END IF;
    IF nullif(btrim(p_motivo), '') IS NULL OR length(btrim(p_motivo)) > 500 THEN
        PERFORM cfg.fn_error('51464', 'El motivo de la anulación es obligatorio (hasta 500 caracteres).');
    END IF;

    v_antes := cli.fn_constancia_json(p_id);
    UPDATE cli.constancia
       SET estado = 'ANULADA', motivo_anulacion = btrim(p_motivo), fecha_anulacion = cfg.fn_ahora(),
           usuario_anulacion_id = p_usuario_accion_id
     WHERE constancia_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-02', 'ANULAR', 'cli.constancia', p_id,
        jsonb_build_object('antes', v_antes, 'despues', cli.fn_constancia_json(p_id)), p_direccion_ip);
END
$$;

-- IMP-04 (CLI-02 · IMPRIMIR). 51462 no existe, 51466 anulada. Médico con firma y sello; sin montos.
CREATE FUNCTION cli.fn_constancia_imprimir(p_id integer, p_usuario_accion_id integer, p_direccion_ip varchar)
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
        'encabezado', cli.fn_encabezado_impresion(),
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

-- ---------------------------------------------------------------------------
-- IMP-02 e IMP-03: las notas de cada atención (F4B-12 dejó la lista vacía)
-- ---------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION cli.fn_atencion_impresion(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
        'atencionId', a.atencion_id, 'fecha', a.fecha, 'medico', cli.fn_medico_impresion(a.medico_id, false),
        'motivo', a.motivo, 'signos', cli.fn_atencion_signos(a.atencion_id), 'examen', a.examen,
        'diagnostico', a.diagnostico, 'tratamiento', a.tratamiento,
        'notas', (SELECT coalesce(jsonb_agg(jsonb_build_object('fecha', n.fecha, 'texto', n.texto, 'autor', n.autor)
                                            ORDER BY n.fecha, n.nota_aclaratoria_id), '[]'::jsonb)
                  FROM cli.fn_nota_listar(a.atencion_id) n))
    FROM cli.atencion a
    WHERE a.atencion_id = p_id
$$;

-- IMP-03: además, las constancias del rango (las anuladas, en una línea con su motivo).
CREATE OR REPLACE FUNCTION cli.fn_expediente_imprimir(p_paciente_id integer, p_desde date, p_hasta date, p_usuario_accion_id integer,
                                                      p_direccion_ip varchar)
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
        'constancias', (
            SELECT coalesce(jsonb_agg(jsonb_build_object('numero', c.numero, 'tipo', c.tipo, 'fecha', c.fecha,
                                                         'medico', cat.fn_medico_nombre_mostrar(m.titulo, m.nombre),
                                                         'diasReposo', c.dias_reposo, 'fechaInicio', c.fecha_inicio,
                                                         'fechaFin', c.fecha_fin, 'estado', c.estado,
                                                         'motivoAnulacion', c.motivo_anulacion)
                                      ORDER BY c.fecha, c.numero), '[]'::jsonb)
            FROM cli.constancia c JOIN cat.medico m ON m.medico_id = c.medico_id
            WHERE c.paciente_id = p_paciente_id AND c.fecha::date BETWEEN p_desde AND p_hasta),
        'adjuntos', (
            SELECT coalesce(jsonb_agg(jsonb_build_object('nombreArchivo', d.nombre_archivo, 'descripcion', d.descripcion,
                                                         'fecha', d.fecha_creacion, 'estado', d.estado)
                                      ORDER BY d.fecha_creacion, d.adjunto_id), '[]'::jsonb)
            FROM cli.adjunto d
            WHERE d.paciente_id = p_paciente_id AND d.fecha_creacion::date BETWEEN p_desde AND p_hasta));
END
$$;

-- ---------------------------------------------------------------------------
-- CLI-05: eventos NOTA (referencia = la atención) y CONSTANCIA. Misma firma (la usa la API).
-- ---------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION cli.fn_historial_listar(p_paciente_id integer, p_desde date, p_hasta date, p_limite integer,
                                                   p_documentos boolean, p_insumos boolean)
RETURNS TABLE (fecha timestamp, tipo varchar, referencia_id integer, titulo varchar, detalle varchar, medico_nombre varchar,
               estado varchar, monto numeric, sucursal varchar, total_filas bigint)
LANGUAGE sql
STABLE
AS $$
    WITH eventos AS (
        SELECT a.fecha, 'ATENCION'::varchar AS tipo, a.atencion_id AS referencia_id, a.motivo AS titulo,
               a.diagnostico AS detalle, cat.fn_medico_nombre_mostrar(m.titulo, m.nombre) AS medico_nombre,
               NULL::varchar AS estado, NULL::numeric AS monto, NULL::varchar AS sucursal
        FROM cli.atencion a
        JOIN cat.medico m ON m.medico_id = a.medico_id
        WHERE a.paciente_id = p_paciente_id
        UNION ALL
        SELECT r.fecha, 'RECETA', r.receta_id, ('Receta n.º ' || r.numero)::varchar,
               (SELECT string_agg(l.medicamento, ', ' ORDER BY l.orden) FROM cli.receta_linea l WHERE l.receta_id = r.receta_id)::varchar,
               cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), r.estado, NULL, NULL
        FROM cli.receta r
        JOIN cli.atencion a ON a.atencion_id = r.atencion_id
        JOIN cat.medico m ON m.medico_id = a.medico_id
        WHERE a.paciente_id = p_paciente_id
        UNION ALL
        SELECT n.fecha, 'NOTA', n.atencion_id,
               ('Nota aclaratoria de la atención del ' || to_char(a.fecha, 'DD/MM/YYYY'))::varchar,
               n.texto, coalesce(cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), u.nombre_completo)::varchar, NULL, NULL, NULL
        FROM cli.nota_aclaratoria n
        JOIN cli.atencion a ON a.atencion_id = n.atencion_id
        JOIN seg.usuario u ON u.usuario_id = n.usuario_creacion_id
        LEFT JOIN cat.medico m ON m.medico_id = n.medico_id
        WHERE a.paciente_id = p_paciente_id
        UNION ALL
        SELECT c.fecha, 'CONSTANCIA', c.constancia_id,
               (CASE c.tipo WHEN 'INCAPACIDAD' THEN 'Incapacidad n.º ' ELSE 'Constancia n.º ' END || c.numero)::varchar,
               CASE WHEN c.estado = 'ANULADA' THEN ('Anulada: ' || c.motivo_anulacion)
                    WHEN c.tipo = 'INCAPACIDAD' THEN (c.dias_reposo || CASE WHEN c.dias_reposo = 1 THEN ' día' ELSE ' días' END
                        || ' de reposo, del ' || to_char(c.fecha_inicio, 'DD/MM/YYYY') || ' al ' || to_char(c.fecha_fin, 'DD/MM/YYYY'))
                    ELSE left(c.texto, 300) END::varchar,
               cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), c.estado, NULL, NULL
        FROM cli.constancia c
        JOIN cat.medico m ON m.medico_id = c.medico_id
        WHERE c.paciente_id = p_paciente_id
        UNION ALL
        SELECT d.fecha, d.tipo, d.documento_id, fac.fn_documento_nombre(d.tipo, d.numero_documento),
               (SELECT string_agg(f.nombre || ' L ' || to_char(x.monto, 'FM999,999,990.00'), ' · ' ORDER BY x.orden)
                FROM fac.documento_pago x JOIN cat.forma_pago f ON f.forma_pago_id = x.forma_pago_id
                WHERE x.documento_id = d.documento_id)::varchar,
               cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), d.estado, d.total, s.nombre
        FROM fac.documento d
        JOIN cfg.sucursal s ON s.sucursal_id = d.sucursal_id
        LEFT JOIN cat.medico m ON m.medico_id = d.medico_id
        WHERE p_documentos AND d.paciente_id = p_paciente_id
        UNION ALL
        SELECT c.fecha_creacion, 'CONSUMO', c.consumo_id, ('Consumo N.º ' || c.consumo_id)::varchar,
               (SELECT string_agg(ar.nombre || ' × ' || l.cantidad, ' · ' ORDER BY l.orden)
                FROM egr.consumo_linea l JOIN cat.articulo ar ON ar.articulo_id = l.articulo_id
                WHERE l.consumo_id = c.consumo_id)::varchar,
               cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), c.estado, c.total, s.nombre
        FROM egr.consumo c
        JOIN cfg.sucursal s ON s.sucursal_id = c.sucursal_id
        LEFT JOIN cli.atencion a ON a.atencion_id = c.atencion_id
        LEFT JOIN cat.medico m ON m.medico_id = a.medico_id
        WHERE p_insumos AND c.paciente_id = p_paciente_id
    )
    SELECT e.fecha, e.tipo, e.referencia_id, e.titulo, e.detalle, e.medico_nombre, e.estado, e.monto, e.sucursal,
           count(*) OVER ()
    FROM eventos e
    WHERE e.fecha::date BETWEEN p_desde AND p_hasta
    ORDER BY e.fecha DESC, e.tipo, e.referencia_id DESC
    LIMIT p_limite
$$;

-- ---------------------------------------------------------------------------
-- Eliminar historial clínico: también notas y constancias, contadas en la bitácora.
-- ---------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION cli.fn_historial_eliminar(p_paciente_id integer, p_motivo varchar, p_nombre varchar,
                                                     p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS jsonb
LANGUAGE plpgsql
AS $$
DECLARE
    v_p            pac.paciente;
    v_claves       jsonb;
    v_conteos      jsonb;
    v_lineas       integer;
    v_recetas      integer;
    v_notas        integer;
    v_constancias  integer;
    v_adjuntos     integer;
    v_atenciones   integer;
    v_antecedentes integer;
BEGIN
    SELECT * INTO v_p FROM pac.paciente WHERE paciente_id = p_paciente_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51301', 'El paciente no existe.', 'NO_ENCONTRADO');
    END IF;
    IF nullif(btrim(p_motivo), '') IS NULL OR length(btrim(p_motivo)) > 500 THEN
        PERFORM cfg.fn_error('51441', 'El motivo de la eliminación es obligatorio (hasta 500 caracteres).');
    END IF;
    IF cfg.fn_texto_clave(coalesce(p_nombre, '')) <> cfg.fn_texto_clave(v_p.nombres || ' ' || v_p.apellidos) THEN
        PERFORM cfg.fn_error('51442', 'Para confirmar, escriba el nombre completo del paciente tal como aparece en el expediente.');
    END IF;

    -- Las atenciones también: una receta, nota, constancia o adjunto que se esté creando sobre ellas espera o termina antes.
    PERFORM 1 FROM cli.atencion WHERE paciente_id = p_paciente_id FOR UPDATE;

    SELECT coalesce(jsonb_agg(a.clave ORDER BY a.adjunto_id), '[]'::jsonb) INTO v_claves
      FROM cli.adjunto a WHERE a.paciente_id = p_paciente_id;

    PERFORM set_config('cli.eliminando_historial', 'si', true);
    DELETE FROM cli.receta_linea l
     USING cli.receta r, cli.atencion a
     WHERE l.receta_id = r.receta_id AND r.atencion_id = a.atencion_id AND a.paciente_id = p_paciente_id;
    GET DIAGNOSTICS v_lineas = ROW_COUNT;
    DELETE FROM cli.receta r
     USING cli.atencion a
     WHERE r.atencion_id = a.atencion_id AND a.paciente_id = p_paciente_id;
    GET DIAGNOSTICS v_recetas = ROW_COUNT;
    DELETE FROM cli.nota_aclaratoria n
     USING cli.atencion a
     WHERE n.atencion_id = a.atencion_id AND a.paciente_id = p_paciente_id;
    GET DIAGNOSTICS v_notas = ROW_COUNT;
    DELETE FROM cli.constancia WHERE paciente_id = p_paciente_id;
    GET DIAGNOSTICS v_constancias = ROW_COUNT;
    PERFORM set_config('cli.eliminando_historial', '', true);

    DELETE FROM cli.adjunto WHERE paciente_id = p_paciente_id;
    GET DIAGNOSTICS v_adjuntos = ROW_COUNT;
    DELETE FROM cli.atencion WHERE paciente_id = p_paciente_id;
    GET DIAGNOSTICS v_atenciones = ROW_COUNT;
    DELETE FROM cli.antecedente WHERE paciente_id = p_paciente_id;
    GET DIAGNOSTICS v_antecedentes = ROW_COUNT;

    v_conteos := jsonb_build_object('antecedentes', v_antecedentes, 'atenciones', v_atenciones, 'recetas', v_recetas,
                                    'lineasReceta', v_lineas, 'notas', v_notas, 'constancias', v_constancias,
                                    'adjuntos', v_adjuntos);
    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-05', 'ELIMINAR', 'pac.paciente', p_paciente_id,
        jsonb_build_object('motivo', btrim(p_motivo), 'borrados', v_conteos), p_direccion_ip);

    RETURN v_conteos || jsonb_build_object('claves', v_claves);
END
$$;
