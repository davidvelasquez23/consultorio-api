-- V009: CFG-01 Datos del consultorio (especificación §4.2).
--   - Campos que faltaban: logo de factura, dirección, teléfonos (F3-6), correo, RTN (F3-5)
--     y leyendas de factura y recibo (F3-7).
--   - Logos PNG o JPEG de hasta 512 KB. La API valida el tipo real por la firma de los bytes;
--     la base vuelve a validar tipo declarado y tamaño.
--   - Colores empresariales en #RRGGBB (mayúsculas); "restaurar" vuelve a #1F5F8B / #2A9D8F.
--   - Todo cambio queda en la bitácora (CFG-01 · EDITAR) con antes y después, sin los bytes
--     de las imágenes.
-- Errores 511xx (esquema cfg).

ALTER TABLE cfg.consultorio
    ADD COLUMN logo_factura           bytea,
    ADD COLUMN logo_factura_tipo_mime varchar(20),
    ADD COLUMN direccion              varchar(300),
    ADD COLUMN telefonos              varchar(100),
    ADD COLUMN correo                 varchar(150),
    ADD COLUMN rtn                    char(14),
    ADD COLUMN leyenda_factura        varchar(500),
    ADD COLUMN leyenda_recibo         varchar(500),
    ADD CONSTRAINT ck_consultorio_logo_factura CHECK (
        (logo_factura IS NULL AND logo_factura_tipo_mime IS NULL)
        OR (logo_factura IS NOT NULL
            AND logo_factura_tipo_mime IN ('image/png', 'image/jpeg')
            AND octet_length(logo_factura) <= 524288)),
    ADD CONSTRAINT ck_consultorio_rtn CHECK (rtn ~ '^[0-9]{14}$');

COMMENT ON COLUMN cfg.consultorio.rtn IS 'RTN del consultorio: 14 dígitos sin guiones (opcional).';
COMMENT ON COLUMN cfg.consultorio.leyenda_factura IS
    'Texto libre para la factura SAR. El texto del pie está pendiente con el contador (§9.3).';

-- ---------------------------------------------------------------------------
-- Colores predeterminados: un solo lugar
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_colores_predeterminados()
RETURNS TABLE (color_primario char(7), color_secundario char(7))
LANGUAGE sql
IMMUTABLE
AS $$
    SELECT '#1F5F8B'::char(7), '#2A9D8F'::char(7)
$$;

-- ---------------------------------------------------------------------------
-- Foto para la bitácora (sin los bytes de los logos)
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_consultorio_json()
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
        'nombre', c.nombre,
        'direccion', c.direccion,
        'telefonos', c.telefonos,
        'correo', c.correo,
        'rtn', c.rtn,
        'leyendaFactura', c.leyenda_factura,
        'leyendaRecibo', c.leyenda_recibo,
        'colorPrimario', c.color_primario,
        'colorSecundario', c.color_secundario,
        'logoLogin', CASE WHEN c.logo_login IS NULL THEN NULL
                          ELSE jsonb_build_object('tipo', c.logo_login_tipo_mime, 'bytes', octet_length(c.logo_login)) END,
        'logoFactura', CASE WHEN c.logo_factura IS NULL THEN NULL
                            ELSE jsonb_build_object('tipo', c.logo_factura_tipo_mime, 'bytes', octet_length(c.logo_factura)) END)
    FROM cfg.consultorio c
$$;

-- ---------------------------------------------------------------------------
-- Consulta (CFG-01 · VER)
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_consultorio_obtener()
RETURNS TABLE (
    nombre                 varchar,
    direccion              varchar,
    telefonos              varchar,
    correo                 varchar,
    rtn                    char(14),
    leyenda_factura        varchar,
    leyenda_recibo         varchar,
    color_primario         char(7),
    color_secundario       char(7),
    logo_login             bytea,
    logo_login_tipo_mime   varchar,
    logo_factura           bytea,
    logo_factura_tipo_mime varchar,
    fecha_modificacion     timestamp(0)
)
LANGUAGE sql
STABLE
AS $$
    SELECT c.nombre, c.direccion, c.telefonos, c.correo, c.rtn, c.leyenda_factura, c.leyenda_recibo,
           c.color_primario, c.color_secundario, c.logo_login, c.logo_login_tipo_mime,
           c.logo_factura, c.logo_factura_tipo_mime, c.fecha_modificacion
    FROM cfg.consultorio c
$$;

-- Bloquea la única fila (FOR UPDATE) y devuelve la foto anterior.
CREATE FUNCTION cfg.fn_consultorio_bloquear()
RETURNS jsonb
LANGUAGE plpgsql
AS $$
BEGIN
    PERFORM 1 FROM cfg.consultorio FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'cfg.consultorio no tiene su fila.';
    END IF;
    RETURN cfg.fn_consultorio_json();
END
$$;

