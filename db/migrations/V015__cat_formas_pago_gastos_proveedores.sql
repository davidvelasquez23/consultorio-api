-- V015: MNT-06 Formas de pago, MNT-07 Categorías de gasto y MNT-08 Proveedores
-- (especificación §4.3; decisiones F3B-5, F3B-6, F3B-7 y F3B-8).
--   - Formas de pago: seed Efectivo (es_efectivo), Tarjeta y Transferencia. Solo Efectivo lleva
--     es_efectivo: viene en el seed, la marca no se cambia y no se desactiva (la caja depende de
--     ella). Siempre queda al menos una forma activa.
--   - Categorías de gasto: seed de las dos de sistema (COMPRAS, CONSUMO), que no se editan ni se
--     desactivan y no se usan en gastos manuales (Fase 7). Las demás las crea el usuario.
--   - Proveedores: nombre único; RTN opcional de 14 dígitos, único si se llena; teléfono y contacto.
--   - Nombres únicos sin mayúsculas ni tildes (cfg.fn_texto_clave), también contra los inactivos.
-- Errores 512xx.

-- ---------------------------------------------------------------------------
-- MNT-06 Formas de pago
-- ---------------------------------------------------------------------------
CREATE TABLE cat.forma_pago (
    forma_pago_id           integer      GENERATED ALWAYS AS IDENTITY,
    nombre                  varchar(50)  NOT NULL,
    es_efectivo             boolean      NOT NULL DEFAULT false,
    activo                  boolean      NOT NULL DEFAULT true,
    fecha_creacion          timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_forma_pago PRIMARY KEY (forma_pago_id),
    CONSTRAINT fk_forma_pago_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_forma_pago_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_forma_pago_nombre CHECK (btrim(nombre) <> ''),
    -- Efectivo nunca se desactiva
    CONSTRAINT ck_forma_pago_efectivo_activo CHECK (NOT es_efectivo OR activo)
);

CREATE UNIQUE INDEX uq_forma_pago_nombre ON cat.forma_pago (cfg.fn_texto_clave(nombre));
-- Una sola forma de pago en efectivo
CREATE UNIQUE INDEX uq_forma_pago_efectivo ON cat.forma_pago (es_efectivo) WHERE es_efectivo;

COMMENT ON TABLE cat.forma_pago IS 'Formas de pago (MNT-06). La de es_efectivo es la que cuenta en la caja (F3B-5).';

INSERT INTO cat.forma_pago (nombre, es_efectivo) VALUES
    ('Efectivo', true),
    ('Tarjeta', false),
    ('Transferencia', false);

CREATE FUNCTION cat.fn_forma_pago_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('nombre', f.nombre, 'esEfectivo', f.es_efectivo, 'activo', f.activo)
    FROM cat.forma_pago f
    WHERE f.forma_pago_id = p_id
$$;

