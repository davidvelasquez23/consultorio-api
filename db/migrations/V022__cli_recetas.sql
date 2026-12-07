-- V022: CLI-03 Recetas (especificación §4.5 y §7; decisiones F4B-3).
--   - Siempre de una atención. Número por secuencia (no es documento fiscal: puede tener huecos).
--   - Líneas: medicamento (texto libre o de un artículo: se copian su nombre y presentación),
--     presentación, dosis o indicaciones, duración y cantidad.
--   - No se edita: solo se anula con motivo (un trigger lo garantiza). Nada se borra.
-- Errores 514xx.

CREATE SEQUENCE cli.receta_numero_seq AS bigint START 1;

CREATE TABLE cli.receta (
    receta_id               integer      GENERATED ALWAYS AS IDENTITY,
    numero                  bigint       NOT NULL DEFAULT nextval('cli.receta_numero_seq'),
    atencion_id             integer      NOT NULL,
    fecha                   timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    estado                  varchar(10)  NOT NULL DEFAULT 'VIGENTE',
    motivo_anulacion        varchar(500),
    fecha_anulacion         timestamp(0),
    usuario_anulacion_id    integer,
    usuario_creacion_id     integer,
    CONSTRAINT pk_receta PRIMARY KEY (receta_id),
    CONSTRAINT uq_receta_numero UNIQUE (numero),
    CONSTRAINT fk_receta_atencion_id FOREIGN KEY (atencion_id) REFERENCES cli.atencion (atencion_id),
    CONSTRAINT fk_receta_usuario_anulacion_id FOREIGN KEY (usuario_anulacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_receta_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_receta_estado CHECK (estado IN ('VIGENTE', 'ANULADA')),
    CONSTRAINT ck_receta_anulacion CHECK (
        (estado = 'VIGENTE' AND motivo_anulacion IS NULL AND fecha_anulacion IS NULL)
        OR (estado = 'ANULADA' AND btrim(motivo_anulacion) <> '' AND fecha_anulacion IS NOT NULL))
);

ALTER SEQUENCE cli.receta_numero_seq OWNED BY cli.receta.numero;

CREATE INDEX ix_receta_atencion_id ON cli.receta (atencion_id);

COMMENT ON TABLE cli.receta IS 'Recetas (CLI-03). No se editan: se anulan con motivo. Número por secuencia.';

CREATE TABLE cli.receta_linea (
    receta_linea_id integer      GENERATED ALWAYS AS IDENTITY,
    receta_id       integer      NOT NULL,
    orden           smallint     NOT NULL,
    articulo_id     integer,
    medicamento     varchar(200) NOT NULL,
    presentacion    varchar(100),
    indicaciones    varchar(500) NOT NULL,
    duracion        varchar(100),
    cantidad        integer,
    CONSTRAINT pk_receta_linea PRIMARY KEY (receta_linea_id),
    CONSTRAINT uq_receta_linea_orden UNIQUE (receta_id, orden),
    CONSTRAINT fk_receta_linea_receta_id FOREIGN KEY (receta_id) REFERENCES cli.receta (receta_id),
    CONSTRAINT fk_receta_linea_articulo_id FOREIGN KEY (articulo_id) REFERENCES cat.articulo (articulo_id),
    CONSTRAINT ck_receta_linea_medicamento CHECK (btrim(medicamento) <> ''),
    CONSTRAINT ck_receta_linea_indicaciones CHECK (btrim(indicaciones) <> ''),
    CONSTRAINT ck_receta_linea_cantidad CHECK (cantidad BETWEEN 1 AND 9999)
);

COMMENT ON TABLE cli.receta_linea IS
    'Líneas de la receta. Con artículo, medicamento y presentación son copia del artículo al momento de recetar.';

-- La receta no se edita ni se borra: solo pasa de VIGENTE a ANULADA (51427). Las líneas, nunca.
-- (Condiciones anidadas: PL/pgSQL no garantiza el corto circuito, y las líneas no tienen "estado".)
CREATE FUNCTION cli.fn_receta_proteger()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF TG_OP = 'UPDATE' AND TG_TABLE_NAME = 'receta' THEN
        IF OLD.estado = 'VIGENTE' AND NEW.estado = 'ANULADA'
           AND (NEW.numero, NEW.atencion_id, NEW.fecha, NEW.usuario_creacion_id)
               IS NOT DISTINCT FROM (OLD.numero, OLD.atencion_id, OLD.fecha, OLD.usuario_creacion_id) THEN
            RETURN NEW;
        END IF;
    END IF;
    PERFORM cfg.fn_error('51427', 'La receta no se edita ni se borra; si tiene un error, anúlela y haga otra.');
    RETURN NULL;
END
$$;

CREATE TRIGGER tg_receta_proteger BEFORE UPDATE OR DELETE ON cli.receta
    FOR EACH ROW EXECUTE FUNCTION cli.fn_receta_proteger();
CREATE TRIGGER tg_receta_linea_proteger BEFORE UPDATE OR DELETE ON cli.receta_linea
    FOR EACH ROW EXECUTE FUNCTION cli.fn_receta_proteger();

CREATE FUNCTION cli.fn_receta_lineas_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'orden', l.orden, 'articuloId', l.articulo_id, 'medicamento', l.medicamento,
               'presentacion', l.presentacion, 'indicaciones', l.indicaciones, 'duracion', l.duracion,
               'cantidad', l.cantidad) ORDER BY l.orden), '[]'::jsonb)
    FROM cli.receta_linea l
    WHERE l.receta_id = p_id
