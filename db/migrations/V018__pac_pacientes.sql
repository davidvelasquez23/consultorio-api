-- V018: PAC-01 Pacientes (especificación §4.4; decisiones F4A-1 a F4A-5).
--   - Identificación opcional (IDENTIDAD: 13 dígitos sin guiones; PASAPORTE: letras y números en
--     mayúsculas, hasta 20), única por tipo cuando se llena.
--   - Posible duplicado (mismos nombres, apellidos y fecha de nacimiento, sin mayúsculas ni
--     tildes): 409 de confirmación; con p_confirmar_duplicado = true se guarda igual.
--   - RTN opcional, 14 dígitos, no único. Los pacientes no se desactivan.
--   - Búsqueda rápida sin tildes por nombre (cada palabra), identificación o teléfono.
-- Errores 513xx.

CREATE TABLE pac.paciente (
    paciente_id                  integer      GENERATED ALWAYS AS IDENTITY,
    tipo_identificacion          varchar(10),
    numero_identificacion        varchar(20),
    nombres                      varchar(100) NOT NULL,
    apellidos                    varchar(100) NOT NULL,
    fecha_nacimiento             date         NOT NULL,
    sexo                         char(1)      NOT NULL,
    tipo_sangre                  varchar(3),
    telefono                     varchar(50),
    correo                       varchar(150),
    direccion                    varchar(300),
    contacto_emergencia_nombre   varchar(150),
    contacto_emergencia_telefono varchar(50),
    rtn                          char(14),
    fecha_creacion               timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id          integer,
    fecha_modificacion           timestamp(0),
    usuario_modificacion_id      integer,
    CONSTRAINT pk_paciente PRIMARY KEY (paciente_id),
    CONSTRAINT uq_paciente_identificacion UNIQUE (tipo_identificacion, numero_identificacion),
    CONSTRAINT fk_paciente_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_paciente_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_paciente_identificacion CHECK (
        (tipo_identificacion IS NULL AND numero_identificacion IS NULL)
        OR (tipo_identificacion = 'IDENTIDAD' AND numero_identificacion ~ '^[0-9]{13}$')
        OR (tipo_identificacion = 'PASAPORTE' AND numero_identificacion ~ '^[A-Z0-9]{1,20}$')),
    CONSTRAINT ck_paciente_nombres CHECK (btrim(nombres) <> ''),
    CONSTRAINT ck_paciente_apellidos CHECK (btrim(apellidos) <> ''),
    CONSTRAINT ck_paciente_fecha_nacimiento CHECK (fecha_nacimiento >= DATE '1900-01-01'),
    CONSTRAINT ck_paciente_sexo CHECK (sexo IN ('F', 'M')),
    CONSTRAINT ck_paciente_tipo_sangre CHECK (tipo_sangre IN ('A+', 'A-', 'B+', 'B-', 'AB+', 'AB-', 'O+', 'O-')),
    CONSTRAINT ck_paciente_correo CHECK (correo ~ '^[^@\s]+@[^@\s]+\.[^@\s]+$'),
    CONSTRAINT ck_paciente_rtn CHECK (rtn ~ '^[0-9]{14}$')
);

-- Búsqueda por nombre (LIKE con pg_trgm) y aviso de posible duplicado.
CREATE INDEX ix_paciente_nombre_completo ON pac.paciente
    USING gin (cfg.fn_texto_clave(nombres || ' ' || apellidos) gin_trgm_ops);
CREATE INDEX ix_paciente_duplicado ON pac.paciente
    (cfg.fn_texto_clave(nombres), cfg.fn_texto_clave(apellidos), fecha_nacimiento);

COMMENT ON TABLE pac.paciente IS
    'Pacientes (PAC-01). Identificación opcional, única por tipo; RTN opcional no único; no se desactivan.';

-- Identificación normalizada: sin espacios ni guiones; pasaporte en mayúsculas. 51302 si no cumple.
-- Devuelve NULL si no hay identificación (tipo y número vacíos).
CREATE FUNCTION pac.fn_identificacion_normalizar(p_tipo varchar, p_numero varchar)
RETURNS varchar
LANGUAGE plpgsql
IMMUTABLE
AS $$
DECLARE
    v_tipo   varchar := nullif(upper(btrim(p_tipo)), '');
    v_numero varchar := nullif(upper(regexp_replace(coalesce(p_numero, ''), '[\s-]', '', 'g')), '');
