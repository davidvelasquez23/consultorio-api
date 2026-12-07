-- V028: Fase 4C. Sucursales (CFG-06), sucursales por usuario y sucursal de la sesión.
--   - El sistema opera con una sucursal ("Principal", PRI); queda listo para varias (especificación §4.10).
--   - La sesión trabaja en una sucursal: va en el token y seg.fn_sesion_obtener la valida en cada petición.
--   - La API fija la sucursal de la sesión en cada transacción (GUC local consultorio.sucursal_id); la bitácora
--     la guarda en cada entrada y las impresiones toman de ahí la dirección y el teléfono.
--   - Orden de bloqueos: cierre de mes → sucursal → sesión de caja → tipo de documento → CAI → ...
--     cfg.fn_sucursal_verificar_activa toma la sucursal FOR SHARE; desactivarla, FOR UPDATE.
--   - El administrador (rol de sistema) tiene todas las sucursales de forma implícita.
--   - "No se desactiva una sucursal con una caja abierta" se completa en la Fase 9 (cuando exista la caja).
--
-- Códigos nuevos:
--   51013 elija al menos una sucursal · 51014 sucursal inexistente o inactiva (asignación)
--   51015 sin acceso a esa sucursal · 51016 sin sucursal activa al entrar
--   51130 código · 51131 nombre · 51132 establecimiento (formato) · 51133-51135 duplicados
--   51136 no existe · 51137 establecimiento con CAI · 51138 última activa · 51139 sucursal inactiva

-- ---------- cfg.sucursal ----------
CREATE TABLE cfg.sucursal (
    sucursal_id             integer      GENERATED ALWAYS AS IDENTITY,
    codigo                  varchar(10)  NOT NULL,
    nombre                  varchar(100) NOT NULL,
    direccion               varchar(300),
    telefono                varchar(100),
    establecimiento         char(3)      NOT NULL,
    activo                  boolean      NOT NULL DEFAULT true,
    fecha_creacion          timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_sucursal PRIMARY KEY (sucursal_id),
    CONSTRAINT uq_sucursal_codigo UNIQUE (codigo),
    CONSTRAINT uq_sucursal_establecimiento UNIQUE (establecimiento),
    CONSTRAINT fk_sucursal_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_sucursal_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_sucursal_codigo CHECK (codigo ~ '^[A-Z0-9]{2,10}$'),
    CONSTRAINT ck_sucursal_nombre CHECK (btrim(nombre) <> ''),
    CONSTRAINT ck_sucursal_establecimiento CHECK (establecimiento ~ '^[0-9]{3}$')
);

CREATE UNIQUE INDEX uq_sucursal_nombre ON cfg.sucursal (cfg.fn_texto_clave(nombre));

COMMENT ON TABLE cfg.sucursal IS 'Sucursales (CFG-06). Código, nombre y establecimiento SAR únicos. Nada se borra: se desactiva.';

-- La sucursal actual: establecimiento del CAI activo, o 000 si no hay CAI; dirección y teléfono del consultorio.
INSERT INTO cfg.sucursal (codigo, nombre, direccion, telefono, establecimiento)
SELECT 'PRI', 'Principal', c.direccion, c.telefonos,
       coalesce((SELECT ca.establecimiento FROM cfg.cai ca WHERE ca.activo ORDER BY ca.cai_id DESC LIMIT 1), '000')
FROM (SELECT 1) x
LEFT JOIN cfg.consultorio c ON true
ORDER BY c.consultorio_id
LIMIT 1;

-- ---------- CAI de cada sucursal (las funciones del CAI por sucursal van en V029) ----------
ALTER TABLE cfg.cai ADD COLUMN sucursal_id integer;
UPDATE cfg.cai SET sucursal_id = (SELECT s.sucursal_id FROM cfg.sucursal s WHERE s.codigo = 'PRI') WHERE sucursal_id IS NULL;
ALTER TABLE cfg.cai ALTER COLUMN sucursal_id SET NOT NULL;
ALTER TABLE cfg.cai ADD CONSTRAINT fk_cai_sucursal_id FOREIGN KEY (sucursal_id) REFERENCES cfg.sucursal (sucursal_id);

