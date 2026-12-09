-- V039: Fase 7. EGR-02 Consumo interno, kárdex y CLI-05 con insumos. Especificación §4.8, §4.5 y §5.
-- Decisiones del usuario (2026-12-08):
--   - el consumo se identifica por su id ("Consumo N.º 15"), con huecos posibles: no es un documento fiscal;
--   - observación opcional de hasta 500 caracteres;
--   - CLI-05 muestra los consumos del paciente con EGR-02 · VER, de todas las sucursales, con artículos, cantidades
--     y valor al costo, sin acciones. IMP-03 sigue sin montos (no cambia).
-- Reglas: fecha de hoy; de 1 a 100 artículos, cada uno una vez, cantidad entera de 1 a 9999; solo artículos activos
-- con control de inventario; sin existencia se rechaza (51512); valorado al costo promedio del momento; egreso
-- CONSUMO en "Consumo de insumos" con la fecha de hoy, sin egreso si el valor es 0; paciente y atención opcionales
-- (la atención debe ser del paciente; si solo viene la atención, el paciente sale de ella). Se anula con motivo,
-- solo desde su sucursal, con abiertos el mes del consumo y el de hoy: DEV_ANULACION al costo de la línea y el
-- egreso anulado. Si se elimina el historial clínico, el consumo se conserva y pierde la atención
-- (ON DELETE SET NULL); el paciente no se borra.
-- Orden de bloqueos: mes (1) → sucursal (2) → atención y paciente FOR KEY SHARE → consumo FOR UPDATE al anular (8)
-- → artículos FOR SHARE y existencias FOR UPDATE (9) → egreso (10).
-- Errores 51720–51730.