$$;

CREATE FUNCTION cli.fn_receta_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('numero', r.numero, 'atencionId', r.atencion_id, 'fecha', r.fecha, 'estado', r.estado,
                              'motivoAnulacion', r.motivo_anulacion, 'lineas', cli.fn_receta_lineas_json(r.receta_id))
    FROM cli.receta r
    WHERE r.receta_id = p_id
$$;

-- Recetas de un paciente o de una atención (o una, con p_id), de la más reciente a la más antigua.
-- lineas: JSON de las líneas.
CREATE FUNCTION cli.fn_receta_listar(p_paciente_id integer, p_atencion_id integer, p_limite integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    receta_id        integer,
    numero           bigint,
    atencion_id      integer,
    paciente_id      integer,
    medico_id        integer,
    medico_nombre    varchar,
    fecha            timestamp,
    estado           varchar,
    motivo_anulacion varchar,
    fecha_anulacion  timestamp,
    lineas           jsonb,
    total_filas      bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT r.receta_id, r.numero, r.atencion_id, a.paciente_id, a.medico_id, cat.fn_medico_nombre_mostrar(m.titulo, m.nombre),
           r.fecha, r.estado, r.motivo_anulacion, r.fecha_anulacion, cli.fn_receta_lineas_json(r.receta_id), count(*) OVER ()
    FROM cli.receta r
    JOIN cli.atencion a ON a.atencion_id = r.atencion_id
    JOIN cat.medico m ON m.medico_id = a.medico_id
    WHERE (p_id IS NOT NULL AND r.receta_id = p_id)
       OR (p_id IS NULL AND (p_paciente_id IS NULL OR a.paciente_id = p_paciente_id)
                        AND (p_atencion_id IS NULL OR r.atencion_id = p_atencion_id)
                        AND (p_paciente_id IS NOT NULL OR p_atencion_id IS NOT NULL))
    ORDER BY r.fecha DESC, r.receta_id DESC
    LIMIT p_limite
$$;

-- CLI-03 · CREAR. p_lineas: [{"articulo_id": 3 | null, "medicamento", "presentacion", "indicaciones",
-- "duracion", "cantidad"}]. Con artículo (activo), medicamento y presentación se copian del artículo.
CREATE FUNCTION cli.fn_receta_crear(p_atencion_id integer, p_lineas jsonb, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_id           integer;
    v_linea        jsonb;
    v_orden        integer := 0;
    v_articulo_id  integer;
    v_medicamento  varchar;
    v_presentacion varchar;
    v_indicaciones varchar;
    v_cantidad     numeric;
    v_prefijo      text;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM cli.atencion WHERE atencion_id = p_atencion_id) THEN
        PERFORM cfg.fn_error('51410', 'La atención no existe.', 'NO_ENCONTRADO');
    END IF;
    IF p_lineas IS NULL OR jsonb_typeof(p_lineas) <> 'array' OR jsonb_array_length(p_lineas) = 0 THEN
        PERFORM cfg.fn_error('51420', 'La receta debe tener al menos un medicamento.');
    END IF;

    INSERT INTO cli.receta (atencion_id, usuario_creacion_id)
    VALUES (p_atencion_id, p_usuario_accion_id)
    RETURNING receta_id INTO v_id;

    FOR v_linea IN SELECT value FROM jsonb_array_elements(p_lineas) LOOP
        v_orden := v_orden + 1;
        v_prefijo := 'Línea ' || v_orden || ': ';
        v_articulo_id := nullif(v_linea ->> 'articulo_id', '')::integer;
        v_medicamento := nullif(btrim(v_linea ->> 'medicamento'), '');
        v_presentacion := nullif(btrim(v_linea ->> 'presentacion'), '');
        v_indicaciones := nullif(btrim(v_linea ->> 'indicaciones'), '');

        IF v_articulo_id IS NOT NULL THEN
            SELECT a.nombre, a.presentacion INTO v_medicamento, v_presentacion
              FROM cat.articulo a WHERE a.articulo_id = v_articulo_id AND a.activo;
            IF NOT FOUND THEN
                PERFORM cfg.fn_error('51422', v_prefijo || 'el artículo no existe o está inactivo.');
            END IF;
        END IF;
        IF v_medicamento IS NULL THEN
            PERFORM cfg.fn_error('51421', v_prefijo || 'escriba el medicamento o elíjalo de los artículos.');
        END IF;
        IF v_indicaciones IS NULL THEN
            PERFORM cfg.fn_error('51423', v_prefijo || 'escriba la dosis o las indicaciones.');
        END IF;
        BEGIN
            v_cantidad := nullif(btrim(v_linea ->> 'cantidad'), '')::numeric;
        EXCEPTION WHEN invalid_text_representation THEN
            PERFORM cfg.fn_error('51429', v_prefijo || 'la cantidad debe ser un número entero de 1 a 9999.');
        END;
        IF v_cantidad IS NOT NULL AND (v_cantidad <> trunc(v_cantidad) OR v_cantidad NOT BETWEEN 1 AND 9999) THEN
            PERFORM cfg.fn_error('51429', v_prefijo || 'la cantidad debe ser un número entero de 1 a 9999.');
        END IF;
        IF length(v_medicamento) > 200 OR length(v_presentacion) > 100 OR length(v_indicaciones) > 500
           OR length(btrim(v_linea ->> 'duracion')) > 100 THEN
            PERFORM cfg.fn_error('51421', v_prefijo || 'el texto es demasiado largo (medicamento 200, presentación 100, '
                || 'indicaciones 500 y duración 100 caracteres).');
        END IF;

        INSERT INTO cli.receta_linea (receta_id, orden, articulo_id, medicamento, presentacion, indicaciones, duracion, cantidad)
        VALUES (v_id, v_orden, v_articulo_id, v_medicamento, v_presentacion, v_indicaciones,
                nullif(btrim(v_linea ->> 'duracion'), ''), v_cantidad::integer);
    END LOOP;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-03', 'CREAR', 'cli.receta', v_id,
        jsonb_build_object('antes', NULL, 'despues', cli.fn_receta_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- CLI-03 · ANULAR con motivo. 51424 si no existe, 51425 si ya está anulada, 51426 sin motivo.
CREATE FUNCTION cli.fn_receta_anular(p_id integer, p_motivo varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_estado varchar;
    v_antes  jsonb;
BEGIN
    SELECT estado INTO v_estado FROM cli.receta WHERE receta_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51424', 'La receta no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_estado = 'ANULADA' THEN
        PERFORM cfg.fn_error('51425', 'La receta ya está anulada.');
    END IF;
    IF nullif(btrim(p_motivo), '') IS NULL THEN
        PERFORM cfg.fn_error('51426', 'El motivo de la anulación es obligatorio.');
    END IF;

    v_antes := cli.fn_receta_json(p_id);
    UPDATE cli.receta
       SET estado = 'ANULADA', motivo_anulacion = btrim(p_motivo), fecha_anulacion = cfg.fn_ahora(),
           usuario_anulacion_id = p_usuario_accion_id
     WHERE receta_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-03', 'ANULAR', 'cli.receta', p_id,
        jsonb_build_object('antes', v_antes, 'despues', cli.fn_receta_json(p_id)), p_direccion_ip);
END
$$;