-- ---------- Sucursales por usuario ----------
CREATE TABLE seg.usuario_sucursal (
    usuario_id              integer      NOT NULL,
    sucursal_id             integer      NOT NULL,
    activo                  boolean      NOT NULL DEFAULT true,
    fecha_creacion          timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_usuario_sucursal PRIMARY KEY (usuario_id, sucursal_id),
    CONSTRAINT fk_usuario_sucursal_usuario_id FOREIGN KEY (usuario_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_usuario_sucursal_sucursal_id FOREIGN KEY (sucursal_id) REFERENCES cfg.sucursal (sucursal_id),
    CONSTRAINT fk_usuario_sucursal_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_usuario_sucursal_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id)
);

CREATE INDEX ix_usuario_sucursal_sucursal_id ON seg.usuario_sucursal (sucursal_id);

COMMENT ON TABLE seg.usuario_sucursal IS 'Sucursales asignadas a cada usuario (SEG-02). Una quitada queda con activo = false. El rol de sistema las tiene todas sin filas.';

INSERT INTO seg.usuario_sucursal (usuario_id, sucursal_id)
SELECT u.usuario_id, s.sucursal_id
FROM seg.usuario u
CROSS JOIN cfg.sucursal s
WHERE s.codigo = 'PRI';

ALTER TABLE seg.usuario ADD COLUMN sucursal_ultima_id integer;
ALTER TABLE seg.usuario ADD CONSTRAINT fk_usuario_sucursal_ultima_id FOREIGN KEY (sucursal_ultima_id) REFERENCES cfg.sucursal (sucursal_id);
COMMENT ON COLUMN seg.usuario.sucursal_ultima_id IS 'Última sucursal en que entró: preseleccionada en el login si tiene varias.';

-- ---------- Bitácora con la sucursal ----------
-- Las filas existentes no se tocan (quedan sin sucursal).
ALTER TABLE seg.bitacora ADD COLUMN sucursal_id integer;
ALTER TABLE seg.bitacora ADD CONSTRAINT fk_bitacora_sucursal_id FOREIGN KEY (sucursal_id) REFERENCES cfg.sucursal (sucursal_id);
COMMENT ON COLUMN seg.bitacora.sucursal_id IS 'Sucursal de la sesión en que se hizo (GUC consultorio.sucursal_id). NULL en lo anterior a la Fase 4C.';

-- ---------- Sucursal de la sesión ----------
-- La API la fija con set_config('consultorio.sucursal_id', id, true) en la transacción de cada consulta.
CREATE FUNCTION cfg.fn_sucursal_sesion()
RETURNS integer
LANGUAGE sql
STABLE
AS $$
    SELECT nullif(current_setting('consultorio.sucursal_id', true), '')::integer
$$;

CREATE FUNCTION cfg.fn_sucursales_activas()
RETURNS integer
LANGUAGE sql
STABLE
AS $$
    SELECT count(*)::integer FROM cfg.sucursal WHERE activo
$$;

CREATE OR REPLACE FUNCTION seg.fn_bitacora_registrar(p_usuario_id integer, p_pantalla_codigo varchar, p_accion varchar,
                                                     p_entidad varchar, p_entidad_id bigint, p_detalle jsonb,
                                                     p_direccion_ip varchar)
RETURNS bigint
LANGUAGE sql
AS $$
    INSERT INTO seg.bitacora (usuario_id, pantalla_codigo, accion, entidad, entidad_id, detalle, direccion_ip, sucursal_id)
    VALUES (p_usuario_id, p_pantalla_codigo, p_accion, p_entidad, p_entidad_id, p_detalle, left(p_direccion_ip, 45),
            cfg.fn_sucursal_sesion())
    RETURNING bitacora_id
$$;

-- Nivel 2 del orden de bloqueos: la toman las operaciones por sucursal antes de todo lo demás
-- (salvo el cierre de mes). Desactivar la sucursal espera a que terminen.
CREATE FUNCTION cfg.fn_sucursal_verificar_activa(p_sucursal_id integer)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_activo boolean;
BEGIN
    SELECT s.activo INTO v_activo FROM cfg.sucursal s WHERE s.sucursal_id = p_sucursal_id FOR SHARE;
    IF NOT coalesce(v_activo, false) THEN
        PERFORM cfg.fn_error('51139', 'La sucursal no existe o está inactiva.');
    END IF;
END
$$;

-- ---------- CFG-06 ----------
CREATE FUNCTION cfg.fn_sucursal_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('codigo', s.codigo, 'nombre', s.nombre, 'direccion', s.direccion, 'telefono', s.telefono,
                              'establecimiento', s.establecimiento, 'activo', s.activo)
    FROM cfg.sucursal s
    WHERE s.sucursal_id = p_id
