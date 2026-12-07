-- V014: MNT-01 Médicos y "ligar a un médico" en SEG-02 (especificación §4.1 y §4.3; F3B-1).
--   - Título opcional (Dr., Dra.) para las impresiones, nombre único (F3B-8), especialidad
--     opcional, colegiación opcional y única si se llena, teléfono, firma y sello (PNG o JPEG
--     de hasta 512 KB; la API valida el tipo real por los bytes, la base el tipo y el tamaño).
--   - seg.usuario.medico_id: un usuario se liga a un solo médico y un médico a un solo usuario.
--     No se liga un médico inactivo; desactivar un médico no quita el vínculo.
--   - Todo cambio va a la bitácora con antes y después (las imágenes como {tipo, bytes}).
-- Errores 512xx (catálogos) y 510xx (el vínculo, que es de SEG-02).

-- ---------------------------------------------------------------------------
-- MNT-01 Médicos
-- ---------------------------------------------------------------------------
CREATE TABLE cat.medico (
    medico_id               integer      GENERATED ALWAYS AS IDENTITY,
    titulo                  varchar(20),
    nombre                  varchar(150) NOT NULL,
    especialidad            varchar(100),
    numero_colegiacion      varchar(30),
    telefono                varchar(50),
    firma                   bytea,
    firma_tipo_mime         varchar(20),
    sello                   bytea,
    sello_tipo_mime         varchar(20),
    activo                  boolean      NOT NULL DEFAULT true,
    fecha_creacion          timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_medico PRIMARY KEY (medico_id),
    CONSTRAINT fk_medico_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_medico_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_medico_titulo CHECK (btrim(titulo) <> ''),
    CONSTRAINT ck_medico_nombre CHECK (btrim(nombre) <> ''),
    CONSTRAINT ck_medico_numero_colegiacion CHECK (btrim(numero_colegiacion) <> ''),
    CONSTRAINT ck_medico_firma CHECK (
        (firma IS NULL AND firma_tipo_mime IS NULL)
        OR (firma IS NOT NULL AND firma_tipo_mime IN ('image/png', 'image/jpeg') AND octet_length(firma) <= 524288)),
    CONSTRAINT ck_medico_sello CHECK (
        (sello IS NULL AND sello_tipo_mime IS NULL)
        OR (sello IS NOT NULL AND sello_tipo_mime IN ('image/png', 'image/jpeg') AND octet_length(sello) <= 524288))
);

CREATE UNIQUE INDEX uq_medico_nombre ON cat.medico (cfg.fn_texto_clave(nombre));
CREATE UNIQUE INDEX uq_medico_numero_colegiacion ON cat.medico (lower(numero_colegiacion)) WHERE numero_colegiacion IS NOT NULL;

COMMENT ON TABLE cat.medico IS 'Médicos (MNT-01). Firma y sello para las impresiones clínicas.';
COMMENT ON COLUMN cat.medico.titulo IS 'Opcional: Dr., Dra. Va antes del nombre en las impresiones.';

-- Nombre como se imprime: "Dra. Ana López".
CREATE FUNCTION cat.fn_medico_nombre_mostrar(p_titulo varchar, p_nombre varchar)
RETURNS varchar
LANGUAGE sql
IMMUTABLE
AS $$
    SELECT CASE WHEN nullif(btrim(p_titulo), '') IS NULL THEN p_nombre ELSE btrim(p_titulo) || ' ' || p_nombre END
$$;

-- ---------------------------------------------------------------------------
-- Vínculo usuario → médico (SEG-02)
-- ---------------------------------------------------------------------------
ALTER TABLE seg.usuario
    ADD COLUMN medico_id integer,
    ADD CONSTRAINT fk_usuario_medico_id FOREIGN KEY (medico_id) REFERENCES cat.medico (medico_id);

-- Un médico, un solo usuario.
CREATE UNIQUE INDEX uq_usuario_medico_id ON seg.usuario (medico_id) WHERE medico_id IS NOT NULL;

COMMENT ON COLUMN seg.usuario.medico_id IS 'Médico ligado al usuario (SEG-02). Un médico se liga a un solo usuario.';

