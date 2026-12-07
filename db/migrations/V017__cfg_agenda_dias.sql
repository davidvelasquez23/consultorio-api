-- V017: parámetro AGENDA_DIAS (F4A-9): días en que se atiende; valor inicial lunes a sábado.
--   Es un parámetro OPCION de selección múltiple (columna nueva "multiple"): el valor es la
--   lista de códigos separados por coma, en el orden de las opciones (LU,MA,MI,JU,VI,SA,DO).
--   No se toca ck_parametro_tipo: un OPCION múltiple cumple la definición de OPCION.
-- Errores 511xx (51121, ya existente).

ALTER TABLE cfg.parametro ADD COLUMN multiple boolean NOT NULL DEFAULT false;
ALTER TABLE cfg.parametro ADD CONSTRAINT ck_parametro_multiple CHECK (NOT multiple OR tipo = 'OPCION');

COMMENT ON COLUMN cfg.parametro.multiple IS
    'Solo OPCION: el valor es una lista de opciones separadas por coma (al menos una), en el orden de "opciones".';

INSERT INTO cfg.parametro (codigo, grupo, nombre, descripcion, tipo, opciones, minimo, maximo, valor, orden, multiple) VALUES
    ('AGENDA_DIAS', 'Agenda', 'Días de atención',
     'Días en que se pueden agendar citas. La agenda no permite citas en los demás.',
     'OPCION', ARRAY['LU', 'MA', 'MI', 'JU', 'VI', 'SA', 'DO'], NULL, NULL, 'LU,MA,MI,JU,VI,SA', 65, true);

-- Igual que en V011, más el OPCION múltiple.
CREATE OR REPLACE FUNCTION cfg.fn_parametro_normalizar(p_parametro cfg.parametro, p_valor varchar)
RETURNS varchar
LANGUAGE plpgsql
IMMUTABLE
AS $$
DECLARE
    v_valor  varchar := upper(btrim(p_valor));
    v_numero integer;
    v_lista  varchar[];
BEGIN
    IF p_parametro.tipo = 'OPCION' AND p_parametro.multiple THEN
        v_lista := ARRAY(SELECT DISTINCT btrim(x) FROM unnest(string_to_array(coalesce(v_valor, ''), ',')) x
                         WHERE btrim(x) <> '');
        IF cardinality(v_lista) = 0 THEN
            PERFORM cfg.fn_error('51121', p_parametro.nombre || ': elija al menos uno.');
        END IF;
        IF NOT v_lista <@ p_parametro.opciones THEN
            PERFORM cfg.fn_error('51121', p_parametro.nombre || ': solo se admiten '
                || array_to_string(p_parametro.opciones, ', ') || '.');
        END IF;
        -- En el orden de las opciones
        RETURN array_to_string(ARRAY(SELECT o FROM unnest(p_parametro.opciones) WITH ORDINALITY AS t(o, i)
                                     WHERE o = ANY (v_lista) ORDER BY i), ',');
    ELSIF p_parametro.tipo = 'OPCION' THEN
        IF v_valor IS NULL OR NOT v_valor = ANY (p_parametro.opciones) THEN
            PERFORM cfg.fn_error('51121', p_parametro.nombre || ': elija ' || array_to_string(p_parametro.opciones, ' o ') || '.');
        END IF;
        RETURN v_valor;
    ELSIF p_parametro.tipo = 'ENTERO' THEN
        IF v_valor IS NULL OR v_valor !~ '^[0-9]{1,9}$' THEN
            PERFORM cfg.fn_error('51121', p_parametro.nombre || ': debe ser un número entero.');
        END IF;
        v_numero := v_valor::integer;
        IF v_numero NOT BETWEEN p_parametro.minimo AND p_parametro.maximo THEN
            PERFORM cfg.fn_error('51121', p_parametro.nombre || ': debe estar entre ' || p_parametro.minimo
                || ' y ' || p_parametro.maximo || '.');
        END IF;
        RETURN v_numero::text;
    ELSE
        IF v_valor IS NULL OR v_valor !~ '^([01][0-9]|2[0-3]):[0-5][0-9]$' THEN
            PERFORM cfg.fn_error('51121', p_parametro.nombre || ': debe ser una hora HH:MM de 00:00 a 23:59.');
        END IF;
        RETURN v_valor;
    END IF;
END
$$;

-- Código del día (LU … DO) de una fecha.
CREATE FUNCTION cfg.fn_dia_codigo(p_fecha date)
RETURNS varchar
LANGUAGE sql
IMMUTABLE
AS $$
    SELECT (ARRAY['LU', 'MA', 'MI', 'JU', 'VI', 'SA', 'DO'])[extract(isodow FROM p_fecha)::integer]
$$;

-- Nombre del día en español (lunes … domingo).
CREATE FUNCTION cfg.fn_dia_nombre(p_fecha date)
RETURNS varchar
LANGUAGE sql
IMMUTABLE
AS $$
    SELECT (ARRAY['lunes', 'martes', 'miércoles', 'jueves', 'viernes', 'sábado', 'domingo'])[extract(isodow FROM p_fecha)::integer]
$$;

-- ¿Se atiende ese día? (AGENDA_DIAS)
CREATE FUNCTION cfg.fn_agenda_atiende(p_fecha date)
RETURNS boolean
LANGUAGE sql
STABLE
AS $$
    SELECT cfg.fn_dia_codigo(p_fecha) = ANY (string_to_array(cfg.fn_parametro_valor('AGENDA_DIAS'), ','))
$$;