$$;

CREATE FUNCTION cfg.fn_sucursal_listar(p_texto varchar, p_activo boolean, p_limite integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    sucursal_id     integer,
    codigo          varchar,
    nombre          varchar,
    direccion       varchar,
    telefono        varchar,
    establecimiento char(3),
    activo          boolean,
    tiene_cai       boolean,
    usuarios        integer,
    total_filas     bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT s.sucursal_id, s.codigo, s.nombre, s.direccion, s.telefono, s.establecimiento, s.activo,
           EXISTS (SELECT 1 FROM cfg.cai c WHERE c.sucursal_id = s.sucursal_id),
           (SELECT count(*)::integer FROM seg.usuario_sucursal us JOIN seg.usuario u ON u.usuario_id = us.usuario_id
            WHERE us.sucursal_id = s.sucursal_id AND us.activo AND u.activo),
           count(*) OVER ()
    FROM cfg.sucursal s
    WHERE (p_id IS NULL OR s.sucursal_id = p_id)
      AND (p_activo IS NULL OR s.activo = p_activo)
      AND cfg.fn_texto_contiene(s.codigo || ' ' || s.nombre || ' ' || coalesce(s.direccion, ''), p_texto)
    ORDER BY cfg.fn_texto_clave(s.nombre), s.sucursal_id
    LIMIT p_limite
$$;

-- Devuelve el código normalizado (mayúsculas, sin espacios alrededor).
CREATE FUNCTION cfg.fn_sucursal_validar(p_id integer, p_codigo varchar, p_nombre varchar, p_establecimiento varchar)
RETURNS varchar
LANGUAGE plpgsql
AS $$
DECLARE
    v_codigo varchar := upper(btrim(p_codigo));
BEGIN
    IF coalesce(v_codigo, '') !~ '^[A-Z0-9]{2,10}$' THEN
        PERFORM cfg.fn_error('51130', 'El código lleva de 2 a 10 letras o números, sin espacios.');
    END IF;
    IF nullif(btrim(p_nombre), '') IS NULL THEN
        PERFORM cfg.fn_error('51131', 'El nombre es obligatorio.');
    END IF;
    IF coalesce(p_establecimiento, '') !~ '^[0-9]{3}$' THEN
        PERFORM cfg.fn_error('51132', 'El establecimiento SAR lleva 3 dígitos.');
    END IF;
    IF EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.codigo = v_codigo AND s.sucursal_id IS DISTINCT FROM p_id) THEN
        PERFORM cfg.fn_error('51133', 'Ya existe una sucursal con el código ' || v_codigo || '.');
    END IF;
    IF EXISTS (SELECT 1 FROM cfg.sucursal s
               WHERE cfg.fn_texto_clave(s.nombre) = cfg.fn_texto_clave(p_nombre) AND s.sucursal_id IS DISTINCT FROM p_id) THEN
        PERFORM cfg.fn_error('51134', 'Ya existe una sucursal con ese nombre.');
    END IF;
    IF EXISTS (SELECT 1 FROM cfg.sucursal s
               WHERE s.establecimiento = p_establecimiento AND s.sucursal_id IS DISTINCT FROM p_id) THEN
        PERFORM cfg.fn_error('51135', 'Ya existe una sucursal con el establecimiento ' || p_establecimiento || '.');
    END IF;
    RETURN v_codigo;
END
$$;