BEGIN
    IF v_tipo IS NULL AND v_numero IS NULL THEN
        RETURN NULL;
    END IF;
    IF v_tipo IS NULL THEN
        PERFORM cfg.fn_error('51302', 'Elija el tipo de identificación (identidad o pasaporte).');
    END IF;
    IF v_tipo NOT IN ('IDENTIDAD', 'PASAPORTE') THEN
        PERFORM cfg.fn_error('51302', 'El tipo de identificación debe ser identidad o pasaporte.');
    END IF;
    IF v_numero IS NULL THEN
        PERFORM cfg.fn_error('51302', 'Escriba el número de identificación o deje el tipo vacío.');
    END IF;
    IF v_tipo = 'IDENTIDAD' AND v_numero !~ '^[0-9]{13}$' THEN
        PERFORM cfg.fn_error('51302', 'La identidad debe tener 13 dígitos (por ejemplo, 0801-1990-12345).');
    END IF;
    IF v_tipo = 'PASAPORTE' AND v_numero !~ '^[A-Z0-9]{1,20}$' THEN
        PERFORM cfg.fn_error('51302', 'El pasaporte solo lleva letras y números, hasta 20.');
    END IF;
    RETURN v_numero;
END
$$;

-- Identificación para mostrar: identidad 0801-1990-12345; pasaporte tal cual.
CREATE FUNCTION pac.fn_identificacion_mostrar(p_tipo varchar, p_numero varchar)
RETURNS varchar
LANGUAGE sql
IMMUTABLE
AS $$
    SELECT CASE
        WHEN p_numero IS NULL THEN NULL
        WHEN p_tipo = 'IDENTIDAD' THEN substr(p_numero, 1, 4) || '-' || substr(p_numero, 5, 4) || '-' || substr(p_numero, 9)
        ELSE p_numero
    END
$$;

CREATE FUNCTION pac.fn_paciente_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
        'tipoIdentificacion', p.tipo_identificacion, 'numeroIdentificacion', p.numero_identificacion,
        'nombres', p.nombres, 'apellidos', p.apellidos, 'fechaNacimiento', p.fecha_nacimiento, 'sexo', p.sexo,
        'tipoSangre', p.tipo_sangre, 'telefono', p.telefono, 'correo', p.correo, 'direccion', p.direccion,
        'contactoEmergenciaNombre', p.contacto_emergencia_nombre,
        'contactoEmergenciaTelefono', p.contacto_emergencia_telefono, 'rtn', p.rtn)
    FROM pac.paciente p
    WHERE p.paciente_id = p_id
$$;

-- Búsqueda rápida: cada palabra en el nombre completo (sin mayúsculas ni tildes), o la
-- identificación (con o sin guiones, desde el inicio), o el teléfono (4 dígitos o más).
CREATE FUNCTION pac.fn_paciente_listar(p_texto varchar, p_limite integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    paciente_id                  integer,
    tipo_identificacion          varchar,
    numero_identificacion        varchar,
    identificacion               varchar,
    nombres                      varchar,
    apellidos                    varchar,
    fecha_nacimiento             date,
    sexo                         char(1),
    tipo_sangre                  varchar,
    telefono                     varchar,
    correo                       varchar,
    direccion                    varchar,
    contacto_emergencia_nombre   varchar,
    contacto_emergencia_telefono varchar,
    rtn                          char(14),
    total_filas                  bigint
)
LANGUAGE plpgsql
STABLE
AS $$
DECLARE
    v_clave    text := cfg.fn_texto_clave(coalesce(p_texto, ''));
    v_patrones text[];
    v_ident    text := upper(regexp_replace(coalesce(p_texto, ''), '[\s-]', '', 'g'));
    v_digitos  text := regexp_replace(coalesce(p_texto, ''), '[^0-9]', '', 'g');
BEGIN
    v_patrones := ARRAY(SELECT '%' || w || '%' FROM unnest(string_to_array(v_clave, ' ')) w WHERE w <> '');
    RETURN QUERY
    SELECT p.paciente_id, p.tipo_identificacion, p.numero_identificacion,
           pac.fn_identificacion_mostrar(p.tipo_identificacion, p.numero_identificacion),
           p.nombres, p.apellidos, p.fecha_nacimiento, p.sexo, p.tipo_sangre, p.telefono, p.correo, p.direccion,
           p.contacto_emergencia_nombre, p.contacto_emergencia_telefono, p.rtn, count(*) OVER ()
    FROM pac.paciente p
    WHERE (p_id IS NULL OR p.paciente_id = p_id)
      AND (cardinality(v_patrones) = 0
           OR cfg.fn_texto_clave(p.nombres || ' ' || p.apellidos) LIKE ALL (v_patrones)
           OR (v_ident <> '' AND p.numero_identificacion LIKE v_ident || '%')
           OR (length(v_digitos) >= 4 AND v_digitos = regexp_replace(v_clave, '[\s-]', '', 'g')
               AND strpos(regexp_replace(coalesce(p.telefono, ''), '[^0-9]', '', 'g'), v_digitos) > 0))
    ORDER BY cfg.fn_texto_clave(p.apellidos), cfg.fn_texto_clave(p.nombres), p.paciente_id
    LIMIT p_limite;
