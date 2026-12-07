-- V013: MNT-05 Impuestos, MNT-04 Categorías de artículos, MNT-02 Servicios y MNT-03 Artículos
-- (especificación §4.3; decisiones F3B-2, F3B-3, F3B-4 y F3B-8).
--   - cfg.fn_texto_clave: clave de comparación sin mayúsculas, sin tildes y sin espacios de más.
--     Los nombres únicos de todos los catálogos usan índices sobre ella (F3B-8).
--   - Impuestos: EXENTO, ISV15 e ISV18 (código fijo: decide la columna de los totales). No se
--     crean ni se desactivan (F3B-4). Nombre y porcentaje se editan con bitácora; los documentos
--     guardan el porcentaje al emitirse (Fase 6), así el cambio afecta solo a los nuevos.
--   - Servicios: precio sin ISV > 0 e impuesto; no tienen columnas de inventario: nunca lo controlan.
--   - Artículos: código opcional único sin importar mayúsculas, presentación opcional, categoría,
--     precio > 0, costo promedio ≥ 0, control de inventario y existencia mínima. El costo y el
--     control se editan solo sin movimientos (cat.fn_articulo_tiene_movimientos: la Fase 5 la
--     reemplaza cuando exista inv.movimiento). La existencia no está aquí: es de inventario.
--   - Una categoría no se desactiva con artículos activos; no se activa ni se asigna un artículo
--     con su categoría inactiva. Orden de bloqueos: categoría → artículo.
--   - Desactivar un registro usa la acción EDITAR. Todo cambio va a la bitácora con antes y después.
-- Errores 512xx.

-- ---------------------------------------------------------------------------
-- Clave de comparación de textos (índices únicos y búsqueda)
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_texto_clave(p_texto text)
RETURNS text
LANGUAGE sql
IMMUTABLE
PARALLEL SAFE
AS $$
    SELECT lower(public.unaccent('public.unaccent'::regdictionary,
                                 regexp_replace(btrim(p_texto), '\s+', ' ', 'g')))
$$;

COMMENT ON FUNCTION cfg.fn_texto_clave(text) IS
    'Texto sin mayúsculas, sin tildes y con espacios simples: para nombres únicos y búsquedas.';

-- ¿p_texto (búsqueda) aparece dentro de p_campos? Sin mayúsculas ni tildes; vacío = todo.
CREATE FUNCTION cfg.fn_texto_contiene(p_campos text, p_texto text)
RETURNS boolean
LANGUAGE sql
IMMUTABLE
PARALLEL SAFE
AS $$
    SELECT nullif(btrim(p_texto), '') IS NULL
        OR strpos(cfg.fn_texto_clave(coalesce(p_campos, '')), cfg.fn_texto_clave(p_texto)) > 0
$$;

-- ---------------------------------------------------------------------------
-- MNT-05 Impuestos
-- ---------------------------------------------------------------------------
CREATE TABLE cat.impuesto (
    impuesto_id             integer      GENERATED ALWAYS AS IDENTITY,
    codigo                  varchar(10)  NOT NULL,
    nombre                  varchar(50)  NOT NULL,
    porcentaje              numeric(5,2) NOT NULL,
    orden                   smallint     NOT NULL,
    fecha_creacion          timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_impuesto PRIMARY KEY (impuesto_id),
    CONSTRAINT uq_impuesto_codigo UNIQUE (codigo),
    CONSTRAINT fk_impuesto_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_impuesto_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_impuesto_codigo CHECK (codigo IN ('EXENTO', 'ISV15', 'ISV18')),
    CONSTRAINT ck_impuesto_nombre CHECK (btrim(nombre) <> ''),
    -- El Exento siempre es 0 %; los ISV, más de 0 y hasta 100 %.
    CONSTRAINT ck_impuesto_porcentaje CHECK (
        (codigo = 'EXENTO' AND porcentaje = 0) OR (codigo <> 'EXENTO' AND porcentaje > 0 AND porcentaje <= 100))
);

CREATE UNIQUE INDEX uq_impuesto_nombre ON cat.impuesto (cfg.fn_texto_clave(nombre));

COMMENT ON TABLE cat.impuesto IS 'Impuestos (MNT-05). No se crean ni se desactivan (F3B-4).';
COMMENT ON COLUMN cat.impuesto.codigo IS
    'EXENTO, ISV15 o ISV18: columna de los totales (exento, gravado 15, gravado 18), aunque cambie el porcentaje.';