CREATE TABLE egr.consumo (
    consumo_id           integer       GENERATED ALWAYS AS IDENTITY,
    sucursal_id          integer       NOT NULL,
    fecha                date          NOT NULL,
    paciente_id          integer,
    atencion_id          integer,
    observacion          varchar(500),
    total                numeric(14,2) NOT NULL,
    estado               varchar(10)   NOT NULL DEFAULT 'VIGENTE',
    motivo_anulacion     varchar(500),
    fecha_anulacion      timestamp(0),
    usuario_anulacion_id integer,
    fecha_creacion       timestamp(0)  NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id  integer       NOT NULL,
    CONSTRAINT pk_consumo PRIMARY KEY (consumo_id),
    CONSTRAINT fk_consumo_sucursal_id FOREIGN KEY (sucursal_id) REFERENCES cfg.sucursal (sucursal_id),
    CONSTRAINT fk_consumo_paciente_id FOREIGN KEY (paciente_id) REFERENCES pac.paciente (paciente_id),
    CONSTRAINT fk_consumo_atencion_id FOREIGN KEY (atencion_id) REFERENCES cli.atencion (atencion_id) ON DELETE SET NULL,
    CONSTRAINT fk_consumo_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_consumo_usuario_anulacion_id FOREIGN KEY (usuario_anulacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_consumo_atencion CHECK (atencion_id IS NULL OR paciente_id IS NOT NULL),
    CONSTRAINT ck_consumo_observacion CHECK (observacion IS NULL OR (btrim(observacion) <> '' AND observacion = btrim(observacion))),
    CONSTRAINT ck_consumo_total CHECK (total >= 0),
    CONSTRAINT ck_consumo_estado CHECK (estado IN ('VIGENTE', 'ANULADO')),
    CONSTRAINT ck_consumo_anulacion CHECK (
        (estado = 'VIGENTE' AND motivo_anulacion IS NULL AND fecha_anulacion IS NULL AND usuario_anulacion_id IS NULL)
        OR (estado = 'ANULADO' AND motivo_anulacion IS NOT NULL AND fecha_anulacion IS NOT NULL
            AND usuario_anulacion_id IS NOT NULL))
);

CREATE INDEX ix_consumo_sucursal_fecha ON egr.consumo (sucursal_id, fecha);
CREATE INDEX ix_consumo_paciente ON egr.consumo (paciente_id) WHERE paciente_id IS NOT NULL;
CREATE INDEX ix_consumo_atencion ON egr.consumo (atencion_id) WHERE atencion_id IS NOT NULL;

COMMENT ON TABLE egr.consumo IS
    'Consumo interno (EGR-02) por sucursal: insumos usados y no cobrados, valorados al costo promedio. Se identifica '
    'por su id. No se edita: solo pasa de VIGENTE a ANULADO (51730), o pierde la atención si se elimina el historial.';

CREATE TABLE egr.consumo_linea (
    consumo_linea_id integer       GENERATED ALWAYS AS IDENTITY,
    consumo_id       integer       NOT NULL,
    orden            smallint      NOT NULL,
    articulo_id      integer       NOT NULL,
    cantidad         integer       NOT NULL,
    costo_unitario   numeric(18,6) NOT NULL,
    importe          numeric(14,2) NOT NULL,
    CONSTRAINT pk_consumo_linea PRIMARY KEY (consumo_linea_id),
    CONSTRAINT uq_consumo_linea_orden UNIQUE (consumo_id, orden),
    CONSTRAINT uq_consumo_linea_articulo UNIQUE (consumo_id, articulo_id),
    CONSTRAINT fk_consumo_linea_consumo_id FOREIGN KEY (consumo_id) REFERENCES egr.consumo (consumo_id),
    CONSTRAINT fk_consumo_linea_articulo_id FOREIGN KEY (articulo_id) REFERENCES cat.articulo (articulo_id),
    CONSTRAINT ck_consumo_linea_cantidad CHECK (cantidad BETWEEN 1 AND 9999),
    CONSTRAINT ck_consumo_linea_costo CHECK (costo_unitario >= 0 AND importe >= 0)
);

COMMENT ON TABLE egr.consumo_linea IS
    'Líneas del consumo interno: inmutables (51730). costo_unitario = costo promedio al registrar; importe = '
    'round(cantidad × costo, 2).';

-- ---------- Inmutabilidad ----------
CREATE FUNCTION egr.fn_consumo_proteger()
RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    v_anulacion text[] := ARRAY['estado', 'motivo_anulacion', 'fecha_anulacion', 'usuario_anulacion_id'];
BEGIN
    IF TG_TABLE_NAME = 'consumo' AND TG_OP = 'UPDATE' THEN
        IF OLD.estado = 'VIGENTE' AND NEW.estado = 'ANULADO'
           AND (to_jsonb(NEW) - v_anulacion) = (to_jsonb(OLD) - v_anulacion) THEN
            RETURN NEW;
        END IF;
        -- La FK (ON DELETE SET NULL) al eliminar el historial clínico
        IF OLD.atencion_id IS NOT NULL AND NEW.atencion_id IS NULL
           AND (to_jsonb(NEW) - 'atencion_id') = (to_jsonb(OLD) - 'atencion_id')
           AND NOT EXISTS (SELECT 1 FROM cli.atencion a WHERE a.atencion_id = OLD.atencion_id) THEN
            RETURN NEW;
        END IF;
    END IF;
    PERFORM cfg.fn_error('51730', 'Los consumos internos no se modifican ni se borran; solo se anulan.');
    RETURN NULL;
END
$$;

CREATE TRIGGER tg_consumo_proteger BEFORE UPDATE OR DELETE ON egr.consumo
    FOR EACH ROW EXECUTE FUNCTION egr.fn_consumo_proteger();
CREATE TRIGGER tg_consumo_proteger_truncate BEFORE TRUNCATE ON egr.consumo
    FOR EACH STATEMENT EXECUTE FUNCTION egr.fn_consumo_proteger();
CREATE TRIGGER tg_consumo_linea_proteger BEFORE UPDATE OR DELETE ON egr.consumo_linea
    FOR EACH ROW EXECUTE FUNCTION egr.fn_consumo_proteger();
CREATE TRIGGER tg_consumo_linea_proteger_truncate BEFORE TRUNCATE ON egr.consumo_linea
    FOR EACH STATEMENT EXECUTE FUNCTION egr.fn_consumo_proteger();

-- ---------- Kárdex: también el consumo interno ----------
CREATE OR REPLACE FUNCTION inv.fn_movimiento_documento(p_origen_tabla varchar, p_origen_id integer)
RETURNS varchar
LANGUAGE sql
STABLE
AS $$
    SELECT CASE p_origen_tabla
               WHEN 'inv.ajuste' THEN (SELECT 'Ajuste N.º ' || a.numero || ' · ' || inv.fn_ajuste_motivo_nombre(a.motivo)
                                       FROM inv.ajuste a WHERE a.ajuste_id = p_origen_id)
               WHEN 'inv.compra' THEN (SELECT 'Compra · ' || p.nombre || ' · Fact. ' || c.numero_factura
                                       FROM inv.compra c JOIN cat.proveedor p ON p.proveedor_id = c.proveedor_id
                                       WHERE c.compra_id = p_origen_id)
               WHEN 'fac.documento' THEN (SELECT fac.fn_documento_nombre(d.tipo, d.numero_documento)
                                          FROM fac.documento d WHERE d.documento_id = p_origen_id)
               WHEN 'egr.consumo' THEN 'Consumo interno N.º ' || p_origen_id
           END
$$;

-- ---------- Fotos para la bitácora (sin contenido clínico: solo ids) ----------
CREATE FUNCTION egr.fn_consumo_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
               'sucursalId', c.sucursal_id, 'fecha', c.fecha, 'pacienteId', c.paciente_id, 'atencionId', c.atencion_id,
               'total', c.total, 'estado', c.estado, 'motivoAnulacion', c.motivo_anulacion,
               'egresoId', (SELECT e.egreso_id FROM egr.egreso e WHERE e.origen = 'CONSUMO' AND e.origen_id = c.consumo_id),
               'lineas', (SELECT coalesce(jsonb_agg(jsonb_build_object('articuloId', l.articulo_id, 'cantidad', l.cantidad,
                                                                     'costoUnitario', l.costo_unitario) ORDER BY l.orden),
                                          '[]'::jsonb)
                          FROM egr.consumo_linea l WHERE l.consumo_id = c.consumo_id))
    FROM egr.consumo c
    WHERE c.consumo_id = p_id