-- ---------------------------------------------------------------------------
-- Datos generales (CFG-01 · EDITAR)
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_consultorio_editar(
    p_nombre            varchar,
    p_direccion         varchar,
    p_telefonos         varchar,
    p_correo            varchar,
    p_rtn               varchar,
    p_leyenda_factura   varchar,
    p_leyenda_recibo    varchar,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_antes jsonb;
    v_rtn   varchar := nullif(btrim(p_rtn), '');
BEGIN
    IF nullif(btrim(p_nombre), '') IS NULL THEN
        PERFORM cfg.fn_error('51101', 'El nombre del consultorio es obligatorio.');
    END IF;
    IF v_rtn IS NOT NULL AND v_rtn !~ '^[0-9]{14}$' THEN
        PERFORM cfg.fn_error('51102', 'El RTN debe tener 14 dígitos, sin guiones.');
    END IF;

    v_antes := cfg.fn_consultorio_bloquear();

    UPDATE cfg.consultorio
       SET nombre                  = btrim(p_nombre),
           direccion               = nullif(btrim(p_direccion), ''),
           telefonos               = nullif(btrim(p_telefonos), ''),
           correo                  = nullif(btrim(p_correo), ''),
           rtn                     = v_rtn,
           leyenda_factura         = nullif(btrim(p_leyenda_factura), ''),
           leyenda_recibo          = nullif(btrim(p_leyenda_recibo), ''),
           fecha_modificacion      = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE consultorio_id = (SELECT consultorio_id FROM cfg.consultorio);

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CFG-01', 'EDITAR', 'cfg.consultorio', NULL,
        jsonb_build_object('antes', v_antes, 'despues', cfg.fn_consultorio_json()), p_direccion_ip);
END
$$;

-- ---------------------------------------------------------------------------
-- Logos (CFG-01 · EDITAR). p_tipo: LOGIN | FACTURA. p_logo NULL quita el logo.
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_consultorio_logo_guardar(
    p_tipo              varchar,
    p_logo              bytea,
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
    IF p_tipo NOT IN ('LOGIN', 'FACTURA') THEN
        PERFORM cfg.fn_error('51103', 'El logo debe ser el de login o el de factura.');
    END IF;
    IF p_logo IS NOT NULL AND (p_tipo_mime NOT IN ('image/png', 'image/jpeg') OR p_tipo_mime IS NULL) THEN
        PERFORM cfg.fn_error('51103', 'El logo debe ser una imagen PNG o JPEG.');
    END IF;
    IF p_logo IS NOT NULL AND octet_length(p_logo) > 524288 THEN
        PERFORM cfg.fn_error('51103', 'El logo no puede pesar más de 512 KB.');
    END IF;

    v_antes := cfg.fn_consultorio_bloquear();

    IF p_tipo = 'LOGIN' THEN
        UPDATE cfg.consultorio
           SET logo_login = p_logo,
               logo_login_tipo_mime = CASE WHEN p_logo IS NULL THEN NULL ELSE p_tipo_mime END,
               fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE consultorio_id = (SELECT consultorio_id FROM cfg.consultorio);
    ELSE
        UPDATE cfg.consultorio
           SET logo_factura = p_logo,
               logo_factura_tipo_mime = CASE WHEN p_logo IS NULL THEN NULL ELSE p_tipo_mime END,
               fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE consultorio_id = (SELECT consultorio_id FROM cfg.consultorio);
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CFG-01', 'EDITAR', 'cfg.consultorio', NULL,
        jsonb_build_object('cambio', CASE WHEN p_logo IS NULL THEN 'QUITAR_LOGO_' ELSE 'LOGO_' END || p_tipo,
                           'antes', v_antes, 'despues', cfg.fn_consultorio_json()), p_direccion_ip);
END
$$;

-- ---------------------------------------------------------------------------
-- Colores (CFG-01 · EDITAR). Se guardan en mayúsculas.
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_consultorio_colores_guardar(
    p_color_primario    varchar,
    p_color_secundario  varchar,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_antes      jsonb;
    v_primario   varchar := upper(btrim(p_color_primario));
    v_secundario varchar := upper(btrim(p_color_secundario));
BEGIN
    IF v_primario IS NULL OR v_primario !~ '^#[0-9A-F]{6}$' THEN
        PERFORM cfg.fn_error('51104', 'El color primario debe tener el formato #RRGGBB.');
    END IF;
    IF v_secundario IS NULL OR v_secundario !~ '^#[0-9A-F]{6}$' THEN
        PERFORM cfg.fn_error('51104', 'El color secundario debe tener el formato #RRGGBB.');
    END IF;

    v_antes := cfg.fn_consultorio_bloquear();

    UPDATE cfg.consultorio
       SET color_primario = v_primario,
           color_secundario = v_secundario,
           fecha_modificacion = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE consultorio_id = (SELECT consultorio_id FROM cfg.consultorio);

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CFG-01', 'EDITAR', 'cfg.consultorio', NULL,
        jsonb_build_object('cambio', 'COLORES',
            'antes', jsonb_build_object('colorPrimario', v_antes->'colorPrimario', 'colorSecundario', v_antes->'colorSecundario'),
            'despues', jsonb_build_object('colorPrimario', v_primario, 'colorSecundario', v_secundario)),
        p_direccion_ip);
END
$$;

CREATE FUNCTION cfg.fn_consultorio_colores_restaurar(p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE sql
AS $$
    SELECT cfg.fn_consultorio_colores_guardar(d.color_primario, d.color_secundario, p_usuario_accion_id, p_direccion_ip)
    FROM cfg.fn_colores_predeterminados() d
$$;