-- La foto del usuario en la bitácora incluye ahora su médico.
CREATE OR REPLACE FUNCTION seg.fn_usuario_json(p_usuario_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
        'nombreUsuario', u.nombre_usuario,
        'nombreCompleto', u.nombre_completo,
        'correo', u.correo,
        'rolId', u.rol_id,
        'rol', r.nombre,
        'activo', u.activo,
        'debeCambiarContrasena', u.debe_cambiar_contrasena,
        'medicoId', u.medico_id,
        'medico', m.nombre)
    FROM seg.usuario u
    JOIN seg.rol r ON r.rol_id = u.rol_id
    LEFT JOIN cat.medico m ON m.medico_id = u.medico_id
    WHERE u.usuario_id = p_usuario_id
$$;

-- ---------------------------------------------------------------------------
-- Médicos: consulta (MNT-01 · VER)
-- ---------------------------------------------------------------------------
CREATE FUNCTION cat.fn_medico_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
        'titulo', m.titulo, 'nombre', m.nombre, 'especialidad', m.especialidad,
        'numeroColegiacion', m.numero_colegiacion, 'telefono', m.telefono, 'activo', m.activo,
        'firma', CASE WHEN m.firma IS NULL THEN NULL
                      ELSE jsonb_build_object('tipo', m.firma_tipo_mime, 'bytes', octet_length(m.firma)) END,
        'sello', CASE WHEN m.sello IS NULL THEN NULL
                      ELSE jsonb_build_object('tipo', m.sello_tipo_mime, 'bytes', octet_length(m.sello)) END)
    FROM cat.medico m
    WHERE m.medico_id = p_id
$$;

-- Listado con tope, sin las imágenes (solo si las tiene) y con el usuario ligado.
CREATE FUNCTION cat.fn_medico_listar(p_texto varchar, p_activo boolean, p_limite integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    medico_id          integer,
    titulo             varchar,
    nombre             varchar,
    nombre_mostrar     varchar,
    especialidad       varchar,
    numero_colegiacion varchar,
    telefono           varchar,
    tiene_firma        boolean,
    tiene_sello        boolean,
    activo             boolean,
    usuario_id         integer,
    nombre_usuario     varchar,
    total_filas        bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT m.medico_id, m.titulo, m.nombre, cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), m.especialidad,
           m.numero_colegiacion, m.telefono, m.firma IS NOT NULL, m.sello IS NOT NULL, m.activo,
           u.usuario_id, u.nombre_usuario, count(*) OVER ()
    FROM cat.medico m
    LEFT JOIN seg.usuario u ON u.medico_id = m.medico_id
    WHERE (p_id IS NULL OR m.medico_id = p_id)
      AND (p_activo IS NULL OR m.activo = p_activo)
      AND cfg.fn_texto_contiene(m.nombre || ' ' || coalesce(m.especialidad, '') || ' ' || coalesce(m.numero_colegiacion, ''), p_texto)
    ORDER BY cfg.fn_texto_clave(m.nombre), m.medico_id
    LIMIT p_limite
$$;

-- Firma y sello de un médico.
CREATE FUNCTION cat.fn_medico_imagenes(p_id integer)
RETURNS TABLE (firma bytea, firma_tipo_mime varchar, sello bytea, sello_tipo_mime varchar)
LANGUAGE sql
STABLE
AS $$
    SELECT m.firma, m.firma_tipo_mime, m.sello, m.sello_tipo_mime FROM cat.medico m WHERE m.medico_id = p_id
$$;

