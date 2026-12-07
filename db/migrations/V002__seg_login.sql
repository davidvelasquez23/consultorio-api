-- V002: roles, usuarios, bitácora y funciones del login (SEG-01).
-- Reglas (especificación §4.1):
--   - 5 contraseñas incorrectas seguidas bloquean la cuenta 15 minutos (423).
--   - Un login exitoso reinicia el contador.
--   - El token lleva version_sesion; en cada petición se verifica que el
--     usuario y el rol sigan activos y que la versión coincida.
-- La contraseña se verifica en la API (BCrypt); aquí se guarda solo el hash.

-- ---------------------------------------------------------------------------
-- Tablas
-- ---------------------------------------------------------------------------
CREATE TABLE seg.rol (
    rol_id                  integer      GENERATED ALWAYS AS IDENTITY,
    nombre                  varchar(50)  NOT NULL,
    descripcion             varchar(200),
    es_sistema              boolean      NOT NULL DEFAULT false,
    activo                  boolean      NOT NULL DEFAULT true,
    fecha_creacion          timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_rol PRIMARY KEY (rol_id),
    CONSTRAINT ck_rol_nombre CHECK (btrim(nombre) <> '')
);

CREATE UNIQUE INDEX uq_rol_nombre ON seg.rol (lower(nombre));

COMMENT ON COLUMN seg.rol.es_sistema IS
    'Rol administrador de sistema. "Administrador" en las reglas = usuario con un rol es_sistema.';

CREATE TABLE seg.usuario (
    usuario_id              integer      GENERATED ALWAYS AS IDENTITY,
    nombre_usuario          varchar(50)  NOT NULL,
    nombre_completo         varchar(150) NOT NULL,
    correo                  varchar(150),
    contrasena_hash         varchar(100) NOT NULL,
    rol_id                  integer      NOT NULL,
    activo                  boolean      NOT NULL DEFAULT true,
    debe_cambiar_contrasena boolean      NOT NULL DEFAULT true,
    version_sesion          integer      NOT NULL DEFAULT 1,
    intentos_fallidos       integer      NOT NULL DEFAULT 0,
    bloqueado_hasta         timestamp(0),
    fecha_ultimo_acceso     timestamp(0),
    fecha_creacion          timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_usuario PRIMARY KEY (usuario_id),
    CONSTRAINT fk_usuario_rol_id FOREIGN KEY (rol_id) REFERENCES seg.rol (rol_id),
    CONSTRAINT fk_usuario_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_usuario_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_usuario_nombre_usuario CHECK (nombre_usuario ~ '^[A-Za-z0-9._-]{3,50}$'),
    CONSTRAINT ck_usuario_nombre_completo CHECK (btrim(nombre_completo) <> ''),
    CONSTRAINT ck_usuario_version_sesion CHECK (version_sesion >= 1),
    CONSTRAINT ck_usuario_intentos_fallidos CHECK (intentos_fallidos >= 0)
);

CREATE UNIQUE INDEX uq_usuario_nombre_usuario ON seg.usuario (lower(nombre_usuario));
CREATE INDEX ix_usuario_rol_id ON seg.usuario (rol_id);

ALTER TABLE seg.rol
    ADD CONSTRAINT fk_rol_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    ADD CONSTRAINT fk_rol_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id);