CREATE FUNCTION cfg.fn_sucursal_crear(p_codigo varchar, p_nombre varchar, p_direccion varchar, p_telefono varchar,
                                      p_establecimiento varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_codigo varchar;
    v_id     integer;
BEGIN
    v_codigo := cfg.fn_sucursal_validar(NULL, p_codigo, p_nombre, p_establecimiento);
    INSERT INTO cfg.sucursal (codigo, nombre, direccion, telefono, establecimiento, usuario_creacion_id)
    VALUES (v_codigo, btrim(p_nombre), nullif(btrim(p_direccion), ''), nullif(btrim(p_telefono), ''), p_establecimiento,
            p_usuario_accion_id)
    RETURNING sucursal_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CFG-06', 'CREAR', 'cfg.sucursal', v_id,
        jsonb_build_object('antes', NULL, 'despues', cfg.fn_sucursal_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

CREATE FUNCTION cfg.fn_sucursal_editar(p_id integer, p_codigo varchar, p_nombre varchar, p_direccion varchar,
                                       p_telefono varchar, p_establecimiento varchar, p_usuario_accion_id integer,
                                       p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_s      cfg.sucursal;
    v_codigo varchar;
    v_antes  jsonb;
BEGIN
    SELECT * INTO v_s FROM cfg.sucursal WHERE sucursal_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51136', 'La sucursal no existe.', 'NO_ENCONTRADO');
    END IF;
    v_codigo := cfg.fn_sucursal_validar(p_id, p_codigo, p_nombre, p_establecimiento);
    IF p_establecimiento <> v_s.establecimiento
       AND EXISTS (SELECT 1 FROM cfg.cai c WHERE c.sucursal_id = p_id) THEN
        PERFORM cfg.fn_error('51137', 'La sucursal ya tiene CAI registrados: su establecimiento no se puede cambiar.');
    END IF;

    v_antes := cfg.fn_sucursal_json(p_id);
    UPDATE cfg.sucursal
       SET codigo                  = v_codigo,
           nombre                  = btrim(p_nombre),
           direccion               = nullif(btrim(p_direccion), ''),
           telefono                = nullif(btrim(p_telefono), ''),
           establecimiento         = p_establecimiento,
           fecha_modificacion      = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE sucursal_id = p_id;

    IF v_antes <> cfg.fn_sucursal_json(p_id) THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CFG-06', 'EDITAR', 'cfg.sucursal', p_id,
            jsonb_build_object('antes', v_antes, 'despues', cfg.fn_sucursal_json(p_id)), p_direccion_ip);
    END IF;
END
$$;

CREATE FUNCTION cfg.fn_sucursal_cambiar_estado(p_id integer, p_activo boolean, p_usuario_accion_id integer,
                                               p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_s     cfg.sucursal;
    v_antes jsonb;
BEGIN
    -- Todas las sucursales, en orden de id: dos desactivaciones simultáneas no dejan el sistema sin ninguna.
    PERFORM 1 FROM cfg.sucursal ORDER BY sucursal_id FOR UPDATE;
    SELECT * INTO v_s FROM cfg.sucursal WHERE sucursal_id = p_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51136', 'La sucursal no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_s.activo = p_activo THEN
        RETURN;
    END IF;
    IF NOT p_activo AND NOT EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.activo AND s.sucursal_id <> p_id) THEN
        PERFORM cfg.fn_error('51138', 'Es la única sucursal activa: no se puede desactivar.');
    END IF;
    -- Fase 9: no se desactiva una sucursal con una caja abierta.

    v_antes := cfg.fn_sucursal_json(p_id);
    UPDATE cfg.sucursal
       SET activo = p_activo, fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE sucursal_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CFG-06', CASE WHEN p_activo THEN 'ACTIVAR' ELSE 'DESACTIVAR' END,
        'cfg.sucursal', p_id, jsonb_build_object('antes', v_antes, 'despues', cfg.fn_sucursal_json(p_id)), p_direccion_ip);
END
$$;

-- ---------- Sucursales del usuario ----------
-- Activa y asignada; el rol de sistema, todas las activas.
CREATE FUNCTION seg.fn_usuario_sucursal_permitida(p_usuario_id integer, p_sucursal_id integer)
RETURNS boolean
LANGUAGE sql
STABLE
AS $$
    SELECT EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.sucursal_id = p_sucursal_id AND s.activo)
       AND (seg.fn_usuario_es_administrador(p_usuario_id)
            OR EXISTS (SELECT 1 FROM seg.usuario_sucursal us
                       WHERE us.usuario_id = p_usuario_id AND us.sucursal_id = p_sucursal_id AND us.activo))
$$;

-- Las sucursales en que puede trabajar, con la última que usó marcada.
CREATE FUNCTION seg.fn_usuario_sucursales(p_usuario_id integer)
RETURNS TABLE (
    sucursal_id integer,
    codigo      varchar,
    nombre      varchar,
    ultima      boolean
)
LANGUAGE sql
STABLE
AS $$
    SELECT s.sucursal_id, s.codigo, s.nombre, coalesce(s.sucursal_id = u.sucursal_ultima_id, false)
    FROM cfg.sucursal s
    JOIN seg.usuario u ON u.usuario_id = p_usuario_id
    WHERE s.activo AND seg.fn_usuario_sucursal_permitida(p_usuario_id, s.sucursal_id)
    ORDER BY cfg.fn_texto_clave(s.nombre), s.sucursal_id