CREATE FUNCTION cat.fn_forma_pago_listar(p_texto varchar, p_activo boolean, p_limite integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    forma_pago_id integer,
    nombre        varchar,
    es_efectivo   boolean,
    activo        boolean,
    total_filas   bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT f.forma_pago_id, f.nombre, f.es_efectivo, f.activo, count(*) OVER ()
    FROM cat.forma_pago f
    WHERE (p_id IS NULL OR f.forma_pago_id = p_id)
      AND (p_activo IS NULL OR f.activo = p_activo)
      AND cfg.fn_texto_contiene(f.nombre, p_texto)
    ORDER BY f.es_efectivo DESC, cfg.fn_texto_clave(f.nombre), f.forma_pago_id
    LIMIT p_limite
$$;

CREATE FUNCTION cat.fn_forma_pago_validar_nombre(p_id integer, p_nombre varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    IF nullif(btrim(p_nombre), '') IS NULL THEN
        PERFORM cfg.fn_error('51202', 'El nombre es obligatorio.');
    END IF;
    IF EXISTS (SELECT 1 FROM cat.forma_pago f
               WHERE cfg.fn_texto_clave(f.nombre) = cfg.fn_texto_clave(p_nombre) AND f.forma_pago_id IS DISTINCT FROM p_id) THEN
        PERFORM cfg.fn_error('51203', 'Ya existe una forma de pago con ese nombre.');
    END IF;
END
$$;

-- MNT-06 · CREAR: las nuevas nunca son de efectivo.
CREATE FUNCTION cat.fn_forma_pago_crear(p_nombre varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_id integer;
BEGIN
    PERFORM cat.fn_forma_pago_validar_nombre(NULL, p_nombre);
    INSERT INTO cat.forma_pago (nombre, es_efectivo, usuario_creacion_id)
    VALUES (btrim(p_nombre), false, p_usuario_accion_id)
    RETURNING forma_pago_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-06', 'CREAR', 'cat.forma_pago', v_id,
        jsonb_build_object('antes', NULL, 'despues', cat.fn_forma_pago_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- MNT-06 · EDITAR: solo el nombre (la marca de efectivo no se cambia).
CREATE FUNCTION cat.fn_forma_pago_editar(p_id integer, p_nombre varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_antes jsonb;
BEGIN
    PERFORM 1 FROM cat.forma_pago WHERE forma_pago_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51219', 'La forma de pago no existe.', 'NO_ENCONTRADO');
    END IF;
    PERFORM cat.fn_forma_pago_validar_nombre(p_id, p_nombre);

    v_antes := cat.fn_forma_pago_json(p_id);
    UPDATE cat.forma_pago
       SET nombre = btrim(p_nombre), fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE forma_pago_id = p_id;

    IF v_antes <> cat.fn_forma_pago_json(p_id) THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-06', 'EDITAR', 'cat.forma_pago', p_id,
            jsonb_build_object('antes', v_antes, 'despues', cat.fn_forma_pago_json(p_id)), p_direccion_ip);
    END IF;
END
$$;

-- MNT-06 · EDITAR: activar o desactivar. Efectivo no se desactiva y siempre queda una activa.
CREATE FUNCTION cat.fn_forma_pago_cambiar_estado(p_id integer, p_activo boolean, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_f     cat.forma_pago;
    v_antes jsonb;
BEGIN
    -- Todas las formas, en orden de id: la regla "al menos una activa" mira el conjunto.
    PERFORM 1 FROM cat.forma_pago ORDER BY forma_pago_id FOR UPDATE;
    SELECT * INTO v_f FROM cat.forma_pago WHERE forma_pago_id = p_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51219', 'La forma de pago no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_f.activo = p_activo THEN
        RETURN;
    END IF;
    IF NOT p_activo AND v_f.es_efectivo THEN
        PERFORM cfg.fn_error('51220', 'La forma de pago en efectivo no se desactiva: es la que cuenta en la caja.');
    END IF;
    IF NOT p_activo AND NOT EXISTS (SELECT 1 FROM cat.forma_pago f WHERE f.activo AND f.forma_pago_id <> p_id) THEN
        PERFORM cfg.fn_error('51221', 'Debe quedar al menos una forma de pago activa.');
    END IF;

    v_antes := cat.fn_forma_pago_json(p_id);
    UPDATE cat.forma_pago
       SET activo = p_activo, fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE forma_pago_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-06', CASE WHEN p_activo THEN 'ACTIVAR' ELSE 'DESACTIVAR' END,
        'cat.forma_pago', p_id, jsonb_build_object('antes', v_antes, 'despues', cat.fn_forma_pago_json(p_id)), p_direccion_ip);
END
$$;

-- ---------------------------------------------------------------------------
-- MNT-07 Categorías de gasto
-- ---------------------------------------------------------------------------
CREATE TABLE cat.categoria_gasto (
    categoria_gasto_id      integer      GENERATED ALWAYS AS IDENTITY,
    codigo                  varchar(20),
    nombre                  varchar(100) NOT NULL,
    es_sistema              boolean      NOT NULL DEFAULT false,
    activo                  boolean      NOT NULL DEFAULT true,
    fecha_creacion          timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_categoria_gasto PRIMARY KEY (categoria_gasto_id),
    CONSTRAINT uq_categoria_gasto_codigo UNIQUE (codigo),
    CONSTRAINT fk_categoria_gasto_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_categoria_gasto_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_categoria_gasto_nombre CHECK (btrim(nombre) <> ''),
    -- Las de sistema tienen código (las buscan compras y consumos) y siempre están activas.
    CONSTRAINT ck_categoria_gasto_sistema CHECK (
        (es_sistema AND codigo IN ('COMPRAS', 'CONSUMO') AND activo) OR (NOT es_sistema AND codigo IS NULL))
);

CREATE UNIQUE INDEX uq_categoria_gasto_nombre ON cat.categoria_gasto (cfg.fn_texto_clave(nombre));

COMMENT ON TABLE cat.categoria_gasto IS
    'Categorías de gasto (MNT-07). Las de sistema (COMPRAS, CONSUMO) no se editan ni se usan en gastos manuales.';

INSERT INTO cat.categoria_gasto (codigo, nombre, es_sistema) VALUES
    ('COMPRAS', 'Compras de insumos', true),
    ('CONSUMO', 'Consumo de insumos', true);

CREATE FUNCTION cat.fn_categoria_gasto_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('nombre', c.nombre, 'esSistema', c.es_sistema, 'activo', c.activo)
    FROM cat.categoria_gasto c
    WHERE c.categoria_gasto_id = p_id
$$;

CREATE FUNCTION cat.fn_categoria_gasto_listar(p_texto varchar, p_activo boolean, p_limite integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    categoria_gasto_id integer,
    codigo             varchar,
    nombre             varchar,
    es_sistema         boolean,
    activo             boolean,
    total_filas        bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT c.categoria_gasto_id, c.codigo, c.nombre, c.es_sistema, c.activo, count(*) OVER ()
    FROM cat.categoria_gasto c
    WHERE (p_id IS NULL OR c.categoria_gasto_id = p_id)
      AND (p_activo IS NULL OR c.activo = p_activo)
      AND cfg.fn_texto_contiene(c.nombre, p_texto)
    ORDER BY c.es_sistema DESC, cfg.fn_texto_clave(c.nombre), c.categoria_gasto_id
    LIMIT p_limite
$$;

CREATE FUNCTION cat.fn_categoria_gasto_validar_nombre(p_id integer, p_nombre varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    IF nullif(btrim(p_nombre), '') IS NULL THEN
        PERFORM cfg.fn_error('51202', 'El nombre es obligatorio.');
    END IF;
    IF EXISTS (SELECT 1 FROM cat.categoria_gasto c
               WHERE cfg.fn_texto_clave(c.nombre) = cfg.fn_texto_clave(p_nombre)
                 AND c.categoria_gasto_id IS DISTINCT FROM p_id) THEN
        PERFORM cfg.fn_error('51203', 'Ya existe una categoría de gasto con ese nombre.');
    END IF;
END
$$;

-- Bloquea la categoría para editarla: existe y no es de sistema.
CREATE FUNCTION cat.fn_categoria_gasto_bloquear_editable(p_id integer)
RETURNS cat.categoria_gasto
LANGUAGE plpgsql
AS $$
DECLARE
    v_c cat.categoria_gasto;
BEGIN
    SELECT * INTO v_c FROM cat.categoria_gasto WHERE categoria_gasto_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51222', 'La categoría de gasto no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_c.es_sistema THEN
        PERFORM cfg.fn_error('51223', 'La categoría "' || v_c.nombre || '" es del sistema y no se edita ni se desactiva.');
    END IF;
    RETURN v_c;
END
$$;

-- MNT-07 · CREAR: las nuevas nunca son de sistema.
CREATE FUNCTION cat.fn_categoria_gasto_crear(p_nombre varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_id integer;
BEGIN
    PERFORM cat.fn_categoria_gasto_validar_nombre(NULL, p_nombre);
    INSERT INTO cat.categoria_gasto (nombre, es_sistema, usuario_creacion_id)
    VALUES (btrim(p_nombre), false, p_usuario_accion_id)
    RETURNING categoria_gasto_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-07', 'CREAR', 'cat.categoria_gasto', v_id,
        jsonb_build_object('antes', NULL, 'despues', cat.fn_categoria_gasto_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

CREATE FUNCTION cat.fn_categoria_gasto_editar(p_id integer, p_nombre varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_antes jsonb;
BEGIN
    PERFORM cat.fn_categoria_gasto_bloquear_editable(p_id);
    PERFORM cat.fn_categoria_gasto_validar_nombre(p_id, p_nombre);

    v_antes := cat.fn_categoria_gasto_json(p_id);
    UPDATE cat.categoria_gasto
       SET nombre = btrim(p_nombre), fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE categoria_gasto_id = p_id;

    IF v_antes <> cat.fn_categoria_gasto_json(p_id) THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-07', 'EDITAR', 'cat.categoria_gasto', p_id,
            jsonb_build_object('antes', v_antes, 'despues', cat.fn_categoria_gasto_json(p_id)), p_direccion_ip);
    END IF;
END
$$;

CREATE FUNCTION cat.fn_categoria_gasto_cambiar_estado(p_id integer, p_activo boolean, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_c     cat.categoria_gasto;
    v_antes jsonb;
BEGIN
    v_c := cat.fn_categoria_gasto_bloquear_editable(p_id);
    IF v_c.activo = p_activo THEN
        RETURN;
    END IF;

    v_antes := cat.fn_categoria_gasto_json(p_id);
    UPDATE cat.categoria_gasto
       SET activo = p_activo, fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE categoria_gasto_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-07', CASE WHEN p_activo THEN 'ACTIVAR' ELSE 'DESACTIVAR' END,
        'cat.categoria_gasto', p_id,
        jsonb_build_object('antes', v_antes, 'despues', cat.fn_categoria_gasto_json(p_id)), p_direccion_ip);
END
$$;

-- ---------------------------------------------------------------------------
-- MNT-08 Proveedores
-- ---------------------------------------------------------------------------
CREATE TABLE cat.proveedor (
    proveedor_id            integer      GENERATED ALWAYS AS IDENTITY,
    nombre                  varchar(150) NOT NULL,
    rtn                     char(14),
    telefono                varchar(50),
    contacto                varchar(150),
    activo                  boolean      NOT NULL DEFAULT true,
    fecha_creacion          timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_proveedor PRIMARY KEY (proveedor_id),
    CONSTRAINT uq_proveedor_rtn UNIQUE (rtn),
    CONSTRAINT fk_proveedor_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_proveedor_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_proveedor_nombre CHECK (btrim(nombre) <> ''),
    CONSTRAINT ck_proveedor_rtn CHECK (rtn ~ '^[0-9]{14}$')
);

CREATE UNIQUE INDEX uq_proveedor_nombre ON cat.proveedor (cfg.fn_texto_clave(nombre));

COMMENT ON TABLE cat.proveedor IS 'Proveedores (MNT-08). Nombre único; RTN opcional, único si se llena.';

CREATE FUNCTION cat.fn_proveedor_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('nombre', p.nombre, 'rtn', p.rtn, 'telefono', p.telefono,
                              'contacto', p.contacto, 'activo', p.activo)
    FROM cat.proveedor p
    WHERE p.proveedor_id = p_id
$$;

-- Búsqueda por nombre, RTN o contacto.
CREATE FUNCTION cat.fn_proveedor_listar(p_texto varchar, p_activo boolean, p_limite integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    proveedor_id integer,
    nombre       varchar,
    rtn          char(14),
    telefono     varchar,
    contacto     varchar,
    activo       boolean,
    total_filas  bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT p.proveedor_id, p.nombre, p.rtn, p.telefono, p.contacto, p.activo, count(*) OVER ()
    FROM cat.proveedor p
    WHERE (p_id IS NULL OR p.proveedor_id = p_id)
      AND (p_activo IS NULL OR p.activo = p_activo)
      AND cfg.fn_texto_contiene(p.nombre || ' ' || coalesce(p.rtn, '') || ' ' || coalesce(p.contacto, ''), p_texto)
    ORDER BY cfg.fn_texto_clave(p.nombre), p.proveedor_id
    LIMIT p_limite
$$;

CREATE FUNCTION cat.fn_proveedor_validar(p_id integer, p_nombre varchar, p_rtn varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_rtn varchar := nullif(btrim(p_rtn), '');
BEGIN
    IF nullif(btrim(p_nombre), '') IS NULL THEN
        PERFORM cfg.fn_error('51202', 'El nombre es obligatorio.');
    END IF;
    IF v_rtn IS NOT NULL AND v_rtn !~ '^[0-9]{14}$' THEN
        PERFORM cfg.fn_error('51225', 'El RTN debe tener 14 dígitos, sin guiones.');
    END IF;
    IF EXISTS (SELECT 1 FROM cat.proveedor p
               WHERE cfg.fn_texto_clave(p.nombre) = cfg.fn_texto_clave(p_nombre) AND p.proveedor_id IS DISTINCT FROM p_id) THEN
        PERFORM cfg.fn_error('51203', 'Ya existe un proveedor con ese nombre.');
    END IF;
    IF v_rtn IS NOT NULL AND EXISTS (SELECT 1 FROM cat.proveedor p WHERE p.rtn = v_rtn AND p.proveedor_id IS DISTINCT FROM p_id) THEN
        PERFORM cfg.fn_error('51226', 'Ya existe un proveedor con el RTN ' || v_rtn || '.');
    END IF;
END
$$;

CREATE FUNCTION cat.fn_proveedor_crear(p_nombre varchar, p_rtn varchar, p_telefono varchar, p_contacto varchar,
                                       p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_id integer;
BEGIN
    PERFORM cat.fn_proveedor_validar(NULL, p_nombre, p_rtn);
    INSERT INTO cat.proveedor (nombre, rtn, telefono, contacto, usuario_creacion_id)
    VALUES (btrim(p_nombre), nullif(btrim(p_rtn), ''), nullif(btrim(p_telefono), ''), nullif(btrim(p_contacto), ''),
            p_usuario_accion_id)
    RETURNING proveedor_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-08', 'CREAR', 'cat.proveedor', v_id,
        jsonb_build_object('antes', NULL, 'despues', cat.fn_proveedor_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

CREATE FUNCTION cat.fn_proveedor_editar(p_id integer, p_nombre varchar, p_rtn varchar, p_telefono varchar, p_contacto varchar,
                                        p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_antes jsonb;
BEGIN
    PERFORM 1 FROM cat.proveedor WHERE proveedor_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51224', 'El proveedor no existe.', 'NO_ENCONTRADO');
    END IF;
    PERFORM cat.fn_proveedor_validar(p_id, p_nombre, p_rtn);

    v_antes := cat.fn_proveedor_json(p_id);
    UPDATE cat.proveedor
       SET nombre                  = btrim(p_nombre),
           rtn                     = nullif(btrim(p_rtn), ''),
           telefono                = nullif(btrim(p_telefono), ''),
           contacto                = nullif(btrim(p_contacto), ''),
           fecha_modificacion      = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE proveedor_id = p_id;

    IF v_antes <> cat.fn_proveedor_json(p_id) THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-08', 'EDITAR', 'cat.proveedor', p_id,
            jsonb_build_object('antes', v_antes, 'despues', cat.fn_proveedor_json(p_id)), p_direccion_ip);
    END IF;
END
$$;

CREATE FUNCTION cat.fn_proveedor_cambiar_estado(p_id integer, p_activo boolean, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_p     cat.proveedor;
    v_antes jsonb;
BEGIN
    SELECT * INTO v_p FROM cat.proveedor WHERE proveedor_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51224', 'El proveedor no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_p.activo = p_activo THEN
        RETURN;
    END IF;

    v_antes := cat.fn_proveedor_json(p_id);
    UPDATE cat.proveedor
       SET activo = p_activo, fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE proveedor_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-08', CASE WHEN p_activo THEN 'ACTIVAR' ELSE 'DESACTIVAR' END,
        'cat.proveedor', p_id, jsonb_build_object('antes', v_antes, 'despues', cat.fn_proveedor_json(p_id)), p_direccion_ip);
END
$$;