$$;

-- ---------- EGR-02 · CREAR ----------
-- p_lineas: [{"articulo_id": 3, "cantidad": 2}].
CREATE FUNCTION egr.fn_consumo_registrar(
    p_sucursal_id       integer,
    p_paciente_id       integer,
    p_atencion_id       integer,
    p_observacion       varchar,
    p_lineas            jsonb,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_hoy         date := cfg.fn_ahora()::date;
    v_observacion varchar := nullif(btrim(coalesce(p_observacion, '')), '');
    v_paciente_id integer := p_paciente_id;
    v_atencion    record;
    v_articulos   integer[] := '{}';
    v_cantidades  integer[] := '{}';
    v_ordenados   integer[];
    v_linea       jsonb;
    v_valor       numeric;
    v_articulo_id integer;
    v_n           integer := 0;
    v_prefijo     text;
    v_a           cat.articulo;
    v_importe     numeric;
    v_total       numeric := 0;
    v_id          integer;
    i             integer;
BEGIN
    -- Validaciones sin bloqueos
    IF v_observacion IS NOT NULL AND length(v_observacion) > 500 THEN
        PERFORM cfg.fn_error('51726', 'La observación admite hasta 500 caracteres.');
    END IF;
    IF p_lineas IS NULL OR jsonb_typeof(p_lineas) <> 'array' OR jsonb_array_length(p_lineas) = 0 THEN
        PERFORM cfg.fn_error('51720', 'El consumo debe tener al menos un artículo.');
    END IF;
    IF jsonb_array_length(p_lineas) > 100 THEN
        PERFORM cfg.fn_error('51720', 'Un consumo admite hasta 100 artículos.');
    END IF;
    FOR v_linea IN SELECT value FROM jsonb_array_elements(p_lineas) LOOP
        v_n := v_n + 1;
        v_prefijo := 'Línea ' || v_n || ': ';
        IF jsonb_typeof(v_linea) <> 'object' THEN
            PERFORM cfg.fn_error('51720', v_prefijo || 'formato no válido.');
        END IF;
        BEGIN
            v_articulo_id := nullif(btrim(v_linea ->> 'articulo_id'), '')::integer;
        EXCEPTION WHEN invalid_text_representation OR numeric_value_out_of_range THEN
            v_articulo_id := NULL;
        END;
        IF v_articulo_id IS NULL THEN
            PERFORM cfg.fn_error('51723', v_prefijo || 'elija el artículo.');
        END IF;
        IF v_articulo_id = ANY (v_articulos) THEN
            PERFORM cfg.fn_error('51722', v_prefijo || 'el artículo ya está en otra línea del consumo.');
        END IF;
        BEGIN
            v_valor := nullif(btrim(v_linea ->> 'cantidad'), '')::numeric;
        EXCEPTION WHEN invalid_text_representation THEN
            v_valor := NULL;
        END;
        IF v_valor IS NULL OR v_valor <> trunc(v_valor) OR v_valor < 1 OR v_valor > 9999 THEN
            PERFORM cfg.fn_error('51721', v_prefijo || 'la cantidad debe ser un número entero de 1 a 9999.');
        END IF;
        v_articulos := v_articulos || v_articulo_id;
        v_cantidades := v_cantidades || v_valor::integer;
    END LOOP;

    -- 1) Mes de hoy abierto; 2) sucursal activa
    PERFORM cfg.fn_periodo_verificar_abierto(v_hoy);
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);

    -- Atención y paciente (no se borran mientras tanto)
    IF p_atencion_id IS NOT NULL THEN
        SELECT a.paciente_id INTO v_atencion FROM cli.atencion a WHERE a.atencion_id = p_atencion_id FOR KEY SHARE;
        IF NOT FOUND THEN
            PERFORM cfg.fn_error('51725', 'La atención no existe.', 'NO_ENCONTRADO');
        END IF;
        IF p_paciente_id IS NOT NULL AND p_paciente_id <> v_atencion.paciente_id THEN
            PERFORM cfg.fn_error('51725', 'La atención es de otro paciente.');
        END IF;
        v_paciente_id := v_atencion.paciente_id;
    END IF;
    IF v_paciente_id IS NOT NULL THEN
        PERFORM 1 FROM pac.paciente p WHERE p.paciente_id = v_paciente_id FOR KEY SHARE;
        IF NOT FOUND THEN
            PERFORM cfg.fn_error('51725', 'El paciente no existe.', 'NO_ENCONTRADO');
        END IF;
    END IF;

    -- 9) Artículos FOR SHARE (lo exige el costo promedio global de la compra) y existencias FOR UPDATE
    SELECT array_agg(x ORDER BY x) INTO v_ordenados FROM unnest(v_articulos) x;
    PERFORM 1 FROM cat.articulo a WHERE a.articulo_id = ANY (v_ordenados) ORDER BY a.articulo_id FOR SHARE;
    FOR i IN 1 .. cardinality(v_articulos) LOOP
        SELECT * INTO v_a FROM cat.articulo a WHERE a.articulo_id = v_articulos[i];
        IF NOT FOUND OR NOT v_a.activo THEN
            PERFORM cfg.fn_error('51723', 'Línea ' || i || ': el artículo no existe o está inactivo.');
        END IF;
        IF NOT v_a.controla_inventario THEN
            PERFORM cfg.fn_error('51724', 'Línea ' || i || ': ' || v_a.nombre || ' no controla inventario.');
        END IF;
    END LOOP;
    PERFORM inv.fn_existencias_bloquear(p_sucursal_id, v_ordenados);

    -- Valor al costo promedio (estable: los artículos están FOR SHARE y solo la compra lo cambia)
    FOR i IN 1 .. cardinality(v_articulos) LOOP
        SELECT round(v_cantidades[i] * a.costo_promedio, 2) INTO v_importe FROM cat.articulo a
        WHERE a.articulo_id = v_articulos[i];
        v_total := v_total + v_importe;
    END LOOP;

    INSERT INTO egr.consumo (sucursal_id, fecha, paciente_id, atencion_id, observacion, total, usuario_creacion_id)
    VALUES (p_sucursal_id, v_hoy, v_paciente_id, p_atencion_id, v_observacion, v_total, p_usuario_accion_id)
    RETURNING consumo_id INTO v_id;

    FOR i IN 1 .. cardinality(v_articulos) LOOP
        SELECT * INTO v_a FROM cat.articulo a WHERE a.articulo_id = v_articulos[i];
        INSERT INTO egr.consumo_linea (consumo_id, orden, articulo_id, cantidad, costo_unitario, importe)
        VALUES (v_id, i, v_articulos[i], v_cantidades[i], v_a.costo_promedio, round(v_cantidades[i] * v_a.costo_promedio, 2));
        -- Salida: 51512 si no hay existencia suficiente en la sucursal
        PERFORM inv.fn_movimiento_aplicar(p_sucursal_id, v_articulos[i], 'CONSUMO', -v_cantidades[i], v_a.costo_promedio,
                                          'egr.consumo', v_id, p_usuario_accion_id);
    END LOOP;

    -- 10) Egreso "Consumo de insumos" con la fecha de hoy (sin egreso si el valor es 0)
    IF v_total > 0 THEN
        INSERT INTO egr.egreso (sucursal_id, origen, origen_id, categoria_gasto_id, fecha, descripcion, monto,
                                usuario_creacion_id)
        VALUES (p_sucursal_id, 'CONSUMO', v_id,
                (SELECT g.categoria_gasto_id FROM cat.categoria_gasto g WHERE g.codigo = 'CONSUMO'),
                v_hoy, 'Consumo interno N.º ' || v_id, v_total, p_usuario_accion_id);
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'EGR-02', 'CREAR', 'egr.consumo', v_id,
        jsonb_build_object('antes', NULL, 'despues', egr.fn_consumo_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- ---------- EGR-02 · ANULAR ----------
CREATE FUNCTION egr.fn_consumo_anular(p_sucursal_id integer, p_id integer, p_motivo varchar, p_usuario_accion_id integer,
                                      p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_hoy       date := cfg.fn_ahora()::date;
    v_motivo    varchar := nullif(btrim(coalesce(p_motivo, '')), '');
    v_fecha     date;
    v_estado    varchar;
    v_articulos integer[];
    v_antes     jsonb;
    v_l         record;
BEGIN
    SELECT c.fecha, c.estado INTO v_fecha, v_estado FROM egr.consumo c
    WHERE c.consumo_id = p_id AND c.sucursal_id = p_sucursal_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51727', 'El consumo no existe en esta sucursal.', 'NO_ENCONTRADO');
    END IF;
    IF v_motivo IS NULL OR length(v_motivo) > 500 THEN
        PERFORM cfg.fn_error('51729', 'El motivo de la anulación es obligatorio (hasta 500 caracteres).');
    END IF;
    IF v_estado = 'ANULADO' THEN
        PERFORM cfg.fn_error('51728', 'El consumo ya está anulado.');
    END IF;

    -- 1) Mes abierto: el del consumo y el de hoy (la devolución lleva la hora de registro)
    PERFORM cfg.fn_periodo_verificar_abierto(v_fecha);
    IF date_trunc('month', v_fecha) <> date_trunc('month', v_hoy) THEN
        PERFORM cfg.fn_periodo_verificar_abierto(v_hoy);
    END IF;

    -- 2) Sucursal activa; 8) el consumo (el estado se vuelve a leer con el bloqueo)
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);
    SELECT c.estado INTO v_estado FROM egr.consumo c WHERE c.consumo_id = p_id FOR UPDATE;
    IF v_estado = 'ANULADO' THEN
        PERFORM cfg.fn_error('51728', 'El consumo ya está anulado.');
    END IF;

    -- 9) Artículos FOR SHARE y existencias FOR UPDATE (aunque el artículo se haya desactivado)
    SELECT array_agg(l.articulo_id ORDER BY l.articulo_id) INTO v_articulos FROM egr.consumo_linea l WHERE l.consumo_id = p_id;
    PERFORM 1 FROM cat.articulo a WHERE a.articulo_id = ANY (v_articulos) ORDER BY a.articulo_id FOR SHARE;
    PERFORM inv.fn_existencias_bloquear(p_sucursal_id, v_articulos);

    v_antes := egr.fn_consumo_json(p_id);
    FOR v_l IN SELECT l.articulo_id, l.cantidad, l.costo_unitario FROM egr.consumo_linea l
               WHERE l.consumo_id = p_id ORDER BY l.orden LOOP
        PERFORM inv.fn_movimiento_aplicar(p_sucursal_id, v_l.articulo_id, 'DEV_ANULACION', v_l.cantidad, v_l.costo_unitario,
                                          'egr.consumo', p_id, p_usuario_accion_id);
    END LOOP;

    UPDATE egr.consumo
       SET estado = 'ANULADO', motivo_anulacion = v_motivo, fecha_anulacion = cfg.fn_ahora(),
           usuario_anulacion_id = p_usuario_accion_id
     WHERE consumo_id = p_id;

    -- 10) Su egreso
    PERFORM 1 FROM egr.egreso e WHERE e.origen = 'CONSUMO' AND e.origen_id = p_id FOR UPDATE;
    UPDATE egr.egreso
       SET estado = 'ANULADO', motivo_anulacion = v_motivo, fecha_anulacion = cfg.fn_ahora(),
           usuario_anulacion_id = p_usuario_accion_id
     WHERE origen = 'CONSUMO' AND origen_id = p_id AND estado = 'VIGENTE';

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'EGR-02', 'ANULAR', 'egr.consumo', p_id,
        jsonb_build_object('antes', v_antes, 'despues', egr.fn_consumo_json(p_id)), p_direccion_ip);