$$;

-- Asignaciones vigentes a sucursales activas (SEG-02). No incluye las implícitas del administrador.
CREATE FUNCTION seg.fn_usuario_sucursales_asignadas(p_usuario_id integer)
RETURNS integer[]
LANGUAGE sql
STABLE
AS $$
    SELECT coalesce(array_agg(us.sucursal_id ORDER BY us.sucursal_id), '{}')
    FROM seg.usuario_sucursal us
    JOIN cfg.sucursal s ON s.sucursal_id = us.sucursal_id
    WHERE us.usuario_id = p_usuario_id AND us.activo AND s.activo
$$;

-- Login: la sucursal elegida (debe estar permitida), la única que tiene, o NULL si tiene varias y no eligió.
CREATE FUNCTION seg.fn_login_sucursal_resolver(p_usuario_id integer, p_sucursal_id integer)
RETURNS integer
LANGUAGE plpgsql
STABLE
AS $$
DECLARE
    v_total integer;
    v_unica integer;
BEGIN
    IF p_sucursal_id IS NOT NULL THEN
        IF NOT seg.fn_usuario_sucursal_permitida(p_usuario_id, p_sucursal_id) THEN
            PERFORM cfg.fn_error('51015', 'No tiene acceso a esa sucursal o está inactiva.');
        END IF;
        RETURN p_sucursal_id;
    END IF;

    SELECT count(*), min(x.sucursal_id) INTO v_total, v_unica FROM seg.fn_usuario_sucursales(p_usuario_id) x;
    IF v_total = 0 THEN
        PERFORM cfg.fn_error('51016', 'No tiene una sucursal activa asignada. Consulte con el administrador.');
    END IF;
    RETURN CASE WHEN v_total = 1 THEN v_unica END;
END
$$;

-- La sesión es válida si además la sucursal del token sigue asignada y activa.
CREATE FUNCTION seg.fn_sesion_obtener(p_usuario_id integer, p_version_sesion integer, p_sucursal_id integer)
RETURNS TABLE (valida boolean, rol_id integer, debe_cambiar_contrasena boolean, es_administrador boolean)
LANGUAGE sql
STABLE
AS $$
    SELECT coalesce(u.activo AND r.activo AND u.version_sesion = p_version_sesion
                    AND seg.fn_usuario_sucursal_permitida(p_usuario_id, p_sucursal_id), false),
           u.rol_id, u.debe_cambiar_contrasena, r.es_sistema
    FROM seg.usuario u
    JOIN seg.rol r ON r.rol_id = u.rol_id
    WHERE u.usuario_id = p_usuario_id
$$;

