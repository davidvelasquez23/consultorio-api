-- V008: roles (SEG-03), matriz de permisos (SEG-04) y consulta de la bitácora (SEG-06).
-- Reglas:
--   - No se desactiva un rol con usuarios activos (el rol de sistema siempre tiene al
--     menos un administrador activo, así que tampoco se desactiva).
--   - Los roles nuevos nunca son de sistema. Los permisos del rol de sistema no se editan (F2-1).
--   - Quitar un permiso no borra la fila: permitido = false.

-- ---------------------------------------------------------------------------
-- Roles
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_rol_json(p_rol_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('nombre', nombre, 'descripcion', descripcion, 'activo', activo)
    FROM seg.rol WHERE rol_id = p_rol_id
$$;

CREATE FUNCTION seg.fn_rol_listar()
RETURNS TABLE (
    rol_id            integer,
    nombre            varchar,
    descripcion       varchar,
    es_sistema        boolean,
    activo            boolean,
    usuarios_activos  bigint,
    usuarios_total    bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT r.rol_id, r.nombre, r.descripcion, r.es_sistema, r.activo,
           count(u.usuario_id) FILTER (WHERE u.activo), count(u.usuario_id)
    FROM seg.rol r
    LEFT JOIN seg.usuario u ON u.rol_id = r.rol_id
    GROUP BY r.rol_id
    ORDER BY r.es_sistema DESC, r.nombre
$$;

CREATE FUNCTION seg.fn_rol_crear(
    p_nombre            varchar,
    p_descripcion       varchar,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_id integer;
BEGIN
    INSERT INTO seg.rol (nombre, descripcion, es_sistema, usuario_creacion_id)
    VALUES (btrim(p_nombre), nullif(btrim(p_descripcion), ''), false, p_usuario_accion_id)
    RETURNING rol_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'SEG-03', 'CREAR', 'seg.rol', v_id,
        jsonb_build_object('antes', NULL, 'despues', seg.fn_rol_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

CREATE FUNCTION seg.fn_rol_editar(
    p_rol_id            integer,
    p_nombre            varchar,
    p_descripcion       varchar,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_antes jsonb;
BEGIN
    PERFORM 1 FROM seg.rol WHERE rol_id = p_rol_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51006', 'El rol no existe.', 'NO_ENCONTRADO');
    END IF;
    v_antes := seg.fn_rol_json(p_rol_id);

    UPDATE seg.rol
       SET nombre                  = btrim(p_nombre),
           descripcion             = nullif(btrim(p_descripcion), ''),
           fecha_modificacion      = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE rol_id = p_rol_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'SEG-03', 'EDITAR', 'seg.rol', p_rol_id,
        jsonb_build_object('antes', v_antes, 'despues', seg.fn_rol_json(p_rol_id)), p_direccion_ip);
END
$$;

CREATE FUNCTION seg.fn_rol_cambiar_estado(
    p_rol_id            integer,
    p_activo            boolean,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_rol    seg.rol;
    v_antes  jsonb;
    v_activos integer;
BEGIN
    SELECT * INTO v_rol FROM seg.rol WHERE rol_id = p_rol_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51006', 'El rol no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_rol.activo = p_activo THEN
        RETURN; -- sin cambios
    END IF;

    IF NOT p_activo THEN
        SELECT count(*) INTO v_activos FROM seg.usuario WHERE rol_id = p_rol_id AND activo;
        IF v_activos > 0 THEN
            PERFORM cfg.fn_error('51007',
                'No se puede desactivar el rol "' || v_rol.nombre || '": tiene ' || v_activos
                    || CASE WHEN v_activos = 1 THEN ' usuario activo.' ELSE ' usuarios activos.' END);
        END IF;
    END IF;

    v_antes := seg.fn_rol_json(p_rol_id);
    UPDATE seg.rol
       SET activo                  = p_activo,
           fecha_modificacion      = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE rol_id = p_rol_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'SEG-03',
        CASE WHEN p_activo THEN 'ACTIVAR' ELSE 'DESACTIVAR' END, 'seg.rol', p_rol_id,
        jsonb_build_object('antes', v_antes, 'despues', seg.fn_rol_json(p_rol_id)), p_direccion_ip);
END
$$;

-- ---------------------------------------------------------------------------
-- Matriz de permisos (SEG-04)
-- ---------------------------------------------------------------------------
-- Pantallas de la matriz con sus acciones aplicables.
CREATE FUNCTION seg.fn_pantalla_listar()
RETURNS TABLE (
    modulo_codigo   varchar,
    modulo_nombre   varchar,
    pantalla_codigo varchar,
    pantalla_nombre varchar,
    habilitada      boolean,
    acciones        varchar[]
)
LANGUAGE sql
STABLE
AS $$
    SELECT m.codigo, m.nombre, p.codigo, p.nombre, p.habilitada,
           array_agg(pa.accion::varchar ORDER BY array_position(
               ARRAY['VER','CREAR','EDITAR','ANULAR','IMPRIMIR','RECIBO','SIN_STOCK']::varchar[], pa.accion))
    FROM seg.pantalla p
    JOIN seg.modulo m ON m.modulo_id = p.modulo_id
    JOIN seg.pantalla_accion pa ON pa.pantalla_id = p.pantalla_id
    GROUP BY m.codigo, m.nombre, m.orden, p.codigo, p.nombre, p.habilitada, p.orden
    ORDER BY m.orden, p.orden
$$;

-- Guarda la matriz completa de un rol. p_permisos: [{"pantalla":"SEG-02","accion":"VER"}, ...]
-- con todo lo que el rol debe tener; lo que no venga queda en permitido = false.
CREATE FUNCTION seg.fn_permisos_guardar(
    p_rol_id            integer,
    p_permisos          jsonb,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_rol      seg.rol;
    v_invalido text;
    v_antes    jsonb;
    v_despues  jsonb;
BEGIN
    SELECT * INTO v_rol FROM seg.rol WHERE rol_id = p_rol_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51006', 'El rol no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_rol.es_sistema THEN
        PERFORM cfg.fn_error('51009', 'Los permisos del rol administrador no se editan: tiene todos los permisos.');
    END IF;
    IF p_permisos IS NULL OR jsonb_typeof(p_permisos) <> 'array' THEN
        PERFORM cfg.fn_error('51010', 'La lista de permisos no tiene el formato esperado.');
    END IF;

    SELECT x.pantalla || ' · ' || x.accion INTO v_invalido
    FROM jsonb_to_recordset(p_permisos) AS x (pantalla varchar, accion varchar)
    WHERE NOT EXISTS (
        SELECT 1 FROM seg.pantalla p JOIN seg.pantalla_accion pa ON pa.pantalla_id = p.pantalla_id
        WHERE p.codigo = x.pantalla AND pa.accion = x.accion)
    LIMIT 1;
    IF v_invalido IS NOT NULL THEN
        PERFORM cfg.fn_error('51010', 'La acción ' || coalesce(v_invalido, '(vacía)') || ' no aplica a esa pantalla.');
    END IF;

    SELECT coalesce(jsonb_agg(f.pantalla_codigo || ' · ' || f.accion ORDER BY f.pantalla_codigo, f.accion), '[]')
      INTO v_antes FROM seg.fn_permisos_rol(p_rol_id) f;

    INSERT INTO seg.rol_permiso (rol_id, pantalla_id, accion, permitido, usuario_modificacion_id)
    SELECT p_rol_id, pa.pantalla_id, pa.accion,
           EXISTS (SELECT 1 FROM jsonb_to_recordset(p_permisos) AS x (pantalla varchar, accion varchar)
                   WHERE x.pantalla = p.codigo AND x.accion = pa.accion),
           p_usuario_accion_id
    FROM seg.pantalla_accion pa
    JOIN seg.pantalla p ON p.pantalla_id = pa.pantalla_id
    ON CONFLICT (rol_id, pantalla_id, accion) DO UPDATE
        SET permitido               = excluded.permitido,
            fecha_modificacion      = cfg.fn_ahora(),
            usuario_modificacion_id = excluded.usuario_modificacion_id
        WHERE seg.rol_permiso.permitido IS DISTINCT FROM excluded.permitido;

    SELECT coalesce(jsonb_agg(f.pantalla_codigo || ' · ' || f.accion ORDER BY f.pantalla_codigo, f.accion), '[]')
      INTO v_despues FROM seg.fn_permisos_rol(p_rol_id) f;

    IF v_antes IS DISTINCT FROM v_despues THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'SEG-04', 'EDITAR', 'seg.rol', p_rol_id,
            jsonb_build_object('rol', v_rol.nombre, 'antes', v_antes, 'despues', v_despues), p_direccion_ip);
    END IF;
END
$$;

-- ---------------------------------------------------------------------------
-- Bitácora paginada (SEG-06). Fechas en hora de Honduras; p_hasta incluye todo el día.
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_bitacora_listar(
    p_desde           date,
    p_hasta           date,
    p_usuario_id      integer,
    p_pantalla_codigo varchar,
    p_accion          varchar,
    p_pagina          integer,
    p_tamano          integer
)
RETURNS TABLE (
    bitacora_id     bigint,
    fecha           timestamp(0),
    usuario_id      integer,
    nombre_usuario  varchar,
    pantalla_codigo varchar,
    accion          varchar,
    entidad         varchar,
    entidad_id      bigint,
    detalle         jsonb,
    direccion_ip    varchar,
    total_filas     bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT b.bitacora_id, b.fecha, b.usuario_id, u.nombre_usuario, b.pantalla_codigo, b.accion,
           b.entidad, b.entidad_id, b.detalle, b.direccion_ip, count(*) OVER ()
    FROM seg.bitacora b
    LEFT JOIN seg.usuario u ON u.usuario_id = b.usuario_id
    WHERE (p_desde IS NULL OR b.fecha >= p_desde)
      AND (p_hasta IS NULL OR b.fecha < p_hasta + 1)
      AND (p_usuario_id IS NULL OR b.usuario_id = p_usuario_id)
      AND (p_pantalla_codigo IS NULL OR b.pantalla_codigo = p_pantalla_codigo)
      AND (p_accion IS NULL OR b.accion = p_accion)
    ORDER BY b.fecha DESC, b.bitacora_id DESC
    LIMIT p_tamano OFFSET (greatest(p_pagina, 1) - 1) * p_tamano
$$;

-- Valores para los filtros de SEG-06.
CREATE FUNCTION seg.fn_bitacora_acciones()
RETURNS TABLE (accion varchar)
LANGUAGE sql
STABLE
AS $$
    SELECT DISTINCT b.accion FROM seg.bitacora b ORDER BY 1
$$;