END
$$;

-- Valida los datos y devuelve la identificación normalizada. Con p_confirmar_duplicado = false,
-- un posible duplicado lanza 51304 (CONFIRMAR:DUPLICADO → 409) con los pacientes parecidos.
CREATE FUNCTION pac.fn_paciente_validar(
    p_id integer, p_tipo_identificacion varchar, p_numero_identificacion varchar,
    p_nombres varchar, p_apellidos varchar, p_fecha_nacimiento date, p_sexo varchar, p_tipo_sangre varchar,
    p_correo varchar, p_rtn varchar, p_confirmar_duplicado boolean)
RETURNS varchar
LANGUAGE plpgsql
AS $$
DECLARE
    v_numero    varchar := pac.fn_identificacion_normalizar(p_tipo_identificacion, p_numero_identificacion);
    v_tipo      varchar := nullif(upper(btrim(p_tipo_identificacion)), '');
    v_correo    varchar := nullif(btrim(p_correo), '');
    v_rtn       varchar := nullif(btrim(p_rtn), '');
    v_parecidos text;
BEGIN
    IF nullif(btrim(p_nombres), '') IS NULL OR nullif(btrim(p_apellidos), '') IS NULL THEN
        PERFORM cfg.fn_error('51303', 'Los nombres y los apellidos son obligatorios.');
    END IF;
    IF p_fecha_nacimiento IS NULL THEN
        PERFORM cfg.fn_error('51305', 'La fecha de nacimiento es obligatoria.');
    END IF;
    IF p_fecha_nacimiento > cfg.fn_ahora()::date THEN
        PERFORM cfg.fn_error('51305', 'La fecha de nacimiento no puede ser futura.');
    END IF;
    IF p_fecha_nacimiento < DATE '1900-01-01' THEN
        PERFORM cfg.fn_error('51305', 'La fecha de nacimiento debe ser del año 1900 en adelante.');
    END IF;
    IF p_sexo IS NULL OR upper(btrim(p_sexo)) NOT IN ('F', 'M') THEN
        PERFORM cfg.fn_error('51307', 'El sexo debe ser F o M.');
    END IF;
    IF nullif(btrim(p_tipo_sangre), '') IS NOT NULL
       AND upper(btrim(p_tipo_sangre)) NOT IN ('A+', 'A-', 'B+', 'B-', 'AB+', 'AB-', 'O+', 'O-') THEN
        PERFORM cfg.fn_error('51307', 'El tipo de sangre debe ser A+, A-, B+, B-, AB+, AB-, O+ u O-.');
    END IF;
    IF v_correo IS NOT NULL AND v_correo !~ '^[^@\s]+@[^@\s]+\.[^@\s]+$' THEN
        PERFORM cfg.fn_error('51307', 'El correo no tiene un formato válido.');
    END IF;
    IF v_rtn IS NOT NULL AND v_rtn !~ '^[0-9]{14}$' THEN
        PERFORM cfg.fn_error('51306', 'El RTN debe tener 14 dígitos, sin guiones.');
    END IF;

    IF v_numero IS NOT NULL AND EXISTS (
        SELECT 1 FROM pac.paciente p
        WHERE p.tipo_identificacion = v_tipo AND p.numero_identificacion = v_numero
          AND p.paciente_id IS DISTINCT FROM p_id) THEN
        PERFORM cfg.fn_error('51308', 'Ya existe un paciente con la '
            || CASE v_tipo WHEN 'IDENTIDAD' THEN 'identidad ' ELSE 'pasaporte ' END
            || pac.fn_identificacion_mostrar(v_tipo, v_numero) || '.');
    END IF;

    IF NOT coalesce(p_confirmar_duplicado, false) THEN
        SELECT string_agg(p.nombres || ' ' || p.apellidos || ' (n.º ' || p.paciente_id
                          || coalesce(', ' || pac.fn_identificacion_mostrar(p.tipo_identificacion, p.numero_identificacion), '')
                          || ')', '; ' ORDER BY p.paciente_id)
          INTO v_parecidos
          FROM pac.paciente p
         WHERE cfg.fn_texto_clave(p.nombres) = cfg.fn_texto_clave(p_nombres)
           AND cfg.fn_texto_clave(p.apellidos) = cfg.fn_texto_clave(p_apellidos)
           AND p.fecha_nacimiento = p_fecha_nacimiento
           AND p.paciente_id IS DISTINCT FROM p_id;
        IF v_parecidos IS NOT NULL THEN
            PERFORM cfg.fn_error('51304', 'Ya existe un paciente con los mismos nombres, apellidos y fecha de nacimiento: '
                || v_parecidos || '. ¿Guardar de todos modos?', 'CONFIRMAR:DUPLICADO');
        END IF;
    END IF;

    RETURN v_numero;