CREATE TABLE seg.bitacora (
    bitacora_id     bigint       GENERATED ALWAYS AS IDENTITY,
    fecha           timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_id      integer,
    pantalla_codigo varchar(10),
    accion          varchar(30)  NOT NULL,
    entidad         varchar(60),
    entidad_id      bigint,
    detalle         jsonb,
    direccion_ip    varchar(45),
    CONSTRAINT pk_bitacora PRIMARY KEY (bitacora_id),
    CONSTRAINT fk_bitacora_usuario_id FOREIGN KEY (usuario_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_bitacora_accion CHECK (btrim(accion) <> '')
);

CREATE INDEX ix_bitacora_fecha ON seg.bitacora (fecha);
CREATE INDEX ix_bitacora_usuario_id_fecha ON seg.bitacora (usuario_id, fecha);

COMMENT ON TABLE seg.bitacora IS
    'Quién hizo qué, cuándo y desde qué IP. Inmutable: no se actualiza ni se borra (51001).';

-- ---------------------------------------------------------------------------
-- Bitácora inmutable
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_bitacora_proteger()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    PERFORM cfg.fn_error('51001', 'La bitácora no se modifica ni se borra.');
    RETURN NULL;
END
$$;

CREATE TRIGGER tg_bitacora_proteger
    BEFORE UPDATE OR DELETE ON seg.bitacora
    FOR EACH ROW EXECUTE FUNCTION seg.fn_bitacora_proteger();

CREATE TRIGGER tg_bitacora_proteger_truncate
    BEFORE TRUNCATE ON seg.bitacora
    FOR EACH STATEMENT EXECUTE FUNCTION seg.fn_bitacora_proteger();

-- ---------------------------------------------------------------------------
-- seg.fn_bitacora_registrar
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_bitacora_registrar(
    p_usuario_id      integer,
    p_pantalla_codigo varchar,
    p_accion          varchar,
    p_entidad         varchar,
    p_entidad_id      bigint,
    p_detalle         jsonb,
    p_direccion_ip    varchar
)
RETURNS bigint
LANGUAGE sql
AS $$
    INSERT INTO seg.bitacora (usuario_id, pantalla_codigo, accion, entidad, entidad_id, detalle, direccion_ip)
    VALUES (p_usuario_id, p_pantalla_codigo, p_accion, p_entidad, p_entidad_id, p_detalle, left(p_direccion_ip, 45))
    RETURNING bitacora_id
$$;

-- ---------------------------------------------------------------------------
-- seg.fn_login_obtener_usuario: datos para el login, incluido el hash
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_login_obtener_usuario(p_nombre_usuario varchar)
RETURNS TABLE (
    usuario_id              integer,
    nombre_usuario          varchar,
    nombre_completo         varchar,
    correo                  varchar,
    contrasena_hash         varchar,
    rol_id                  integer,
    rol_nombre              varchar,
    activo                  boolean,
    rol_activo              boolean,
    debe_cambiar_contrasena boolean,
    version_sesion          integer,
    bloqueado_hasta         timestamp(0),
    esta_bloqueado          boolean
)
LANGUAGE sql
STABLE
AS $$
    SELECT u.usuario_id, u.nombre_usuario, u.nombre_completo, u.correo, u.contrasena_hash,
           r.rol_id, r.nombre, u.activo, r.activo, u.debe_cambiar_contrasena, u.version_sesion,
           u.bloqueado_hasta,
           coalesce(u.bloqueado_hasta > cfg.fn_ahora(), false)
    FROM seg.usuario u
    JOIN seg.rol r ON r.rol_id = u.rol_id
    WHERE lower(u.nombre_usuario) = lower(btrim(p_nombre_usuario))
$$;

-- ---------------------------------------------------------------------------
-- seg.fn_login_registrar_fallo: suma un intento; al 5.º bloquea 15 minutos
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_login_registrar_fallo(p_usuario_id integer, p_direccion_ip varchar)
RETURNS TABLE (intentos_fallidos integer, bloqueado_hasta timestamp(0))
LANGUAGE plpgsql
AS $$
DECLARE
    c_max_intentos    constant integer  := 5;
    c_minutos_bloqueo constant interval := interval '15 minutes';
    v_ahora           timestamp(0)      := cfg.fn_ahora();
    v_intentos        integer;
    v_bloqueado_hasta timestamp(0);
BEGIN
    SELECT u.intentos_fallidos, u.bloqueado_hasta
      INTO v_intentos, v_bloqueado_hasta
      FROM seg.usuario u
     WHERE u.usuario_id = p_usuario_id
       FOR UPDATE;

    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51003', 'El usuario no existe.', 'NO_ENCONTRADO');
    END IF;

    -- Ya bloqueado (por ejemplo, por otra petición simultánea): no suma más.
    IF v_bloqueado_hasta > v_ahora THEN
        RETURN QUERY SELECT v_intentos, v_bloqueado_hasta;
        RETURN;
    END IF;

    -- Un bloqueo vencido no cuenta: el contador vuelve a empezar.
    IF v_bloqueado_hasta IS NOT NULL THEN
        v_intentos := 0;
    END IF;

    v_intentos := v_intentos + 1;
    v_bloqueado_hasta := NULL;
    IF v_intentos >= c_max_intentos THEN
        v_bloqueado_hasta := v_ahora + c_minutos_bloqueo;
    END IF;

    UPDATE seg.usuario u
       SET intentos_fallidos = v_intentos,
           bloqueado_hasta   = v_bloqueado_hasta
     WHERE u.usuario_id = p_usuario_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_id, 'SEG-01', 'LOGIN_FALLIDO', 'seg.usuario', p_usuario_id,
        jsonb_build_object('motivo', 'CONTRASENA_INCORRECTA', 'intentos', v_intentos), p_direccion_ip);

    IF v_bloqueado_hasta IS NOT NULL THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_id, 'SEG-01', 'LOGIN_BLOQUEADO', 'seg.usuario', p_usuario_id,
            jsonb_build_object('motivo', 'INTENTOS_FALLIDOS', 'bloqueadoHasta', v_bloqueado_hasta), p_direccion_ip);
    END IF;

    RETURN QUERY SELECT v_intentos, v_bloqueado_hasta;