END
$$;

-- ---------- EGR-02 · listado y detalle ----------
-- De la sucursal (con p_id, uno solo si es de ella), del más reciente al más antiguo. p_paciente_id filtra por
-- paciente; p_estado VIGENTE | ANULADO | NULL.
CREATE FUNCTION egr.fn_consumo_listar(p_sucursal_id integer, p_desde date, p_hasta date, p_paciente_id integer,
                                      p_estado varchar, p_limite integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    consumo_id        integer,
    fecha             date,
    paciente_id       integer,
    paciente_nombre   varchar,
    atencion_id       integer,
    atencion_fecha    timestamp,
    observacion       varchar,
    total             numeric,
    estado            varchar,
    lineas            bigint,
    unidades          bigint,
    motivo_anulacion  varchar,
    fecha_anulacion   timestamp,
    usuario_anulacion varchar,
    usuario_nombre    varchar,
    fecha_creacion    timestamp,
    egreso_id         integer,
    egreso_estado     varchar,
    total_filas       bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT c.consumo_id, c.fecha, c.paciente_id, (p.nombres || ' ' || p.apellidos)::varchar, c.atencion_id,
           a.fecha::timestamp, c.observacion, c.total, c.estado, l.lineas, l.unidades, c.motivo_anulacion,
           c.fecha_anulacion::timestamp, ua.nombre_completo, u.nombre_completo, c.fecha_creacion::timestamp,
           e.egreso_id, e.estado, count(*) OVER ()
    FROM egr.consumo c
    JOIN seg.usuario u ON u.usuario_id = c.usuario_creacion_id
    LEFT JOIN pac.paciente p ON p.paciente_id = c.paciente_id
    LEFT JOIN cli.atencion a ON a.atencion_id = c.atencion_id
    LEFT JOIN seg.usuario ua ON ua.usuario_id = c.usuario_anulacion_id
    LEFT JOIN egr.egreso e ON e.origen = 'CONSUMO' AND e.origen_id = c.consumo_id
    CROSS JOIN LATERAL (
        SELECT count(*) AS lineas, coalesce(sum(x.cantidad), 0) AS unidades
        FROM egr.consumo_linea x WHERE x.consumo_id = c.consumo_id) l
    WHERE c.sucursal_id = p_sucursal_id
      AND ((p_id IS NOT NULL AND c.consumo_id = p_id)
           OR (p_id IS NULL AND (p_desde IS NULL OR c.fecha >= p_desde)
                            AND (p_hasta IS NULL OR c.fecha <= p_hasta)
                            AND (p_paciente_id IS NULL OR c.paciente_id = p_paciente_id)
                            AND (p_estado IS NULL OR c.estado = p_estado)))
    ORDER BY c.fecha DESC, c.consumo_id DESC
    LIMIT p_limite
$$;

-- Líneas con el artículo y la existencia que dejó cada una al salir.
CREATE FUNCTION egr.fn_consumo_lineas(p_consumo_id integer)
RETURNS TABLE (
    orden                 smallint,
    articulo_id           integer,
    codigo                varchar,
    nombre                varchar,
    presentacion          varchar,
    cantidad              integer,
    costo_unitario        numeric,
    importe               numeric,
    existencia_resultante integer
)
LANGUAGE sql
STABLE
AS $$
    SELECT l.orden, l.articulo_id, ar.codigo, ar.nombre, ar.presentacion, l.cantidad, l.costo_unitario, l.importe,
           m.existencia_resultante
    FROM egr.consumo_linea l
    JOIN cat.articulo ar ON ar.articulo_id = l.articulo_id
    LEFT JOIN inv.movimiento m ON m.origen_tabla = 'egr.consumo' AND m.origen_id = l.consumo_id
                              AND m.articulo_id = l.articulo_id AND m.tipo = 'CONSUMO'
    WHERE l.consumo_id = p_consumo_id
    ORDER BY l.orden
$$;

-- ---------- CLI-05 · Historial con insumos ----------
-- Nueva firma: agrega p_insumos (quien tiene EGR-02 · VER): consumos del paciente de todas las sucursales, con
-- título "Consumo N.º 15", detalle "Gasas × 2 · Jeringa × 1", estado, valor al costo y sucursal. La firma de 5
-- parámetros (V037) queda como sobrecarga obsoleta para la Fase 10.
CREATE FUNCTION cli.fn_historial_listar(p_paciente_id integer, p_desde date, p_hasta date, p_limite integer,
                                        p_documentos boolean, p_insumos boolean)
RETURNS TABLE (
    fecha         timestamp,
    tipo          varchar,
    referencia_id integer,
    titulo        varchar,
    detalle       varchar,
    medico_nombre varchar,
    estado        varchar,
    monto         numeric,
    sucursal      varchar,
    total_filas   bigint
)
LANGUAGE sql
STABLE
AS $$
    WITH eventos AS (
        SELECT a.fecha, 'ATENCION'::varchar AS tipo, a.atencion_id AS referencia_id, a.motivo AS titulo,
               a.diagnostico AS detalle, cat.fn_medico_nombre_mostrar(m.titulo, m.nombre) AS medico_nombre,
               NULL::varchar AS estado, NULL::numeric AS monto, NULL::varchar AS sucursal
        FROM cli.atencion a
        JOIN cat.medico m ON m.medico_id = a.medico_id
        WHERE a.paciente_id = p_paciente_id
        UNION ALL
        SELECT r.fecha, 'RECETA', r.receta_id, ('Receta n.º ' || r.numero)::varchar,
               (SELECT string_agg(l.medicamento, ', ' ORDER BY l.orden) FROM cli.receta_linea l WHERE l.receta_id = r.receta_id)::varchar,
               cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), r.estado, NULL, NULL
        FROM cli.receta r
        JOIN cli.atencion a ON a.atencion_id = r.atencion_id
        JOIN cat.medico m ON m.medico_id = a.medico_id
        WHERE a.paciente_id = p_paciente_id
        UNION ALL
        SELECT d.fecha, d.tipo, d.documento_id, fac.fn_documento_nombre(d.tipo, d.numero_documento),
               (SELECT string_agg(f.nombre || ' L ' || to_char(x.monto, 'FM999,999,990.00'), ' · ' ORDER BY x.orden)
                FROM fac.documento_pago x JOIN cat.forma_pago f ON f.forma_pago_id = x.forma_pago_id
                WHERE x.documento_id = d.documento_id)::varchar,
               cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), d.estado, d.total, s.nombre
        FROM fac.documento d
        JOIN cfg.sucursal s ON s.sucursal_id = d.sucursal_id
        LEFT JOIN cat.medico m ON m.medico_id = d.medico_id
        WHERE p_documentos AND d.paciente_id = p_paciente_id
        UNION ALL
        SELECT c.fecha_creacion, 'CONSUMO', c.consumo_id, ('Consumo N.º ' || c.consumo_id)::varchar,
               (SELECT string_agg(ar.nombre || ' × ' || l.cantidad, ' · ' ORDER BY l.orden)
                FROM egr.consumo_linea l JOIN cat.articulo ar ON ar.articulo_id = l.articulo_id
                WHERE l.consumo_id = c.consumo_id)::varchar,
               cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), c.estado, c.total, s.nombre
        FROM egr.consumo c
        JOIN cfg.sucursal s ON s.sucursal_id = c.sucursal_id
        LEFT JOIN cli.atencion a ON a.atencion_id = c.atencion_id
        LEFT JOIN cat.medico m ON m.medico_id = a.medico_id
        WHERE p_insumos AND c.paciente_id = p_paciente_id
    )
    SELECT e.fecha, e.tipo, e.referencia_id, e.titulo, e.detalle, e.medico_nombre, e.estado, e.monto, e.sucursal,
           count(*) OVER ()
    FROM eventos e
    WHERE e.fecha::date BETWEEN p_desde AND p_hasta
    ORDER BY e.fecha DESC, e.tipo, e.referencia_id DESC
    LIMIT p_limite
$$;

COMMENT ON FUNCTION cli.fn_historial_listar(integer, date, date, integer, boolean) IS
    'Obsoleta desde V039 (reemplazada por la firma con p_insumos). Se quita en la Fase 10, con autorización.';

-- ---------- Pantalla construida en la Fase 7 ----------
UPDATE seg.pantalla SET habilitada = true WHERE codigo = 'EGR-02';