END
$$;

CREATE FUNCTION pac.fn_paciente_crear(
    p_tipo_identificacion varchar, p_numero_identificacion varchar, p_nombres varchar, p_apellidos varchar,
    p_fecha_nacimiento date, p_sexo varchar, p_tipo_sangre varchar, p_telefono varchar, p_correo varchar,
    p_direccion varchar, p_contacto_emergencia_nombre varchar, p_contacto_emergencia_telefono varchar, p_rtn varchar,
    p_confirmar_duplicado boolean, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_numero varchar;
    v_id     integer;
BEGIN
    v_numero := pac.fn_paciente_validar(NULL, p_tipo_identificacion, p_numero_identificacion, p_nombres, p_apellidos,
        p_fecha_nacimiento, p_sexo, p_tipo_sangre, p_correo, p_rtn, p_confirmar_duplicado);

    INSERT INTO pac.paciente (tipo_identificacion, numero_identificacion, nombres, apellidos, fecha_nacimiento, sexo,
                              tipo_sangre, telefono, correo, direccion, contacto_emergencia_nombre,
                              contacto_emergencia_telefono, rtn, usuario_creacion_id)
    VALUES (CASE WHEN v_numero IS NULL THEN NULL ELSE upper(btrim(p_tipo_identificacion)) END, v_numero,
            regexp_replace(btrim(p_nombres), '\s+', ' ', 'g'), regexp_replace(btrim(p_apellidos), '\s+', ' ', 'g'),
            p_fecha_nacimiento, upper(btrim(p_sexo)), nullif(upper(btrim(p_tipo_sangre)), ''),
            nullif(btrim(p_telefono), ''), nullif(lower(btrim(p_correo)), ''), nullif(btrim(p_direccion), ''),
            nullif(btrim(p_contacto_emergencia_nombre), ''), nullif(btrim(p_contacto_emergencia_telefono), ''),
            nullif(btrim(p_rtn), ''), p_usuario_accion_id)
    RETURNING paciente_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'PAC-01', 'CREAR', 'pac.paciente', v_id,
        jsonb_build_object('antes', NULL, 'despues', pac.fn_paciente_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

CREATE FUNCTION pac.fn_paciente_editar(
    p_id integer, p_tipo_identificacion varchar, p_numero_identificacion varchar, p_nombres varchar, p_apellidos varchar,
    p_fecha_nacimiento date, p_sexo varchar, p_tipo_sangre varchar, p_telefono varchar, p_correo varchar,
    p_direccion varchar, p_contacto_emergencia_nombre varchar, p_contacto_emergencia_telefono varchar, p_rtn varchar,
    p_confirmar_duplicado boolean, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_numero varchar;
    v_antes  jsonb;
BEGIN
    PERFORM 1 FROM pac.paciente WHERE paciente_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51301', 'El paciente no existe.', 'NO_ENCONTRADO');
    END IF;
    v_numero := pac.fn_paciente_validar(p_id, p_tipo_identificacion, p_numero_identificacion, p_nombres, p_apellidos,
        p_fecha_nacimiento, p_sexo, p_tipo_sangre, p_correo, p_rtn, p_confirmar_duplicado);

    v_antes := pac.fn_paciente_json(p_id);
    UPDATE pac.paciente
       SET tipo_identificacion          = CASE WHEN v_numero IS NULL THEN NULL ELSE upper(btrim(p_tipo_identificacion)) END,
           numero_identificacion        = v_numero,
           nombres                      = regexp_replace(btrim(p_nombres), '\s+', ' ', 'g'),
           apellidos                    = regexp_replace(btrim(p_apellidos), '\s+', ' ', 'g'),
           fecha_nacimiento             = p_fecha_nacimiento,
           sexo                         = upper(btrim(p_sexo)),
           tipo_sangre                  = nullif(upper(btrim(p_tipo_sangre)), ''),
           telefono                     = nullif(btrim(p_telefono), ''),
           correo                       = nullif(lower(btrim(p_correo)), ''),
           direccion                    = nullif(btrim(p_direccion), ''),
           contacto_emergencia_nombre   = nullif(btrim(p_contacto_emergencia_nombre), ''),
           contacto_emergencia_telefono = nullif(btrim(p_contacto_emergencia_telefono), ''),
           rtn                          = nullif(btrim(p_rtn), ''),
           fecha_modificacion           = cfg.fn_ahora(),
           usuario_modificacion_id      = p_usuario_accion_id
     WHERE paciente_id = p_id;

    IF v_antes <> pac.fn_paciente_json(p_id) THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'PAC-01', 'EDITAR', 'pac.paciente', p_id,
            jsonb_build_object('antes', v_antes, 'despues', pac.fn_paciente_json(p_id)), p_direccion_ip);
    END IF;
END
$$;