END
$$;

-- ---------------------------------------------------------------------------
-- seg.fn_login_registrar_exito: reinicia el contador y registra el acceso
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_login_registrar_exito(p_usuario_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_ahora           timestamp(0) := cfg.fn_ahora();
    v_bloqueado_hasta timestamp(0);
BEGIN
    SELECT u.bloqueado_hasta
      INTO v_bloqueado_hasta
      FROM seg.usuario u
     WHERE u.usuario_id = p_usuario_id
       FOR UPDATE;

    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51003', 'El usuario no existe.', 'NO_ENCONTRADO');
    END IF;

    -- Otra petición simultánea pudo bloquear la cuenta mientras se verificaba la contraseña.
    IF v_bloqueado_hasta > v_ahora THEN
        PERFORM cfg.fn_error('51002',
            'La cuenta está bloqueada por intentos fallidos. Intente de nuevo después de las '
                || to_char(v_bloqueado_hasta, 'HH24:MI') || '.',
            'BLOQUEADO');
    END IF;

    UPDATE seg.usuario u
       SET intentos_fallidos   = 0,
           bloqueado_hasta     = NULL,
           fecha_ultimo_acceso = v_ahora
     WHERE u.usuario_id = p_usuario_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_id, 'SEG-01', 'LOGIN', 'seg.usuario', p_usuario_id,
        NULL, p_direccion_ip);
END
$$;

-- ---------------------------------------------------------------------------
-- seg.fn_sesion_validar: en cada petición con token
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_sesion_validar(p_usuario_id integer, p_version_sesion integer)
RETURNS boolean
LANGUAGE sql
STABLE
AS $$
    SELECT coalesce((
        SELECT u.activo AND r.activo AND u.version_sesion = p_version_sesion
        FROM seg.usuario u
        JOIN seg.rol r ON r.rol_id = u.rol_id
        WHERE u.usuario_id = p_usuario_id
    ), false)
$$;

-- ---------------------------------------------------------------------------
-- seg.fn_usuario_obtener_actual: datos del usuario de la sesión (GET /api/auth/yo)
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_usuario_obtener_actual(p_usuario_id integer)
RETURNS TABLE (
    usuario_id              integer,
    nombre_usuario          varchar,
    nombre_completo         varchar,
    correo                  varchar,
    rol_id                  integer,
    rol_nombre              varchar,
    es_administrador        boolean,
    debe_cambiar_contrasena boolean
)
LANGUAGE sql
STABLE
AS $$
    SELECT u.usuario_id, u.nombre_usuario, u.nombre_completo, u.correo,
           r.rol_id, r.nombre, r.es_sistema, u.debe_cambiar_contrasena
    FROM seg.usuario u
    JOIN seg.rol r ON r.rol_id = u.rol_id
    WHERE u.usuario_id = p_usuario_id
$$;