-- Ingreso correcto en una sucursal: la bitácora del LOGIN lleva la sucursal y queda como la última usada.
CREATE FUNCTION seg.fn_login_registrar_exito(p_usuario_id integer, p_sucursal_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    IF NOT seg.fn_usuario_sucursal_permitida(p_usuario_id, p_sucursal_id) THEN
        PERFORM cfg.fn_error('51015', 'No tiene acceso a esa sucursal o está inactiva.');
    END IF;
    PERFORM set_config('consultorio.sucursal_id', p_sucursal_id::text, true);
    PERFORM seg.fn_login_registrar_exito(p_usuario_id, p_direccion_ip);
    UPDATE seg.usuario SET sucursal_ultima_id = p_sucursal_id WHERE usuario_id = p_usuario_id;
END
$$;

-- Cambio de sucursal sin cerrar sesión (la anterior viene de la sesión). Queda en la bitácora.
CREATE FUNCTION seg.fn_sesion_cambiar_sucursal(p_usuario_id integer, p_sucursal_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_anterior integer := cfg.fn_sucursal_sesion();
BEGIN
    PERFORM 1 FROM seg.usuario WHERE usuario_id = p_usuario_id FOR UPDATE;
    IF NOT seg.fn_usuario_sucursal_permitida(p_usuario_id, p_sucursal_id) THEN
        PERFORM cfg.fn_error('51015', 'No tiene acceso a esa sucursal o está inactiva.');
    END IF;
    UPDATE seg.usuario SET sucursal_ultima_id = p_sucursal_id WHERE usuario_id = p_usuario_id;

    PERFORM set_config('consultorio.sucursal_id', p_sucursal_id::text, true);
    PERFORM seg.fn_bitacora_registrar(p_usuario_id, 'SEG-01', 'CAMBIAR_SUCURSAL', 'cfg.sucursal', p_sucursal_id,
        jsonb_build_object(
            'antes', (SELECT jsonb_build_object('sucursalId', s.sucursal_id, 'codigo', s.codigo, 'nombre', s.nombre)
                      FROM cfg.sucursal s WHERE s.sucursal_id = v_anterior),
            'despues', (SELECT jsonb_build_object('sucursalId', s.sucursal_id, 'codigo', s.codigo, 'nombre', s.nombre)
                        FROM cfg.sucursal s WHERE s.sucursal_id = p_sucursal_id)),
        p_direccion_ip);
END
$$;

-- SEG-02: guarda las sucursales del usuario entre las activas (las asignaciones a sucursales inactivas no se tocan).
-- p_sucursales NULL: con una sola sucursal activa se asigna esa (la interfaz no muestra las casillas);
-- con varias es obligatorio elegir al menos una.
CREATE FUNCTION seg.fn_usuario_sucursales_guardar(p_usuario_id integer, p_sucursales integer[],
                                                  p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_nuevas integer[];
    v_antes  jsonb;
    v_despues jsonb;
BEGIN
    IF p_sucursales IS NULL THEN
        IF cfg.fn_sucursales_activas() <> 1 THEN
            PERFORM cfg.fn_error('51013', 'Elija al menos una sucursal para el usuario.');
        END IF;
        SELECT array_agg(s.sucursal_id) INTO v_nuevas FROM cfg.sucursal s WHERE s.activo;
    ELSE
        SELECT coalesce(array_agg(DISTINCT x), '{}') INTO v_nuevas FROM unnest(p_sucursales) x WHERE x IS NOT NULL;
        IF cardinality(v_nuevas) = 0 THEN
            PERFORM cfg.fn_error('51013', 'Elija al menos una sucursal para el usuario.');
        END IF;
        IF EXISTS (SELECT 1 FROM unnest(v_nuevas) x
                   WHERE NOT EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.sucursal_id = x AND s.activo)) THEN
            PERFORM cfg.fn_error('51014', 'Una de las sucursales elegidas no existe o está inactiva.');
        END IF;
    END IF;

    PERFORM 1 FROM seg.usuario WHERE usuario_id = p_usuario_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51003', 'El usuario no existe.', 'NO_ENCONTRADO');
    END IF;

    v_antes := (SELECT coalesce(jsonb_agg(s.codigo ORDER BY s.codigo), '[]')
                FROM cfg.sucursal s WHERE s.sucursal_id = ANY (seg.fn_usuario_sucursales_asignadas(p_usuario_id)));

    INSERT INTO seg.usuario_sucursal (usuario_id, sucursal_id, usuario_creacion_id)
    SELECT p_usuario_id, x, p_usuario_accion_id FROM unnest(v_nuevas) x
    ON CONFLICT (usuario_id, sucursal_id) DO UPDATE
        SET activo = true, fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
        WHERE NOT seg.usuario_sucursal.activo;

    UPDATE seg.usuario_sucursal us
       SET activo = false, fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE us.usuario_id = p_usuario_id AND us.activo AND NOT (us.sucursal_id = ANY (v_nuevas))
       AND EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.sucursal_id = us.sucursal_id AND s.activo);

    v_despues := (SELECT coalesce(jsonb_agg(s.codigo ORDER BY s.codigo), '[]')
                  FROM cfg.sucursal s WHERE s.sucursal_id = ANY (seg.fn_usuario_sucursales_asignadas(p_usuario_id)));
    IF v_antes <> v_despues THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'SEG-02', 'EDITAR', 'seg.usuario', p_usuario_id,
            jsonb_build_object('cambio', 'SUCURSALES', 'antes', v_antes, 'despues', v_despues), p_direccion_ip);
    END IF;
END
$$;

-- ---------- Pantalla CFG-06 ----------
INSERT INTO seg.pantalla (codigo, modulo_id, nombre, ruta, orden, habilitada)
SELECT 'CFG-06', p.modulo_id, 'Sucursales', '/cfg/CFG-06', 6, true
FROM seg.pantalla p WHERE p.codigo = 'CFG-01';

INSERT INTO seg.pantalla_accion (pantalla_id, accion)
SELECT p.pantalla_id, a.accion
FROM seg.pantalla p
CROSS JOIN (VALUES ('VER'), ('CREAR'), ('EDITAR')) a (accion)
WHERE p.codigo = 'CFG-06';
