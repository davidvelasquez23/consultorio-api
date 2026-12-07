-- V007: usuarios (SEG-02), cambio de contraseña (SEG-05) y datos de la sesión.
-- Reglas (especificación §4.1):
--   - No se puede desactivar al último administrador ni desactivarse a sí mismo.
--     Tampoco se le quita el rol de administrador al último administrador activo.
--   - El cambio de contraseña y el reseteo suben version_sesion (cierran las demás sesiones).
--   - Contraseña temporal: debe_cambiar_contrasena = true (cambio obligatorio).
--   - No se asigna un rol inactivo ni se activa un usuario cuyo rol está inactivo.
-- "Administrador" = usuario activo con un rol activo es_sistema.
-- Las reglas sobre el conjunto de administradores toman el advisory lock
-- 'seg.administradores' para que dos cambios simultáneos no dejen el sistema sin ninguno.
-- La política de contraseña y BCrypt viven en la API: aquí llega solo el hash.

-- ---------------------------------------------------------------------------
-- Auxiliares
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_administradores_bloquear()
RETURNS void
LANGUAGE sql
AS $$
    SELECT pg_advisory_xact_lock(hashtext('seg.administradores'))
$$;

-- ¿Queda algún administrador activo además de p_usuario_id?
CREATE FUNCTION seg.fn_hay_otro_administrador(p_usuario_id integer)
RETURNS boolean
LANGUAGE sql
STABLE
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM seg.usuario u
        JOIN seg.rol r ON r.rol_id = u.rol_id
        WHERE u.usuario_id <> p_usuario_id AND u.activo AND r.activo AND r.es_sistema
    )
$$;

-- Foto del usuario para el antes/después de la bitácora (nunca incluye el hash).
CREATE FUNCTION seg.fn_usuario_json(p_usuario_id integer)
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
        'debeCambiarContrasena', u.debe_cambiar_contrasena)
    FROM seg.usuario u
    JOIN seg.rol r ON r.rol_id = u.rol_id
    WHERE u.usuario_id = p_usuario_id
$$;

-- Rol asignable: existe y está activo. Lo bloquea en modo compartido hasta el fin
-- de la transacción para que no se desactive mientras tanto.
CREATE FUNCTION seg.fn_rol_verificar_asignable(p_rol_id integer)
RETURNS seg.rol
LANGUAGE plpgsql
AS $$
DECLARE
    v_rol seg.rol;
BEGIN
    SELECT * INTO v_rol FROM seg.rol WHERE rol_id = p_rol_id FOR SHARE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51006', 'El rol no existe.', 'NO_ENCONTRADO');
    END IF;
    IF NOT v_rol.activo THEN
        PERFORM cfg.fn_error('51008', 'El rol "' || v_rol.nombre || '" está inactivo y no se puede asignar.');
    END IF;
    RETURN v_rol;
END
$$;

-- ---------------------------------------------------------------------------
-- Sesión: lo que la API verifica en cada petición con token
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_sesion_obtener(p_usuario_id integer, p_version_sesion integer)
RETURNS TABLE (valida boolean, rol_id integer, debe_cambiar_contrasena boolean, es_administrador boolean)
LANGUAGE sql
STABLE
AS $$
    SELECT coalesce(u.activo AND r.activo AND u.version_sesion = p_version_sesion, false),
           u.rol_id, u.debe_cambiar_contrasena, r.es_sistema
    FROM seg.usuario u
    JOIN seg.rol r ON r.rol_id = u.rol_id
    WHERE u.usuario_id = p_usuario_id
$$;

CREATE FUNCTION seg.fn_usuario_obtener_hash(p_usuario_id integer)
RETURNS varchar
LANGUAGE sql
STABLE
AS $$
    SELECT contrasena_hash FROM seg.usuario WHERE usuario_id = p_usuario_id
$$;

