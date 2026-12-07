-- V003: datos mínimos del consultorio para la pantalla de login (SEG-01):
-- nombre, logo de login y colores empresariales (especificación §4.2, CFG-01).
-- El resto de campos (logo de factura, dirección, teléfonos, RTN, leyendas)
-- y la pantalla CFG-01 llegan en la Fase 3.

CREATE TABLE cfg.consultorio (
    consultorio_id          integer      GENERATED ALWAYS AS IDENTITY,
    nombre                  varchar(150) NOT NULL,
    logo_login              bytea,
    logo_login_tipo_mime    varchar(20),
    color_primario          char(7)      NOT NULL DEFAULT '#1F5F8B',
    color_secundario        char(7)      NOT NULL DEFAULT '#2A9D8F',
    fecha_creacion          timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_consultorio PRIMARY KEY (consultorio_id),
    CONSTRAINT fk_consultorio_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_consultorio_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_consultorio_nombre CHECK (btrim(nombre) <> ''),
    CONSTRAINT ck_consultorio_color_primario CHECK (color_primario ~ '^#[0-9A-F]{6}$'),
    CONSTRAINT ck_consultorio_color_secundario CHECK (color_secundario ~ '^#[0-9A-F]{6}$'),
    CONSTRAINT ck_consultorio_logo_login CHECK (
        (logo_login IS NULL AND logo_login_tipo_mime IS NULL)
        OR (logo_login IS NOT NULL
            AND logo_login_tipo_mime IN ('image/png', 'image/jpeg')
            AND octet_length(logo_login) <= 524288))
);

-- Una sola fila: los datos del consultorio.
CREATE UNIQUE INDEX uq_consultorio_unico ON cfg.consultorio ((true));

COMMENT ON TABLE cfg.consultorio IS 'Datos del consultorio (CFG-01). Una sola fila.';
COMMENT ON COLUMN cfg.consultorio.color_primario IS
    'Menú y botones principales. #RRGGBB en mayúsculas. Predeterminado #1F5F8B.';
COMMENT ON COLUMN cfg.consultorio.color_secundario IS
    'Encabezados y acentos. #RRGGBB en mayúsculas. Predeterminado #2A9D8F.';

-- Fila inicial: el nombre real se configura en CFG-01 (Fase 3).
INSERT INTO cfg.consultorio (nombre) VALUES ('Consultorio médico');

-- ---------------------------------------------------------------------------
-- cfg.fn_consultorio_obtener_publico: lo que ve la pantalla de login, sin token
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_consultorio_obtener_publico()
RETURNS TABLE (
    nombre               varchar,
    logo_login           bytea,
    logo_login_tipo_mime varchar,
    color_primario       char(7),
    color_secundario     char(7)
)
LANGUAGE sql
STABLE
AS $$
    SELECT c.nombre, c.logo_login, c.logo_login_tipo_mime, c.color_primario, c.color_secundario
    FROM cfg.consultorio c
$$;