-- ---------------------------------------------------------------------------
-- Médicos: crear, editar, estado e imágenes
-- ---------------------------------------------------------------------------
CREATE FUNCTION cat.fn_medico_validar(p_id integer, p_nombre varchar, p_numero_colegiacion varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    IF nullif(btrim(p_nombre), '') IS NULL THEN
        PERFORM cfg.fn_error('51202', 'El nombre es obligatorio.');
    END IF;
    IF EXISTS (SELECT 1 FROM cat.medico m
               WHERE cfg.fn_texto_clave(m.nombre) = cfg.fn_texto_clave(p_nombre) AND m.medico_id IS DISTINCT FROM p_id) THEN
        PERFORM cfg.fn_error('51203', 'Ya existe un médico con ese nombre.');
    END IF;
    IF nullif(btrim(p_numero_colegiacion), '') IS NOT NULL
       AND EXISTS (SELECT 1 FROM cat.medico m
                   WHERE lower(m.numero_colegiacion) = lower(btrim(p_numero_colegiacion))
                     AND m.medico_id IS DISTINCT FROM p_id) THEN
        PERFORM cfg.fn_error('51217', 'Ya existe un médico con el número de colegiación ' || btrim(p_numero_colegiacion) || '.');
    END IF;
END
$$;

CREATE FUNCTION cat.fn_medico_crear(
    p_titulo             varchar,
    p_nombre             varchar,
    p_especialidad       varchar,
    p_numero_colegiacion varchar,
    p_telefono           varchar,
    p_usuario_accion_id  integer,
    p_direccion_ip       varchar
)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_id integer;
BEGIN
    PERFORM cat.fn_medico_validar(NULL, p_nombre, p_numero_colegiacion);
    INSERT INTO cat.medico (titulo, nombre, especialidad, numero_colegiacion, telefono, usuario_creacion_id)
    VALUES (nullif(btrim(p_titulo), ''), btrim(p_nombre), nullif(btrim(p_especialidad), ''),
            nullif(btrim(p_numero_colegiacion), ''), nullif(btrim(p_telefono), ''), p_usuario_accion_id)
    RETURNING medico_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-01', 'CREAR', 'cat.medico', v_id,
        jsonb_build_object('antes', NULL, 'despues', cat.fn_medico_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

CREATE FUNCTION cat.fn_medico_editar(
    p_id                 integer,
    p_titulo             varchar,
    p_nombre             varchar,
    p_especialidad       varchar,
    p_numero_colegiacion varchar,
    p_telefono           varchar,
    p_usuario_accion_id  integer,
    p_direccion_ip       varchar
)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_antes jsonb;
BEGIN
    PERFORM 1 FROM cat.medico WHERE medico_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51216', 'El médico no existe.', 'NO_ENCONTRADO');
    END IF;
    PERFORM cat.fn_medico_validar(p_id, p_nombre, p_numero_colegiacion);

    v_antes := cat.fn_medico_json(p_id);
    UPDATE cat.medico
       SET titulo                  = nullif(btrim(p_titulo), ''),
           nombre                  = btrim(p_nombre),
           especialidad            = nullif(btrim(p_especialidad), ''),
           numero_colegiacion      = nullif(btrim(p_numero_colegiacion), ''),
           telefono                = nullif(btrim(p_telefono), ''),
           fecha_modificacion      = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE medico_id = p_id;

    IF v_antes <> cat.fn_medico_json(p_id) THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-01', 'EDITAR', 'cat.medico', p_id,
            jsonb_build_object('antes', v_antes, 'despues', cat.fn_medico_json(p_id)), p_direccion_ip);
    END IF;
END
$$;

-- MNT-01 · EDITAR: activar o desactivar. Desactivar no quita el vínculo con su usuario (F3B-1).
CREATE FUNCTION cat.fn_medico_cambiar_estado(p_id integer, p_activo boolean, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_m     cat.medico;
    v_antes jsonb;
BEGIN
    SELECT * INTO v_m FROM cat.medico WHERE medico_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51216', 'El médico no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_m.activo = p_activo THEN
        RETURN;
    END IF;

    v_antes := cat.fn_medico_json(p_id);
    UPDATE cat.medico
       SET activo = p_activo, fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE medico_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-01', CASE WHEN p_activo THEN 'ACTIVAR' ELSE 'DESACTIVAR' END,
        'cat.medico', p_id, jsonb_build_object('antes', v_antes, 'despues', cat.fn_medico_json(p_id)), p_direccion_ip);
END
$$;

-- MNT-01 · EDITAR: p_tipo FIRMA | SELLO; p_imagen NULL quita la imagen.
CREATE FUNCTION cat.fn_medico_imagen_guardar(
    p_id                integer,
    p_tipo              varchar,
    p_imagen            bytea,
    p_tipo_mime         varchar,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_antes jsonb;
BEGIN
    IF p_tipo IS NULL OR p_tipo NOT IN ('FIRMA', 'SELLO') THEN
        PERFORM cfg.fn_error('51218', 'La imagen debe ser la firma o el sello.');
    END IF;
    IF p_imagen IS NOT NULL AND (p_tipo_mime IS NULL OR p_tipo_mime NOT IN ('image/png', 'image/jpeg')) THEN
        PERFORM cfg.fn_error('51218', 'La imagen debe ser PNG o JPEG.');
    END IF;
    IF p_imagen IS NOT NULL AND octet_length(p_imagen) > 524288 THEN
        PERFORM cfg.fn_error('51218', 'La imagen no puede pesar más de 512 KB.');
    END IF;

    PERFORM 1 FROM cat.medico WHERE medico_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51216', 'El médico no existe.', 'NO_ENCONTRADO');
    END IF;

    v_antes := cat.fn_medico_json(p_id);
    IF p_tipo = 'FIRMA' THEN
        UPDATE cat.medico
           SET firma = p_imagen, firma_tipo_mime = CASE WHEN p_imagen IS NULL THEN NULL ELSE p_tipo_mime END,
               fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
         WHERE medico_id = p_id;
    ELSE
        UPDATE cat.medico
           SET sello = p_imagen, sello_tipo_mime = CASE WHEN p_imagen IS NULL THEN NULL ELSE p_tipo_mime END,
               fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
         WHERE medico_id = p_id;
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-01', 'EDITAR', 'cat.medico', p_id,
        jsonb_build_object('cambio', p_tipo, 'antes', v_antes, 'despues', cat.fn_medico_json(p_id)), p_direccion_ip);
END
$$;

-- ---------------------------------------------------------------------------
-- SEG-02: ligar un usuario a un médico (p_medico_id NULL lo desliga)
-- ---------------------------------------------------------------------------
-- Devuelve p_usuario_id para poder encadenarla con fn_usuario_crear en una sola sentencia.
CREATE FUNCTION seg.fn_usuario_medico_ligar(
    p_usuario_id        integer,
    p_medico_id         integer,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_u     seg.usuario;
    v_m     cat.medico;
    v_otro  varchar;
    v_antes jsonb;
BEGIN
    SELECT * INTO v_u FROM seg.usuario WHERE usuario_id = p_usuario_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51003', 'El usuario no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_u.medico_id IS NOT DISTINCT FROM p_medico_id THEN
        RETURN p_usuario_id;
    END IF;

    IF p_medico_id IS NOT NULL THEN
        -- FOR SHARE: el médico no cambia de estado mientras se liga
        SELECT * INTO v_m FROM cat.medico WHERE medico_id = p_medico_id FOR SHARE;
        IF NOT FOUND THEN
            PERFORM cfg.fn_error('51216', 'El médico no existe.', 'NO_ENCONTRADO');
        END IF;
        IF NOT v_m.activo THEN
            PERFORM cfg.fn_error('51011', 'El médico "' || v_m.nombre || '" está inactivo y no se puede ligar.');
        END IF;
        SELECT u.nombre_usuario INTO v_otro FROM seg.usuario u
        WHERE u.medico_id = p_medico_id AND u.usuario_id <> p_usuario_id;
        IF FOUND THEN
            PERFORM cfg.fn_error('51012', 'El médico "' || v_m.nombre || '" ya está ligado al usuario ' || v_otro || '.');
        END IF;
    END IF;

    v_antes := seg.fn_usuario_json(p_usuario_id);
    UPDATE seg.usuario
       SET medico_id = p_medico_id, fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE usuario_id = p_usuario_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'SEG-02', 'EDITAR', 'seg.usuario', p_usuario_id,
        jsonb_build_object('cambio', 'MEDICO', 'antes', v_antes, 'despues', seg.fn_usuario_json(p_usuario_id)), p_direccion_ip);
    RETURN p_usuario_id;
END
$$;

-- Vínculos usuario → médico (SEG-02 los muestra en el listado de usuarios).
CREATE FUNCTION seg.fn_usuario_medico_listar()
RETURNS TABLE (usuario_id integer, medico_id integer, medico_nombre varchar, medico_activo boolean)
LANGUAGE sql
STABLE
AS $$
    SELECT u.usuario_id, m.medico_id, cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), m.activo
    FROM seg.usuario u
    JOIN cat.medico m ON m.medico_id = u.medico_id
$$;