-- ---------------------------------------------------------------------------
-- Consulta (SEG-02): listado con tope y detalle
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_usuario_listar(p_texto varchar, p_rol_id integer, p_activo boolean, p_limite integer)
RETURNS TABLE (
    usuario_id              integer,
    nombre_usuario          varchar,
    nombre_completo         varchar,
    correo                  varchar,
    rol_id                  integer,
    rol_nombre              varchar,
    activo                  boolean,
    debe_cambiar_contrasena boolean,
    bloqueado               boolean,
    fecha_ultimo_acceso     timestamp(0),
    total_filas             bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT u.usuario_id, u.nombre_usuario, u.nombre_completo, u.correo, r.rol_id, r.nombre,
           u.activo, u.debe_cambiar_contrasena, coalesce(u.bloqueado_hasta > cfg.fn_ahora(), false),
           u.fecha_ultimo_acceso, count(*) OVER ()
    FROM seg.usuario u
    JOIN seg.rol r ON r.rol_id = u.rol_id
    WHERE (p_rol_id IS NULL OR u.rol_id = p_rol_id)
      AND (p_activo IS NULL OR u.activo = p_activo)
      AND (nullif(btrim(p_texto), '') IS NULL
           OR public.unaccent(lower(u.nombre_usuario || ' ' || u.nombre_completo || ' ' || coalesce(u.correo, '')))
              LIKE '%' || public.unaccent(lower(btrim(p_texto))) || '%')
    ORDER BY u.nombre_completo, u.usuario_id
    LIMIT p_limite
$$;

CREATE FUNCTION seg.fn_usuario_obtener(p_usuario_id integer)
RETURNS TABLE (
    usuario_id              integer,
    nombre_usuario          varchar,
    nombre_completo         varchar,
    correo                  varchar,
    rol_id                  integer,
    rol_nombre              varchar,
    activo                  boolean,
    debe_cambiar_contrasena boolean,
    bloqueado               boolean,
    fecha_ultimo_acceso     timestamp(0)
)
LANGUAGE sql
STABLE
AS $$
    SELECT u.usuario_id, u.nombre_usuario, u.nombre_completo, u.correo, r.rol_id, r.nombre,
           u.activo, u.debe_cambiar_contrasena, coalesce(u.bloqueado_hasta > cfg.fn_ahora(), false),
           u.fecha_ultimo_acceso
    FROM seg.usuario u
    JOIN seg.rol r ON r.rol_id = u.rol_id
    WHERE u.usuario_id = p_usuario_id
$$;

-- ---------------------------------------------------------------------------
-- Crear (SEG-02 · CREAR): siempre con contraseña temporal
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_usuario_crear(
    p_nombre_usuario    varchar,
    p_nombre_completo   varchar,
    p_correo            varchar,
    p_rol_id            integer,
    p_contrasena_hash   varchar,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_id integer;
BEGIN
    PERFORM seg.fn_rol_verificar_asignable(p_rol_id);

    INSERT INTO seg.usuario (nombre_usuario, nombre_completo, correo, contrasena_hash, rol_id,
                             debe_cambiar_contrasena, usuario_creacion_id)
    VALUES (btrim(p_nombre_usuario), btrim(p_nombre_completo), nullif(btrim(p_correo), ''), p_contrasena_hash,
            p_rol_id, true, p_usuario_accion_id)
    RETURNING usuario_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'SEG-02', 'CREAR', 'seg.usuario', v_id,
        jsonb_build_object('antes', NULL, 'despues', seg.fn_usuario_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- ---------------------------------------------------------------------------
-- Editar (SEG-02 · EDITAR): nombre, correo y rol. Cambiar el rol cierra sus sesiones.
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_usuario_editar(
    p_usuario_id        integer,
    p_nombre_completo   varchar,
    p_correo            varchar,
    p_rol_id            integer,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_u     seg.usuario;
    v_antes jsonb;
    v_rol   seg.rol;
    v_era_admin boolean;
BEGIN
    PERFORM seg.fn_administradores_bloquear();

    SELECT * INTO v_u FROM seg.usuario WHERE usuario_id = p_usuario_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51003', 'El usuario no existe.', 'NO_ENCONTRADO');
    END IF;
    v_antes := seg.fn_usuario_json(p_usuario_id);

    IF p_rol_id <> v_u.rol_id THEN
        v_rol := seg.fn_rol_verificar_asignable(p_rol_id);
        SELECT r.es_sistema INTO v_era_admin FROM seg.rol r WHERE r.rol_id = v_u.rol_id;
        IF v_era_admin AND NOT v_rol.es_sistema AND v_u.activo
           AND NOT seg.fn_hay_otro_administrador(p_usuario_id) THEN
            PERFORM cfg.fn_error('51005',
                'No se puede quitar el rol de administrador al último administrador activo.');
        END IF;
    END IF;

    UPDATE seg.usuario
       SET nombre_completo         = btrim(p_nombre_completo),
           correo                  = nullif(btrim(p_correo), ''),
           rol_id                  = p_rol_id,
           version_sesion          = version_sesion + CASE WHEN p_rol_id <> v_u.rol_id THEN 1 ELSE 0 END,
           fecha_modificacion      = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE usuario_id = p_usuario_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'SEG-02', 'EDITAR', 'seg.usuario', p_usuario_id,
        jsonb_build_object('antes', v_antes, 'despues', seg.fn_usuario_json(p_usuario_id)), p_direccion_ip);
END
$$;

-- ---------------------------------------------------------------------------
-- Activar o desactivar (SEG-02 · EDITAR)
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_usuario_cambiar_estado(
    p_usuario_id        integer,
    p_activo            boolean,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_u     seg.usuario;
    v_rol   seg.rol;
    v_antes jsonb;
BEGIN
    IF NOT p_activo AND p_usuario_id = p_usuario_accion_id THEN
        PERFORM cfg.fn_error('51004', 'No puede desactivar su propio usuario.');
    END IF;

    PERFORM seg.fn_administradores_bloquear();

    SELECT * INTO v_u FROM seg.usuario WHERE usuario_id = p_usuario_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51003', 'El usuario no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_u.activo = p_activo THEN
        RETURN; -- sin cambios
    END IF;

    SELECT * INTO v_rol FROM seg.rol WHERE rol_id = v_u.rol_id FOR SHARE;
    IF p_activo AND NOT v_rol.activo THEN
        PERFORM cfg.fn_error('51008',
            'El rol "' || v_rol.nombre || '" está inactivo: active el rol o asigne otro antes de activar el usuario.');
    END IF;
    IF NOT p_activo AND v_rol.es_sistema AND v_rol.activo AND NOT seg.fn_hay_otro_administrador(p_usuario_id) THEN
        PERFORM cfg.fn_error('51005', 'No se puede desactivar al último administrador activo.');
    END IF;

    v_antes := seg.fn_usuario_json(p_usuario_id);
    UPDATE seg.usuario
       SET activo                  = p_activo,
           fecha_modificacion      = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE usuario_id = p_usuario_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'SEG-02',
        CASE WHEN p_activo THEN 'ACTIVAR' ELSE 'DESACTIVAR' END, 'seg.usuario', p_usuario_id,
        jsonb_build_object('antes', v_antes, 'despues', seg.fn_usuario_json(p_usuario_id)), p_direccion_ip);
END
$$;

-- ---------------------------------------------------------------------------
-- Resetear contraseña (SEG-02 · EDITAR): temporal, cambio obligatorio,
-- cierra sus sesiones y quita un bloqueo por intentos.
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_usuario_resetear_contrasena(
    p_usuario_id        integer,
    p_contrasena_hash   varchar,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    UPDATE seg.usuario
       SET contrasena_hash         = p_contrasena_hash,
           debe_cambiar_contrasena = true,
           version_sesion          = version_sesion + 1,
           intentos_fallidos       = 0,
           bloqueado_hasta         = NULL,
           fecha_modificacion      = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE usuario_id = p_usuario_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51003', 'El usuario no existe.', 'NO_ENCONTRADO');
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'SEG-02', 'RESETEAR_CONTRASENA', 'seg.usuario',
        p_usuario_id, jsonb_build_object('nombreUsuario',
            (SELECT nombre_usuario FROM seg.usuario WHERE usuario_id = p_usuario_id)), p_direccion_ip);
END
$$;

-- ---------------------------------------------------------------------------
-- Cambiar la propia contraseña (SEG-05): devuelve la nueva versión de sesión
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_usuario_cambiar_contrasena(
    p_usuario_id      integer,
    p_contrasena_hash varchar,
    p_direccion_ip    varchar
)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_version integer;
BEGIN
    UPDATE seg.usuario
       SET contrasena_hash         = p_contrasena_hash,
           debe_cambiar_contrasena = false,
           version_sesion          = version_sesion + 1,
           fecha_modificacion      = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_id
     WHERE usuario_id = p_usuario_id
    RETURNING version_sesion INTO v_version;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51003', 'El usuario no existe.', 'NO_ENCONTRADO');
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_id, 'SEG-05', 'CAMBIAR_CONTRASENA', 'seg.usuario',
        p_usuario_id, NULL, p_direccion_ip);
    RETURN v_version;
END
$$;
