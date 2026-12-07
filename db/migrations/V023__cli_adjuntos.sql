-- V023: CLI-04 Adjuntos (especificación §4.5 y §10.4; decisiones F4B-9 y F4B-11).
--   - PDF, JPG o PNG de hasta 10 MB. El archivo vive en el almacén de la API (IAlmacenArchivos);
--     aquí solo van los metadatos: nombre, tipo, tamaño, clave en el almacén y estado.
--   - Se anulan con motivo y el archivo se conserva. Nada se borra.
--   - Bitácora: subir (CREAR), anular (ANULAR) y cada descarga (DESCARGAR).
-- Errores 514xx.

CREATE TABLE cli.adjunto (
    adjunto_id           integer      GENERATED ALWAYS AS IDENTITY,
    paciente_id          integer      NOT NULL,
    atencion_id          integer,
    nombre_archivo       varchar(255) NOT NULL,
    tipo_mime            varchar(50)  NOT NULL,
    tamano_bytes         integer      NOT NULL,
    clave                varchar(200) NOT NULL,
    descripcion          varchar(300),
    estado               varchar(10)  NOT NULL DEFAULT 'VIGENTE',
    motivo_anulacion     varchar(500),
    fecha_anulacion      timestamp(0),
    usuario_anulacion_id integer,
    fecha_creacion       timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id  integer,
    CONSTRAINT pk_adjunto PRIMARY KEY (adjunto_id),
    CONSTRAINT uq_adjunto_clave UNIQUE (clave),
    CONSTRAINT fk_adjunto_paciente_id FOREIGN KEY (paciente_id) REFERENCES pac.paciente (paciente_id),
    CONSTRAINT fk_adjunto_atencion_id FOREIGN KEY (atencion_id) REFERENCES cli.atencion (atencion_id),
    CONSTRAINT fk_adjunto_usuario_anulacion_id FOREIGN KEY (usuario_anulacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_adjunto_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_adjunto_tipo_mime CHECK (tipo_mime IN ('application/pdf', 'image/jpeg', 'image/png')),
    CONSTRAINT ck_adjunto_tamano CHECK (tamano_bytes BETWEEN 1 AND 10485760),
    CONSTRAINT ck_adjunto_nombre CHECK (btrim(nombre_archivo) <> ''),
    CONSTRAINT ck_adjunto_estado CHECK (estado IN ('VIGENTE', 'ANULADO')),
    CONSTRAINT ck_adjunto_anulacion CHECK (
        (estado = 'VIGENTE' AND motivo_anulacion IS NULL AND fecha_anulacion IS NULL)
        OR (estado = 'ANULADO' AND btrim(motivo_anulacion) <> '' AND fecha_anulacion IS NOT NULL))
);

CREATE INDEX ix_adjunto_paciente_id ON cli.adjunto (paciente_id);

COMMENT ON TABLE cli.adjunto IS
    'Adjuntos clínicos (CLI-04): metadatos; el archivo está en el almacén de la API con la clave. Se anulan con motivo.';

CREATE FUNCTION cli.fn_adjunto_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('pacienteId', a.paciente_id, 'atencionId', a.atencion_id, 'nombreArchivo', a.nombre_archivo,
                              'tipoMime', a.tipo_mime, 'tamanoBytes', a.tamano_bytes, 'descripcion', a.descripcion,
                              'estado', a.estado, 'motivoAnulacion', a.motivo_anulacion)
    FROM cli.adjunto a
    WHERE a.adjunto_id = p_id
$$;

-- Adjuntos de un paciente (o uno, con p_id), del más reciente al más antiguo. Sin la clave.
CREATE FUNCTION cli.fn_adjunto_listar(p_paciente_id integer, p_limite integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    adjunto_id       integer,
    paciente_id      integer,
    atencion_id      integer,
    atencion_fecha   timestamp,
    nombre_archivo   varchar,
    tipo_mime        varchar,
    tamano_bytes     integer,
    descripcion      varchar,
    estado           varchar,
    motivo_anulacion varchar,
    fecha_anulacion  timestamp,
    fecha_creacion   timestamp,
    total_filas      bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT a.adjunto_id, a.paciente_id, a.atencion_id, t.fecha, a.nombre_archivo, a.tipo_mime, a.tamano_bytes, a.descripcion,
           a.estado, a.motivo_anulacion, a.fecha_anulacion, a.fecha_creacion, count(*) OVER ()
    FROM cli.adjunto a
    LEFT JOIN cli.atencion t ON t.atencion_id = a.atencion_id
    WHERE (p_id IS NOT NULL AND a.adjunto_id = p_id)
       OR (p_id IS NULL AND a.paciente_id = p_paciente_id)
    ORDER BY a.fecha_creacion DESC, a.adjunto_id DESC
    LIMIT p_limite
$$;

-- CLI-04 · CREAR. La API ya guardó el archivo con p_clave; si esto falla, la API lo quita.
CREATE FUNCTION cli.fn_adjunto_crear(
    p_paciente_id integer, p_atencion_id integer, p_nombre_archivo varchar, p_tipo_mime varchar, p_tamano_bytes integer,
    p_clave varchar, p_descripcion varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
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

    INSERT INTO cli.adjunto (paciente_id, atencion_id, nombre_archivo, tipo_mime, tamano_bytes, clave, descripcion,
                             usuario_creacion_id)
    VALUES (p_paciente_id, p_atencion_id, left(btrim(p_nombre_archivo), 255), p_tipo_mime, p_tamano_bytes, p_clave,
            nullif(btrim(p_descripcion), ''), p_usuario_accion_id)
    RETURNING adjunto_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-04', 'CREAR', 'cli.adjunto', v_id,
        jsonb_build_object('antes', NULL, 'despues', cli.fn_adjunto_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- CLI-04 · ANULAR con motivo; el archivo se conserva. 51430, 51434, 51435.
CREATE FUNCTION cli.fn_adjunto_anular(p_id integer, p_motivo varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_estado varchar;
    v_antes  jsonb;
BEGIN
    SELECT estado INTO v_estado FROM cli.adjunto WHERE adjunto_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51430', 'El adjunto no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_estado = 'ANULADO' THEN
        PERFORM cfg.fn_error('51434', 'El adjunto ya está anulado.');
    END IF;
    IF nullif(btrim(p_motivo), '') IS NULL THEN
        PERFORM cfg.fn_error('51435', 'El motivo de la anulación es obligatorio.');
    END IF;

    v_antes := cli.fn_adjunto_json(p_id);
    UPDATE cli.adjunto
       SET estado = 'ANULADO', motivo_anulacion = btrim(p_motivo), fecha_anulacion = cfg.fn_ahora(),
           usuario_anulacion_id = p_usuario_accion_id
     WHERE adjunto_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-04', 'ANULAR', 'cli.adjunto', p_id,
        jsonb_build_object('antes', v_antes, 'despues', cli.fn_adjunto_json(p_id)), p_direccion_ip);
END
$$;

-- CLI-04 · VER: datos para descargar el archivo, con su registro en la bitácora (F4B-9). Un
-- adjunto anulado también se descarga: el archivo se conserva para consulta.
CREATE FUNCTION cli.fn_adjunto_descargar(p_id integer, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS TABLE (clave varchar, nombre_archivo varchar, tipo_mime varchar, tamano_bytes integer)
LANGUAGE plpgsql
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM cli.adjunto a WHERE a.adjunto_id = p_id) THEN
        PERFORM cfg.fn_error('51430', 'El adjunto no existe.', 'NO_ENCONTRADO');
    END IF;
    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-04', 'DESCARGAR', 'cli.adjunto', p_id,
        jsonb_build_object('nombreArchivo', (SELECT a.nombre_archivo FROM cli.adjunto a WHERE a.adjunto_id = p_id)),
        p_direccion_ip);
    RETURN QUERY
    SELECT a.clave, a.nombre_archivo, a.tipo_mime, a.tamano_bytes FROM cli.adjunto a WHERE a.adjunto_id = p_id;
END
$$;