INSERT INTO cat.impuesto (codigo, nombre, porcentaje, orden) VALUES
    ('EXENTO', 'Exento', 0, 1),
    ('ISV15', 'ISV 15 %', 15, 2),
    ('ISV18', 'ISV 18 %', 18, 3);

CREATE FUNCTION cat.fn_impuesto_json(p_impuesto_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('codigo', i.codigo, 'nombre', i.nombre, 'porcentaje', i.porcentaje)
    FROM cat.impuesto i
    WHERE i.impuesto_id = p_impuesto_id
$$;

CREATE FUNCTION cat.fn_impuesto_listar()
RETURNS TABLE (
    impuesto_id        integer,
    codigo             varchar,
    nombre             varchar,
    porcentaje         numeric,
    fecha_modificacion timestamp(0)
)
LANGUAGE sql
STABLE
AS $$
    SELECT i.impuesto_id, i.codigo, i.nombre, i.porcentaje, i.fecha_modificacion
    FROM cat.impuesto i
    ORDER BY i.orden
$$;

-- MNT-05 · EDITAR: nombre y porcentaje (el del Exento no se edita).
CREATE FUNCTION cat.fn_impuesto_editar(
    p_impuesto_id       integer,
    p_nombre            varchar,
    p_porcentaje        numeric,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_i     cat.impuesto;
    v_antes jsonb;
BEGIN
    SELECT * INTO v_i FROM cat.impuesto WHERE impuesto_id = p_impuesto_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51201', 'El impuesto no existe.', 'NO_ENCONTRADO');
    END IF;
    IF nullif(btrim(p_nombre), '') IS NULL THEN
        PERFORM cfg.fn_error('51202', 'El nombre es obligatorio.');
    END IF;
    IF v_i.codigo = 'EXENTO' AND p_porcentaje IS DISTINCT FROM 0 THEN
        PERFORM cfg.fn_error('51205', 'El porcentaje del impuesto exento es 0 % y no se edita.');
    END IF;
    IF v_i.codigo <> 'EXENTO' AND (p_porcentaje IS NULL OR p_porcentaje <= 0 OR p_porcentaje > 100
                                   OR p_porcentaje <> round(p_porcentaje, 2)) THEN
        PERFORM cfg.fn_error('51204', 'El porcentaje debe ser mayor que 0 y hasta 100, con dos decimales como máximo.');
    END IF;
    IF EXISTS (SELECT 1 FROM cat.impuesto i
               WHERE cfg.fn_texto_clave(i.nombre) = cfg.fn_texto_clave(p_nombre) AND i.impuesto_id <> p_impuesto_id) THEN
        PERFORM cfg.fn_error('51203', 'Ya existe un impuesto con ese nombre.');
    END IF;

    v_antes := cat.fn_impuesto_json(p_impuesto_id);
    UPDATE cat.impuesto
       SET nombre                  = btrim(p_nombre),
           porcentaje              = p_porcentaje,
           fecha_modificacion      = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE impuesto_id = p_impuesto_id;

    IF v_antes <> cat.fn_impuesto_json(p_impuesto_id) THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-05', 'EDITAR', 'cat.impuesto', p_impuesto_id,
            jsonb_build_object('antes', v_antes, 'despues', cat.fn_impuesto_json(p_impuesto_id)), p_direccion_ip);
    END IF;
END
$$;

-- Impuesto que se asigna a un servicio o artículo: existe (FOR SHARE: no cambia mientras tanto).
CREATE FUNCTION cat.fn_impuesto_verificar(p_impuesto_id integer)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    PERFORM 1 FROM cat.impuesto WHERE impuesto_id = p_impuesto_id FOR SHARE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51201', 'El impuesto no existe.', 'NO_ENCONTRADO');
    END IF;
END
$$;

-- ---------------------------------------------------------------------------
-- MNT-04 Categorías de artículos
-- ---------------------------------------------------------------------------
CREATE TABLE cat.categoria_articulo (
    categoria_articulo_id   integer      GENERATED ALWAYS AS IDENTITY,
    nombre                  varchar(100) NOT NULL,
    activo                  boolean      NOT NULL DEFAULT true,
    fecha_creacion          timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_categoria_articulo PRIMARY KEY (categoria_articulo_id),
    CONSTRAINT fk_categoria_articulo_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_categoria_articulo_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_categoria_articulo_nombre CHECK (btrim(nombre) <> '')
);

CREATE UNIQUE INDEX uq_categoria_articulo_nombre ON cat.categoria_articulo (cfg.fn_texto_clave(nombre));

COMMENT ON TABLE cat.categoria_articulo IS 'Categorías de artículos (MNT-04). No se desactiva con artículos activos.';

CREATE FUNCTION cat.fn_categoria_articulo_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('nombre', c.nombre, 'activo', c.activo)
    FROM cat.categoria_articulo c
    WHERE c.categoria_articulo_id = p_id
$$;

CREATE FUNCTION cat.fn_categoria_articulo_validar_nombre(p_id integer, p_nombre varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    IF nullif(btrim(p_nombre), '') IS NULL THEN
        PERFORM cfg.fn_error('51202', 'El nombre es obligatorio.');
    END IF;
    IF EXISTS (SELECT 1 FROM cat.categoria_articulo c
               WHERE cfg.fn_texto_clave(c.nombre) = cfg.fn_texto_clave(p_nombre)
                 AND c.categoria_articulo_id IS DISTINCT FROM p_id) THEN
        PERFORM cfg.fn_error('51203', 'Ya existe una categoría de artículos con ese nombre.');
    END IF;
END
$$;

CREATE FUNCTION cat.fn_categoria_articulo_crear(p_nombre varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_id integer;
BEGIN
    PERFORM cat.fn_categoria_articulo_validar_nombre(NULL, p_nombre);
    INSERT INTO cat.categoria_articulo (nombre, usuario_creacion_id)
    VALUES (btrim(p_nombre), p_usuario_accion_id)
    RETURNING categoria_articulo_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-04', 'CREAR', 'cat.categoria_articulo', v_id,
        jsonb_build_object('antes', NULL, 'despues', cat.fn_categoria_articulo_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

CREATE FUNCTION cat.fn_categoria_articulo_editar(p_id integer, p_nombre varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_antes jsonb;
BEGIN
    PERFORM 1 FROM cat.categoria_articulo WHERE categoria_articulo_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51206', 'La categoría de artículos no existe.', 'NO_ENCONTRADO');
    END IF;
    PERFORM cat.fn_categoria_articulo_validar_nombre(p_id, p_nombre);

    v_antes := cat.fn_categoria_articulo_json(p_id);
    UPDATE cat.categoria_articulo
       SET nombre = btrim(p_nombre), fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE categoria_articulo_id = p_id;

    IF v_antes <> cat.fn_categoria_articulo_json(p_id) THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-04', 'EDITAR', 'cat.categoria_articulo', p_id,
            jsonb_build_object('antes', v_antes, 'despues', cat.fn_categoria_articulo_json(p_id)), p_direccion_ip);
    END IF;
END
$$;

-- MNT-04 · EDITAR: activar o desactivar. No se desactiva con artículos activos.
CREATE FUNCTION cat.fn_categoria_articulo_cambiar_estado(p_id integer, p_activo boolean, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_c       cat.categoria_articulo;
    v_activos bigint;
    v_antes   jsonb;
BEGIN
    -- Orden de bloqueos: categoría → artículo. FOR UPDATE espera a quien esté activando o
    -- asignando un artículo de esta categoría (FOR SHARE) y luego ve su artículo confirmado.
    SELECT * INTO v_c FROM cat.categoria_articulo WHERE categoria_articulo_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51206', 'La categoría de artículos no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_c.activo = p_activo THEN
        RETURN;
    END IF;
    IF NOT p_activo THEN
        SELECT count(*) INTO v_activos FROM cat.articulo WHERE categoria_articulo_id = p_id AND activo;
        IF v_activos > 0 THEN
            PERFORM cfg.fn_error('51207', 'No se puede desactivar la categoría "' || v_c.nombre || '": tiene '
                || v_activos || ' artículo(s) activo(s).');
        END IF;
    END IF;

    v_antes := cat.fn_categoria_articulo_json(p_id);
    UPDATE cat.categoria_articulo
       SET activo = p_activo, fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE categoria_articulo_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-04', CASE WHEN p_activo THEN 'ACTIVAR' ELSE 'DESACTIVAR' END,
        'cat.categoria_articulo', p_id,
        jsonb_build_object('antes', v_antes, 'despues', cat.fn_categoria_articulo_json(p_id)), p_direccion_ip);
END
$$;

-- Categoría que se asigna a un artículo activo: existe y está activa. FOR SHARE hasta el fin de
-- la transacción, para que no se desactive mientras tanto.
CREATE FUNCTION cat.fn_categoria_articulo_verificar(p_id integer, p_debe_estar_activa boolean)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_c cat.categoria_articulo;
BEGIN
    SELECT * INTO v_c FROM cat.categoria_articulo WHERE categoria_articulo_id = p_id FOR SHARE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51206', 'La categoría de artículos no existe.', 'NO_ENCONTRADO');
    END IF;
    IF p_debe_estar_activa AND NOT v_c.activo THEN
        PERFORM cfg.fn_error('51210', 'La categoría "' || v_c.nombre || '" está inactiva: actívela o elija otra.');
    END IF;
END
$$;

-- ---------------------------------------------------------------------------
-- MNT-02 Servicios
-- ---------------------------------------------------------------------------
CREATE TABLE cat.servicio (
    servicio_id             integer       GENERATED ALWAYS AS IDENTITY,
    nombre                  varchar(150)  NOT NULL,
    precio                  numeric(14,2) NOT NULL,
    impuesto_id             integer       NOT NULL,
    activo                  boolean       NOT NULL DEFAULT true,
    fecha_creacion          timestamp(0)  NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_servicio PRIMARY KEY (servicio_id),
    CONSTRAINT fk_servicio_impuesto_id FOREIGN KEY (impuesto_id) REFERENCES cat.impuesto (impuesto_id),
    CONSTRAINT fk_servicio_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_servicio_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_servicio_nombre CHECK (btrim(nombre) <> ''),
    CONSTRAINT ck_servicio_precio CHECK (precio > 0)
);

CREATE UNIQUE INDEX uq_servicio_nombre ON cat.servicio (cfg.fn_texto_clave(nombre));
CREATE INDEX ix_servicio_impuesto_id ON cat.servicio (impuesto_id);

COMMENT ON TABLE cat.servicio IS 'Servicios (MNT-02). Precio sin ISV. Nunca controlan inventario: no tienen columnas de inventario.';

CREATE FUNCTION cat.fn_servicio_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('nombre', s.nombre, 'precio', s.precio, 'impuestoId', s.impuesto_id,
                              'impuesto', i.nombre, 'activo', s.activo)
    FROM cat.servicio s
    JOIN cat.impuesto i ON i.impuesto_id = s.impuesto_id
    WHERE s.servicio_id = p_id
$$;

CREATE FUNCTION cat.fn_servicio_listar(p_texto varchar, p_activo boolean, p_limite integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    servicio_id         integer,
    nombre              varchar,
    precio              numeric,
    impuesto_id         integer,
    impuesto_nombre     varchar,
    impuesto_porcentaje numeric,
    activo              boolean,
    total_filas         bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT s.servicio_id, s.nombre, s.precio, i.impuesto_id, i.nombre, i.porcentaje, s.activo, count(*) OVER ()
    FROM cat.servicio s
    JOIN cat.impuesto i ON i.impuesto_id = s.impuesto_id
    WHERE (p_id IS NULL OR s.servicio_id = p_id)
      AND (p_activo IS NULL OR s.activo = p_activo)
      AND cfg.fn_texto_contiene(s.nombre, p_texto)
    ORDER BY cfg.fn_texto_clave(s.nombre), s.servicio_id
    LIMIT p_limite
$$;

CREATE FUNCTION cat.fn_servicio_validar(p_id integer, p_nombre varchar, p_precio numeric, p_impuesto_id integer)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    IF nullif(btrim(p_nombre), '') IS NULL THEN
        PERFORM cfg.fn_error('51202', 'El nombre es obligatorio.');
    END IF;
    IF p_precio IS NULL OR p_precio <= 0 OR p_precio <> round(p_precio, 2) THEN
        PERFORM cfg.fn_error('51209', 'El precio sin ISV debe ser mayor que 0, con dos decimales como máximo.');
    END IF;
    PERFORM cat.fn_impuesto_verificar(p_impuesto_id);
    IF EXISTS (SELECT 1 FROM cat.servicio s
               WHERE cfg.fn_texto_clave(s.nombre) = cfg.fn_texto_clave(p_nombre) AND s.servicio_id IS DISTINCT FROM p_id) THEN
        PERFORM cfg.fn_error('51203', 'Ya existe un servicio con ese nombre.');
    END IF;
END
$$;

CREATE FUNCTION cat.fn_servicio_crear(p_nombre varchar, p_precio numeric, p_impuesto_id integer,
                                      p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_id integer;
BEGIN
    PERFORM cat.fn_servicio_validar(NULL, p_nombre, p_precio, p_impuesto_id);
    INSERT INTO cat.servicio (nombre, precio, impuesto_id, usuario_creacion_id)
    VALUES (btrim(p_nombre), p_precio, p_impuesto_id, p_usuario_accion_id)
    RETURNING servicio_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-02', 'CREAR', 'cat.servicio', v_id,
        jsonb_build_object('antes', NULL, 'despues', cat.fn_servicio_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

CREATE FUNCTION cat.fn_servicio_editar(p_id integer, p_nombre varchar, p_precio numeric, p_impuesto_id integer,
                                       p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_antes jsonb;
BEGIN
    PERFORM 1 FROM cat.servicio WHERE servicio_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51208', 'El servicio no existe.', 'NO_ENCONTRADO');
    END IF;
    PERFORM cat.fn_servicio_validar(p_id, p_nombre, p_precio, p_impuesto_id);

    v_antes := cat.fn_servicio_json(p_id);
    UPDATE cat.servicio
       SET nombre = btrim(p_nombre), precio = p_precio, impuesto_id = p_impuesto_id,
           fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE servicio_id = p_id;

    IF v_antes <> cat.fn_servicio_json(p_id) THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-02', 'EDITAR', 'cat.servicio', p_id,
            jsonb_build_object('antes', v_antes, 'despues', cat.fn_servicio_json(p_id)), p_direccion_ip);
    END IF;
END
$$;

-- MNT-02 · EDITAR. Los impuestos no se desactivan (F3B-4): activar no depende de ellos.
CREATE FUNCTION cat.fn_servicio_cambiar_estado(p_id integer, p_activo boolean, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_s     cat.servicio;
    v_antes jsonb;
BEGIN
    SELECT * INTO v_s FROM cat.servicio WHERE servicio_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51208', 'El servicio no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_s.activo = p_activo THEN
        RETURN;
    END IF;

    v_antes := cat.fn_servicio_json(p_id);
    UPDATE cat.servicio
       SET activo = p_activo, fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE servicio_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-02', CASE WHEN p_activo THEN 'ACTIVAR' ELSE 'DESACTIVAR' END,
        'cat.servicio', p_id, jsonb_build_object('antes', v_antes, 'despues', cat.fn_servicio_json(p_id)), p_direccion_ip);
END
$$;

-- ---------------------------------------------------------------------------
-- MNT-03 Artículos
-- ---------------------------------------------------------------------------
CREATE TABLE cat.articulo (
    articulo_id             integer       GENERATED ALWAYS AS IDENTITY,
    codigo                  varchar(30),
    nombre                  varchar(150)  NOT NULL,
    presentacion            varchar(50),
    categoria_articulo_id   integer       NOT NULL,
    impuesto_id             integer       NOT NULL,
    precio                  numeric(14,2) NOT NULL,
    costo_promedio          numeric(18,6) NOT NULL DEFAULT 0,
    controla_inventario     boolean       NOT NULL DEFAULT true,
    existencia_minima       integer       NOT NULL DEFAULT 0,
    activo                  boolean       NOT NULL DEFAULT true,
    fecha_creacion          timestamp(0)  NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_articulo PRIMARY KEY (articulo_id),
    CONSTRAINT fk_articulo_categoria_articulo_id FOREIGN KEY (categoria_articulo_id) REFERENCES cat.categoria_articulo (categoria_articulo_id),
    CONSTRAINT fk_articulo_impuesto_id FOREIGN KEY (impuesto_id) REFERENCES cat.impuesto (impuesto_id),
    CONSTRAINT fk_articulo_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_articulo_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_articulo_codigo CHECK (btrim(codigo) <> ''),
    CONSTRAINT ck_articulo_nombre CHECK (btrim(nombre) <> ''),
    CONSTRAINT ck_articulo_presentacion CHECK (btrim(presentacion) <> ''),
    CONSTRAINT ck_articulo_precio CHECK (precio > 0),
    CONSTRAINT ck_articulo_costo_promedio CHECK (costo_promedio >= 0),
    -- La mínima solo aplica a los que controlan inventario.
    CONSTRAINT ck_articulo_existencia_minima CHECK (existencia_minima >= 0 AND (controla_inventario OR existencia_minima = 0))
);

CREATE UNIQUE INDEX uq_articulo_nombre ON cat.articulo (cfg.fn_texto_clave(nombre));
CREATE UNIQUE INDEX uq_articulo_codigo ON cat.articulo (lower(codigo)) WHERE codigo IS NOT NULL;
CREATE INDEX ix_articulo_categoria_articulo_id ON cat.articulo (categoria_articulo_id) WHERE activo;
CREATE INDEX ix_articulo_impuesto_id ON cat.articulo (impuesto_id);

COMMENT ON TABLE cat.articulo IS
    'Artículos (MNT-03). Precio sin ISV. La existencia es de inventario (Fase 5) y nunca se edita aquí.';
COMMENT ON COLUMN cat.articulo.costo_promedio IS
    'Costo promedio ponderado: lo recalcula la compra (Fase 5). Aquí se edita solo sin movimientos.';

-- MNT-04: listado de categorías (aquí porque cuenta los artículos activos).
-- Listado con tope (p_id: uno solo). articulos_activos: para avisar antes de desactivar.
CREATE FUNCTION cat.fn_categoria_articulo_listar(p_texto varchar, p_activo boolean, p_limite integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    categoria_articulo_id integer,
    nombre                varchar,
    activo                boolean,
    articulos_activos     bigint,
    total_filas           bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT c.categoria_articulo_id, c.nombre, c.activo,
           (SELECT count(*) FROM cat.articulo a WHERE a.categoria_articulo_id = c.categoria_articulo_id AND a.activo),
           count(*) OVER ()
    FROM cat.categoria_articulo c
    WHERE (p_id IS NULL OR c.categoria_articulo_id = p_id)
      AND (p_activo IS NULL OR c.activo = p_activo)
      AND cfg.fn_texto_contiene(c.nombre, p_texto)
    ORDER BY cfg.fn_texto_clave(c.nombre), c.categoria_articulo_id
    LIMIT p_limite
$$;

-- ¿El artículo tiene movimientos de inventario? Hasta la Fase 5 no existen movimientos;
-- la Fase 5 reemplaza esta función (CREATE OR REPLACE) para consultar inv.movimiento.
CREATE FUNCTION cat.fn_articulo_tiene_movimientos(p_articulo_id integer)
RETURNS boolean
LANGUAGE sql
STABLE
AS $$
    SELECT false
$$;

CREATE FUNCTION cat.fn_articulo_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('codigo', a.codigo, 'nombre', a.nombre, 'presentacion', a.presentacion,
                              'categoriaArticuloId', a.categoria_articulo_id, 'categoria', c.nombre,
                              'impuestoId', a.impuesto_id, 'impuesto', i.nombre, 'precio', a.precio,
                              'costoPromedio', a.costo_promedio, 'controlaInventario', a.controla_inventario,
                              'existenciaMinima', a.existencia_minima, 'activo', a.activo)
    FROM cat.articulo a
    JOIN cat.categoria_articulo c ON c.categoria_articulo_id = a.categoria_articulo_id
    JOIN cat.impuesto i ON i.impuesto_id = a.impuesto_id
    WHERE a.articulo_id = p_id
$$;

-- Búsqueda por código, nombre o presentación.
CREATE FUNCTION cat.fn_articulo_listar(p_texto varchar, p_categoria_articulo_id integer, p_activo boolean,
                                       p_limite integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    articulo_id           integer,
    codigo                varchar,
    nombre                varchar,
    presentacion          varchar,
    categoria_articulo_id integer,
    categoria_nombre      varchar,
    categoria_activa      boolean,
    impuesto_id           integer,
    impuesto_nombre       varchar,
    impuesto_porcentaje   numeric,
    precio                numeric,
    costo_promedio        numeric,
    controla_inventario   boolean,
    existencia_minima     integer,
    activo                boolean,
    tiene_movimientos     boolean,
    total_filas           bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT a.articulo_id, a.codigo, a.nombre, a.presentacion, c.categoria_articulo_id, c.nombre, c.activo,
           i.impuesto_id, i.nombre, i.porcentaje, a.precio, a.costo_promedio, a.controla_inventario,
           a.existencia_minima, a.activo, cat.fn_articulo_tiene_movimientos(a.articulo_id), count(*) OVER ()
    FROM cat.articulo a
    JOIN cat.categoria_articulo c ON c.categoria_articulo_id = a.categoria_articulo_id
    JOIN cat.impuesto i ON i.impuesto_id = a.impuesto_id
    WHERE (p_id IS NULL OR a.articulo_id = p_id)
      AND (p_categoria_articulo_id IS NULL OR a.categoria_articulo_id = p_categoria_articulo_id)
      AND (p_activo IS NULL OR a.activo = p_activo)
      AND cfg.fn_texto_contiene(coalesce(a.codigo, '') || ' ' || a.nombre || ' ' || coalesce(a.presentacion, ''), p_texto)
    ORDER BY cfg.fn_texto_clave(a.nombre), a.articulo_id
    LIMIT p_limite
$$;

-- Validaciones comunes de crear y editar (sin la categoría, que se bloquea antes).
CREATE FUNCTION cat.fn_articulo_validar(
    p_id                  integer,
    p_codigo              varchar,
    p_nombre              varchar,
    p_impuesto_id         integer,
    p_precio              numeric,
    p_costo_promedio      numeric,
    p_controla_inventario boolean,
    p_existencia_minima   integer
)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    IF nullif(btrim(p_nombre), '') IS NULL THEN
        PERFORM cfg.fn_error('51202', 'El nombre es obligatorio.');
    END IF;
    IF p_precio IS NULL OR p_precio <= 0 OR p_precio <> round(p_precio, 2) THEN
        PERFORM cfg.fn_error('51209', 'El precio sin ISV debe ser mayor que 0, con dos decimales como máximo.');
    END IF;
    IF p_costo_promedio IS NULL OR p_costo_promedio < 0 THEN
        PERFORM cfg.fn_error('51212', 'El costo promedio no puede ser negativo (use 0 para muestras médicas).');
    END IF;
    IF p_controla_inventario IS NULL THEN
        PERFORM cfg.fn_error('51213', 'Indique si el artículo controla inventario.');
    END IF;
    IF p_existencia_minima IS NULL OR p_existencia_minima < 0 THEN
        PERFORM cfg.fn_error('51213', 'La existencia mínima debe ser un número entero de 0 o más.');
    END IF;
    IF NOT p_controla_inventario AND p_existencia_minima > 0 THEN
        PERFORM cfg.fn_error('51213', 'La existencia mínima solo aplica a los artículos que controlan inventario.');
    END IF;
    PERFORM cat.fn_impuesto_verificar(p_impuesto_id);
    IF EXISTS (SELECT 1 FROM cat.articulo a
               WHERE cfg.fn_texto_clave(a.nombre) = cfg.fn_texto_clave(p_nombre) AND a.articulo_id IS DISTINCT FROM p_id) THEN
        PERFORM cfg.fn_error('51203', 'Ya existe un artículo con ese nombre.');
    END IF;
    IF nullif(btrim(p_codigo), '') IS NOT NULL
       AND EXISTS (SELECT 1 FROM cat.articulo a
                   WHERE lower(a.codigo) = lower(btrim(p_codigo)) AND a.articulo_id IS DISTINCT FROM p_id) THEN
        PERFORM cfg.fn_error('51215', 'Ya existe un artículo con el código ' || btrim(p_codigo) || '.');
    END IF;
END
$$;

CREATE FUNCTION cat.fn_articulo_crear(
    p_codigo                varchar,
    p_nombre                varchar,
    p_presentacion          varchar,
    p_categoria_articulo_id integer,
    p_impuesto_id           integer,
    p_precio                numeric,
    p_costo_promedio        numeric,
    p_controla_inventario   boolean,
    p_existencia_minima     integer,
    p_usuario_accion_id     integer,
    p_direccion_ip          varchar
)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_id integer;
BEGIN
    -- Orden de bloqueos: categoría → artículo. El artículo nace activo: su categoría debe estarlo.
    PERFORM cat.fn_categoria_articulo_verificar(p_categoria_articulo_id, true);
    PERFORM cat.fn_articulo_validar(NULL, p_codigo, p_nombre, p_impuesto_id, p_precio, p_costo_promedio,
                                    p_controla_inventario, p_existencia_minima);

    INSERT INTO cat.articulo (codigo, nombre, presentacion, categoria_articulo_id, impuesto_id, precio, costo_promedio,
                              controla_inventario, existencia_minima, usuario_creacion_id)
    VALUES (nullif(btrim(p_codigo), ''), btrim(p_nombre), nullif(btrim(p_presentacion), ''), p_categoria_articulo_id,
            p_impuesto_id, p_precio, p_costo_promedio, p_controla_inventario, p_existencia_minima, p_usuario_accion_id)
    RETURNING articulo_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-03', 'CREAR', 'cat.articulo', v_id,
        jsonb_build_object('antes', NULL, 'despues', cat.fn_articulo_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- MNT-03 · EDITAR. El costo promedio y el control de inventario cambian solo sin movimientos.
CREATE FUNCTION cat.fn_articulo_editar(
    p_id                    integer,
    p_codigo                varchar,
    p_nombre                varchar,
    p_presentacion          varchar,
    p_categoria_articulo_id integer,
    p_impuesto_id           integer,
    p_precio                numeric,
    p_costo_promedio        numeric,
    p_controla_inventario   boolean,
    p_existencia_minima     integer,
    p_usuario_accion_id     integer,
    p_direccion_ip          varchar
)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_a     cat.articulo;
    v_antes jsonb;
BEGIN
    -- Orden de bloqueos: categoría → artículo. Un artículo activo solo pasa a una categoría activa.
    SELECT * INTO v_a FROM cat.articulo WHERE articulo_id = p_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51211', 'El artículo no existe.', 'NO_ENCONTRADO');
    END IF;
    PERFORM cat.fn_categoria_articulo_verificar(p_categoria_articulo_id,
        v_a.activo AND p_categoria_articulo_id <> v_a.categoria_articulo_id);
    SELECT * INTO v_a FROM cat.articulo WHERE articulo_id = p_id FOR UPDATE;

    PERFORM cat.fn_articulo_validar(p_id, p_codigo, p_nombre, p_impuesto_id, p_precio, p_costo_promedio,
                                    p_controla_inventario, p_existencia_minima);
    IF (p_costo_promedio <> v_a.costo_promedio OR p_controla_inventario <> v_a.controla_inventario)
       AND cat.fn_articulo_tiene_movimientos(p_id) THEN
        PERFORM cfg.fn_error('51214',
            'El costo promedio y el control de inventario solo se editan mientras el artículo no tiene movimientos.');
    END IF;

    v_antes := cat.fn_articulo_json(p_id);
    UPDATE cat.articulo
       SET codigo                  = nullif(btrim(p_codigo), ''),
           nombre                  = btrim(p_nombre),
           presentacion            = nullif(btrim(p_presentacion), ''),
           categoria_articulo_id   = p_categoria_articulo_id,
           impuesto_id             = p_impuesto_id,
           precio                  = p_precio,
           costo_promedio          = p_costo_promedio,
           controla_inventario     = p_controla_inventario,
           existencia_minima       = p_existencia_minima,
           fecha_modificacion      = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE articulo_id = p_id;

    IF v_antes <> cat.fn_articulo_json(p_id) THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-03', 'EDITAR', 'cat.articulo', p_id,
            jsonb_build_object('antes', v_antes, 'despues', cat.fn_articulo_json(p_id)), p_direccion_ip);
    END IF;
END
$$;

-- MNT-03 · EDITAR: activar o desactivar. No se activa con la categoría inactiva.
CREATE FUNCTION cat.fn_articulo_cambiar_estado(p_id integer, p_activo boolean, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_a     cat.articulo;
    v_antes jsonb;
BEGIN
    SELECT * INTO v_a FROM cat.articulo WHERE articulo_id = p_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51211', 'El artículo no existe.', 'NO_ENCONTRADO');
    END IF;
    -- Orden de bloqueos: categoría → artículo
    PERFORM cat.fn_categoria_articulo_verificar(v_a.categoria_articulo_id, p_activo);
    SELECT * INTO v_a FROM cat.articulo WHERE articulo_id = p_id FOR UPDATE;
    IF v_a.activo = p_activo THEN
        RETURN;
    END IF;

    v_antes := cat.fn_articulo_json(p_id);
    UPDATE cat.articulo
       SET activo = p_activo, fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE articulo_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'MNT-03', CASE WHEN p_activo THEN 'ACTIVAR' ELSE 'DESACTIVAR' END,
        'cat.articulo', p_id, jsonb_build_object('antes', v_antes, 'despues', cat.fn_articulo_json(p_id)), p_direccion_ip);
END
$$;
