-- V032: Fase 5A. Inventario: existencias por sucursal, movimientos inmutables, ajustes (INV-03),
-- existencias (INV-01), kárdex (INV-04) y alertas (INV-05). Especificación §4.6 y §4.10.
--   - Cantidades enteras. Existencia por (artículo, sucursal); el costo promedio es GLOBAL y sigue en
--     cat.articulo.costo_promedio (pendiente de confirmar con el contador). El ajuste no lo cambia.
--   - Todo cambio de existencia es un movimiento inmutable ligado a su origen (tabla e id), con el
--     costo unitario del momento y la existencia resultante en la sucursal.
--   - Solo entran al inventario los artículos activos con control de inventario.
--   - Ajuste: fecha de hoy, número en una sola serie sin huecos (correlativo bloqueado en la misma
--     transacción), motivo de una lista fija y observación libre. Ninguna línea que resta deja la
--     existencia en negativo. "Inventario inicial": solo suma y solo artículos sin movimientos en
--     esa sucursal. Los ajustes no se anulan.
--   - Sin traspasos entre sucursales (decisión del usuario): se usan dos ajustes.
--   - Orden de bloqueos: mes abierto (1) → sucursal (2) → correlativo de ajustes (8) →
--     artículos FOR SHARE y existencias FOR UPDATE, por articulo_id (9).
-- Errores 515xx.

-- ---------- Existencias ----------
CREATE TABLE inv.existencia (
    articulo_id         integer      NOT NULL,
    sucursal_id         integer      NOT NULL,
    cantidad            integer      NOT NULL DEFAULT 0,
    fecha_modificacion  timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    CONSTRAINT pk_existencia PRIMARY KEY (articulo_id, sucursal_id),
    CONSTRAINT fk_existencia_articulo_id FOREIGN KEY (articulo_id) REFERENCES cat.articulo (articulo_id),
    CONSTRAINT fk_existencia_sucursal_id FOREIGN KEY (sucursal_id) REFERENCES cfg.sucursal (sucursal_id)
);

CREATE INDEX ix_existencia_sucursal_id ON inv.existencia (sucursal_id);

COMMENT ON TABLE inv.existencia IS
    'Existencia por artículo y sucursal. Solo la cambia inv.fn_movimiento_aplicar. Puede quedar negativa '
    'solo por una venta sin existencia (Fase 6, FACTURAR_SIN_STOCK = ADVERTIR).';

-- ---------- Movimientos ----------
CREATE TABLE inv.movimiento (
    movimiento_id           bigint        GENERATED ALWAYS AS IDENTITY,
    sucursal_id             integer       NOT NULL,
    articulo_id             integer       NOT NULL,
    tipo                    varchar(15)   NOT NULL,
    origen_tabla            varchar(30)   NOT NULL,
    origen_id               integer       NOT NULL,
    fecha                   timestamp(0)  NOT NULL DEFAULT cfg.fn_ahora(),
    cantidad                integer       NOT NULL,
    costo_unitario          numeric(18,6) NOT NULL,
    existencia_resultante   integer       NOT NULL,
    usuario_id              integer       NOT NULL,
    CONSTRAINT pk_movimiento PRIMARY KEY (movimiento_id),
    CONSTRAINT fk_movimiento_sucursal_id FOREIGN KEY (sucursal_id) REFERENCES cfg.sucursal (sucursal_id),
    CONSTRAINT fk_movimiento_articulo_id FOREIGN KEY (articulo_id) REFERENCES cat.articulo (articulo_id),
    CONSTRAINT fk_movimiento_usuario_id FOREIGN KEY (usuario_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_movimiento_tipo CHECK (tipo IN ('COMPRA', 'ANULA_COMPRA', 'VENTA', 'CONSUMO', 'AJUSTE', 'DEV_ANULACION')),
    CONSTRAINT ck_movimiento_origen_tabla CHECK (origen_tabla IN ('inv.ajuste', 'inv.compra', 'fac.documento', 'egr.consumo')),
    CONSTRAINT ck_movimiento_cantidad CHECK (cantidad <> 0),
    CONSTRAINT ck_movimiento_costo CHECK (costo_unitario >= 0)
);

CREATE INDEX ix_movimiento_articulo_sucursal ON inv.movimiento (articulo_id, sucursal_id, movimiento_id);
CREATE INDEX ix_movimiento_origen ON inv.movimiento (origen_tabla, origen_id);
CREATE INDEX ix_movimiento_sucursal_fecha ON inv.movimiento (sucursal_id, fecha);

COMMENT ON TABLE inv.movimiento IS
    'Movimientos de inventario: inmutables (51501). cantidad con signo (+ entra, − sale), costo unitario del '
    'momento y existencia resultante en la sucursal. fecha = hora de registro (orden del kárdex).';

-- ---------- Ajustes ----------
CREATE TABLE inv.ajuste_correlativo (
    serie            smallint NOT NULL DEFAULT 1,
    numero_siguiente integer  NOT NULL,
    CONSTRAINT pk_ajuste_correlativo PRIMARY KEY (serie),
    CONSTRAINT ck_ajuste_correlativo_serie CHECK (serie = 1),
    CONSTRAINT ck_ajuste_correlativo_numero CHECK (numero_siguiente >= 1)
);
INSERT INTO inv.ajuste_correlativo (serie, numero_siguiente) VALUES (1, 1);

COMMENT ON TABLE inv.ajuste_correlativo IS
    'Una fila (serie 1): siguiente número de ajuste (una sola serie para todas las sucursales). Se toma FOR UPDATE en la '
    'transacción del ajuste: sin huecos.';

CREATE TABLE inv.ajuste (
    ajuste_id           integer      GENERATED ALWAYS AS IDENTITY,
    numero              integer      NOT NULL,
    sucursal_id         integer      NOT NULL,
    fecha               timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    motivo              varchar(25)  NOT NULL,
    observacion         varchar(500),
    usuario_creacion_id integer      NOT NULL,
    CONSTRAINT pk_ajuste PRIMARY KEY (ajuste_id),
    CONSTRAINT uq_ajuste_numero UNIQUE (numero),
    CONSTRAINT fk_ajuste_sucursal_id FOREIGN KEY (sucursal_id) REFERENCES cfg.sucursal (sucursal_id),
    CONSTRAINT fk_ajuste_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_ajuste_motivo CHECK (motivo IN ('INVENTARIO_INICIAL', 'CONTEO_FISICO', 'MERMA_VENCIMIENTO',
                                                  'MOVIMIENTO_SUCURSALES', 'OTRO'))
);

CREATE INDEX ix_ajuste_sucursal_fecha ON inv.ajuste (sucursal_id, fecha);

COMMENT ON TABLE inv.ajuste IS 'Ajustes de inventario (INV-03). No se editan ni se anulan (51501).';

CREATE TABLE inv.ajuste_linea (
    ajuste_linea_id integer       GENERATED ALWAYS AS IDENTITY,
    ajuste_id       integer       NOT NULL,
    orden           smallint      NOT NULL,
    articulo_id     integer       NOT NULL,
    cantidad        integer       NOT NULL,
    costo_unitario  numeric(18,6) NOT NULL,
    CONSTRAINT pk_ajuste_linea PRIMARY KEY (ajuste_linea_id),
    CONSTRAINT uq_ajuste_linea_orden UNIQUE (ajuste_id, orden),
    CONSTRAINT uq_ajuste_linea_articulo UNIQUE (ajuste_id, articulo_id),
    CONSTRAINT fk_ajuste_linea_ajuste_id FOREIGN KEY (ajuste_id) REFERENCES inv.ajuste (ajuste_id),
    CONSTRAINT fk_ajuste_linea_articulo_id FOREIGN KEY (articulo_id) REFERENCES cat.articulo (articulo_id),
    CONSTRAINT ck_ajuste_linea_cantidad CHECK (cantidad <> 0 AND abs(cantidad) <= 999999),
    CONSTRAINT ck_ajuste_linea_costo CHECK (costo_unitario >= 0)
);

COMMENT ON TABLE inv.ajuste_linea IS
    'Líneas del ajuste: cantidad con signo (+ suma, − resta), valorada al costo promedio del artículo al registrar.';

-- ---------- Inmutabilidad (movimientos y ajustes) ----------
CREATE FUNCTION inv.fn_inmutable_proteger()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    PERFORM cfg.fn_error('51501', 'Los movimientos y los ajustes de inventario no se modifican ni se borran.');
    RETURN NULL;
END
$$;

CREATE TRIGGER tg_movimiento_proteger BEFORE UPDATE OR DELETE ON inv.movimiento
    FOR EACH ROW EXECUTE FUNCTION inv.fn_inmutable_proteger();
CREATE TRIGGER tg_movimiento_proteger_truncate BEFORE TRUNCATE ON inv.movimiento
    FOR EACH STATEMENT EXECUTE FUNCTION inv.fn_inmutable_proteger();
CREATE TRIGGER tg_ajuste_proteger BEFORE UPDATE OR DELETE ON inv.ajuste
    FOR EACH ROW EXECUTE FUNCTION inv.fn_inmutable_proteger();
CREATE TRIGGER tg_ajuste_proteger_truncate BEFORE TRUNCATE ON inv.ajuste
    FOR EACH STATEMENT EXECUTE FUNCTION inv.fn_inmutable_proteger();
CREATE TRIGGER tg_ajuste_linea_proteger BEFORE UPDATE OR DELETE ON inv.ajuste_linea
    FOR EACH ROW EXECUTE FUNCTION inv.fn_inmutable_proteger();
CREATE TRIGGER tg_ajuste_linea_proteger_truncate BEFORE TRUNCATE ON inv.ajuste_linea
    FOR EACH STATEMENT EXECUTE FUNCTION inv.fn_inmutable_proteger();

-- ---------- MNT-03: con movimientos, el costo y el control de inventario ya no se editan ----------
CREATE OR REPLACE FUNCTION cat.fn_articulo_tiene_movimientos(p_articulo_id integer)
RETURNS boolean
LANGUAGE sql
STABLE
AS $$
    SELECT EXISTS (SELECT 1 FROM inv.movimiento m WHERE m.articulo_id = p_articulo_id)
$$;

-- ---------- Motivos de ajuste (lista fija) ----------
CREATE FUNCTION inv.fn_ajuste_motivos()
RETURNS TABLE (codigo varchar, nombre varchar, orden integer)
LANGUAGE sql
IMMUTABLE
AS $$
    VALUES ('INVENTARIO_INICIAL'::varchar, 'Inventario inicial'::varchar, 1),
           ('CONTEO_FISICO', 'Conteo físico', 2),
           ('MERMA_VENCIMIENTO', 'Merma o vencimiento', 3),
           ('MOVIMIENTO_SUCURSALES', 'Movimiento entre sucursales', 4),
           ('OTRO', 'Otro', 5)
$$;

CREATE FUNCTION inv.fn_ajuste_motivo_nombre(p_codigo varchar)
RETURNS varchar
LANGUAGE sql
IMMUTABLE
AS $$
    SELECT m.nombre FROM inv.fn_ajuste_motivos() m WHERE m.codigo = p_codigo
$$;

-- ---------- Núcleo: bloquear existencias y aplicar un movimiento ----------
-- Bloquea (y crea en 0 las que falten) las existencias de los artículos en la sucursal, por articulo_id
-- ascendente (nivel 9 del orden de bloqueos). Lo llama toda operación antes de inv.fn_movimiento_aplicar.
CREATE FUNCTION inv.fn_existencias_bloquear(p_sucursal_id integer, p_articulos integer[])
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    INSERT INTO inv.existencia (articulo_id, sucursal_id)
    SELECT x.articulo_id, p_sucursal_id
    FROM (SELECT DISTINCT unnest(p_articulos) AS articulo_id) x
    WHERE x.articulo_id IS NOT NULL
    ORDER BY x.articulo_id
    ON CONFLICT (articulo_id, sucursal_id) DO NOTHING;

    PERFORM 1
    FROM inv.existencia e
    WHERE e.sucursal_id = p_sucursal_id AND e.articulo_id = ANY (p_articulos)
    ORDER BY e.articulo_id
    FOR UPDATE;
END
$$;

-- Aplica un movimiento sobre una existencia ya bloqueada: actualiza la cantidad e inserta el movimiento.
-- 51512 si una salida deja la existencia en negativo (salvo p_permitir_negativo: venta confirmada sin
-- existencia, Fase 6). Devuelve la existencia resultante.
CREATE FUNCTION inv.fn_movimiento_aplicar(
    p_sucursal_id       integer,
    p_articulo_id       integer,
    p_tipo              varchar,
    p_cantidad          integer,
    p_costo_unitario    numeric,
    p_origen_tabla      varchar,
    p_origen_id         integer,
    p_usuario_id        integer,
    p_permitir_negativo boolean DEFAULT false
)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_actual integer;
    v_nueva  integer;
    v_nombre varchar;
BEGIN
    SELECT e.cantidad INTO v_actual
    FROM inv.existencia e
    WHERE e.articulo_id = p_articulo_id AND e.sucursal_id = p_sucursal_id
    FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'inv.fn_movimiento_aplicar: existencia sin bloquear (llame antes a inv.fn_existencias_bloquear).';
    END IF;

    v_nueva := v_actual + p_cantidad;
    IF p_cantidad < 0 AND v_nueva < 0 AND NOT p_permitir_negativo THEN
        SELECT a.nombre INTO v_nombre FROM cat.articulo a WHERE a.articulo_id = p_articulo_id;
        PERFORM cfg.fn_error('51512', 'No hay existencia suficiente de ' || v_nombre || ': hay ' || v_actual
            || ' y se necesitan ' || (-p_cantidad) || '.');
    END IF;

    UPDATE inv.existencia
       SET cantidad = v_nueva, fecha_modificacion = cfg.fn_ahora()
     WHERE articulo_id = p_articulo_id AND sucursal_id = p_sucursal_id;

    INSERT INTO inv.movimiento (sucursal_id, articulo_id, tipo, origen_tabla, origen_id, cantidad, costo_unitario,
                                existencia_resultante, usuario_id)
    VALUES (p_sucursal_id, p_articulo_id, p_tipo, p_origen_tabla, p_origen_id, p_cantidad, p_costo_unitario,
            v_nueva, p_usuario_id);

    RETURN v_nueva;
END
$$;

-- Texto del documento de origen de un movimiento (kárdex). Las fases 5B, 6 y 7 la reemplazan
-- (CREATE OR REPLACE) para agregar compras, documentos y consumos.
CREATE FUNCTION inv.fn_movimiento_documento(p_origen_tabla varchar, p_origen_id integer)
RETURNS varchar
LANGUAGE sql
STABLE
AS $$
    SELECT CASE p_origen_tabla
               WHEN 'inv.ajuste' THEN (SELECT 'Ajuste N.º ' || a.numero || ' · ' || inv.fn_ajuste_motivo_nombre(a.motivo)
                                       FROM inv.ajuste a WHERE a.ajuste_id = p_origen_id)
           END
$$;

-- ---------- INV-03 Ajustes ----------
CREATE FUNCTION inv.fn_ajuste_lineas_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object('articuloId', l.articulo_id, 'cantidad', l.cantidad,
                                                 'costoUnitario', l.costo_unitario) ORDER BY l.orden), '[]'::jsonb)
    FROM inv.ajuste_linea l
    WHERE l.ajuste_id = p_id
$$;

CREATE FUNCTION inv.fn_ajuste_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('numero', a.numero, 'sucursalId', a.sucursal_id, 'fecha', a.fecha, 'motivo', a.motivo,
                              'observacion', a.observacion, 'lineas', inv.fn_ajuste_lineas_json(a.ajuste_id))
    FROM inv.ajuste a
    WHERE a.ajuste_id = p_id
$$;

-- INV-03 · CREAR. p_lineas: [{"articulo_id": 3, "cantidad": -2}] (+ suma, − resta).
CREATE FUNCTION inv.fn_ajuste_registrar(
    p_sucursal_id       integer,
    p_motivo            varchar,
    p_observacion       varchar,
    p_lineas            jsonb,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_ahora       timestamp(0) := cfg.fn_ahora();
    v_observacion varchar := nullif(btrim(p_observacion), '');
    v_articulos   integer[] := '{}';
    v_cantidades  integer[] := '{}';
    v_linea       jsonb;
    v_texto       text;
    v_valor       numeric;
    v_articulo_id integer;
    v_n           integer := 0;
    v_prefijo     text;
    v_numero      integer;
    v_id          integer;
    v_a           cat.articulo;
    i             integer;
BEGIN
    -- 1) Mes abierto y 2) sucursal activa
    PERFORM cfg.fn_periodo_verificar_abierto(v_ahora::date);
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);

    -- Validaciones sin bloqueos
    IF p_motivo IS NULL OR inv.fn_ajuste_motivo_nombre(p_motivo) IS NULL THEN
        PERFORM cfg.fn_error('51502', 'Elija el motivo del ajuste.');
    END IF;
    IF length(v_observacion) > 500 THEN
        PERFORM cfg.fn_error('51503', 'La observación admite hasta 500 caracteres.');
    END IF;
    IF p_lineas IS NULL OR jsonb_typeof(p_lineas) <> 'array' OR jsonb_array_length(p_lineas) = 0 THEN
        PERFORM cfg.fn_error('51504', 'El ajuste debe tener al menos un artículo.');
    END IF;
    IF jsonb_array_length(p_lineas) > 500 THEN
        PERFORM cfg.fn_error('51507', 'Un ajuste admite hasta 500 artículos.');
    END IF;

    FOR v_linea IN SELECT value FROM jsonb_array_elements(p_lineas) LOOP
        v_n := v_n + 1;
        v_prefijo := 'Línea ' || v_n || ': ';
        IF jsonb_typeof(v_linea) <> 'object' THEN
            PERFORM cfg.fn_error('51504', v_prefijo || 'formato no válido.');
        END IF;
        BEGIN
            v_articulo_id := nullif(btrim(v_linea ->> 'articulo_id'), '')::integer;
        EXCEPTION WHEN invalid_text_representation OR numeric_value_out_of_range THEN
            v_articulo_id := NULL;
        END;
        IF v_articulo_id IS NULL THEN
            PERFORM cfg.fn_error('51508', v_prefijo || 'elija el artículo.');
        END IF;
        IF v_articulo_id = ANY (v_articulos) THEN
            PERFORM cfg.fn_error('51506', v_prefijo || 'el artículo ya está en otra línea del ajuste.');
        END IF;
        v_texto := btrim(v_linea ->> 'cantidad');
        BEGIN
            v_valor := nullif(v_texto, '')::numeric;
        EXCEPTION WHEN invalid_text_representation THEN
            v_valor := NULL;
        END;
        IF v_valor IS NULL OR v_valor <> trunc(v_valor) OR v_valor = 0 OR abs(v_valor) > 999999 THEN
            PERFORM cfg.fn_error('51505', v_prefijo || 'la cantidad debe ser un número entero distinto de 0 '
                || '(positivo suma, negativo resta), hasta 999999.');
        END IF;
        IF p_motivo = 'INVENTARIO_INICIAL' AND v_valor < 0 THEN
            PERFORM cfg.fn_error('51510', v_prefijo || 'el inventario inicial solo suma.');
        END IF;
        v_articulos := v_articulos || v_articulo_id;
        v_cantidades := v_cantidades || v_valor::integer;
    END LOOP;

    -- 8) Correlativo de ajustes (una sola serie, sin huecos)
    UPDATE inv.ajuste_correlativo
       SET numero_siguiente = numero_siguiente + 1
     WHERE serie = 1
    RETURNING numero_siguiente - 1 INTO v_numero;

    -- 9) Artículos FOR SHARE (no cambian su control ni su estado mientras tanto) y existencias FOR UPDATE
    PERFORM 1 FROM cat.articulo a WHERE a.articulo_id = ANY (v_articulos) ORDER BY a.articulo_id FOR SHARE;
    FOR i IN 1 .. cardinality(v_articulos) LOOP
        SELECT * INTO v_a FROM cat.articulo a WHERE a.articulo_id = v_articulos[i];
        IF NOT FOUND OR NOT v_a.activo THEN
            PERFORM cfg.fn_error('51508', 'Línea ' || i || ': el artículo no existe o está inactivo.');
        END IF;
        IF NOT v_a.controla_inventario THEN
            PERFORM cfg.fn_error('51509', 'Línea ' || i || ': ' || v_a.nombre || ' no controla inventario.');
        END IF;
    END LOOP;
    PERFORM inv.fn_existencias_bloquear(p_sucursal_id, v_articulos);

    IF p_motivo = 'INVENTARIO_INICIAL' THEN
        FOR i IN 1 .. cardinality(v_articulos) LOOP
            IF EXISTS (SELECT 1 FROM inv.movimiento m
                       WHERE m.articulo_id = v_articulos[i] AND m.sucursal_id = p_sucursal_id) THEN
                SELECT * INTO v_a FROM cat.articulo a WHERE a.articulo_id = v_articulos[i];
                PERFORM cfg.fn_error('51511', 'Línea ' || i || ': ' || v_a.nombre
                    || ' ya tiene movimientos en esta sucursal; el inventario inicial es solo para artículos sin movimientos.');
            END IF;
        END LOOP;
    END IF;

    INSERT INTO inv.ajuste (numero, sucursal_id, fecha, motivo, observacion, usuario_creacion_id)
    VALUES (v_numero, p_sucursal_id, v_ahora, p_motivo, v_observacion, p_usuario_accion_id)
    RETURNING ajuste_id INTO v_id;

    FOR i IN 1 .. cardinality(v_articulos) LOOP
        SELECT * INTO v_a FROM cat.articulo a WHERE a.articulo_id = v_articulos[i];
        INSERT INTO inv.ajuste_linea (ajuste_id, orden, articulo_id, cantidad, costo_unitario)
        VALUES (v_id, i, v_articulos[i], v_cantidades[i], v_a.costo_promedio);
        PERFORM inv.fn_movimiento_aplicar(p_sucursal_id, v_articulos[i], 'AJUSTE', v_cantidades[i], v_a.costo_promedio,
                                          'inv.ajuste', v_id, p_usuario_accion_id);
    END LOOP;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'INV-03', 'CREAR', 'inv.ajuste', v_id,
        jsonb_build_object('antes', NULL, 'despues', inv.fn_ajuste_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- Ajustes de una sucursal (o uno, con p_id, solo si es de esa sucursal), del más reciente al más antiguo.
CREATE FUNCTION inv.fn_ajuste_listar(p_sucursal_id integer, p_desde date, p_hasta date, p_motivo varchar,
                                     p_limite integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    ajuste_id       integer,
    numero          integer,
    fecha           timestamp,
    motivo          varchar,
    motivo_nombre   varchar,
    observacion     varchar,
    lineas          bigint,
    unidades_suman  bigint,
    unidades_restan bigint,
    valor           numeric,
    usuario_nombre  varchar,
    total_filas     bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT a.ajuste_id, a.numero, a.fecha, a.motivo, inv.fn_ajuste_motivo_nombre(a.motivo), a.observacion,
           l.lineas, l.suman, l.restan, l.valor, u.nombre_completo, count(*) OVER ()
    FROM inv.ajuste a
    JOIN seg.usuario u ON u.usuario_id = a.usuario_creacion_id
    CROSS JOIN LATERAL (
        SELECT count(*) AS lineas,
               coalesce(sum(x.cantidad) FILTER (WHERE x.cantidad > 0), 0) AS suman,
               coalesce(-sum(x.cantidad) FILTER (WHERE x.cantidad < 0), 0) AS restan,
               round(coalesce(sum(x.cantidad * x.costo_unitario), 0), 2) AS valor
        FROM inv.ajuste_linea x WHERE x.ajuste_id = a.ajuste_id) l
    WHERE a.sucursal_id = p_sucursal_id
      AND ((p_id IS NOT NULL AND a.ajuste_id = p_id)
           OR (p_id IS NULL AND (p_desde IS NULL OR a.fecha >= p_desde)
                            AND (p_hasta IS NULL OR a.fecha < p_hasta + 1)
                            AND (p_motivo IS NULL OR a.motivo = p_motivo)))
    ORDER BY a.fecha DESC, a.ajuste_id DESC
    LIMIT p_limite
$$;

-- Líneas de un ajuste con el artículo y la existencia que dejó cada una.
CREATE FUNCTION inv.fn_ajuste_lineas(p_ajuste_id integer)
RETURNS TABLE (
    orden                 smallint,
    articulo_id           integer,
    codigo                varchar,
    nombre                varchar,
    presentacion          varchar,
    cantidad              integer,
    costo_unitario        numeric,
    valor                 numeric,
    existencia_resultante integer
)
LANGUAGE sql
STABLE
AS $$
    SELECT l.orden, l.articulo_id, ar.codigo, ar.nombre, ar.presentacion, l.cantidad, l.costo_unitario,
           round(l.cantidad * l.costo_unitario, 2), m.existencia_resultante
    FROM inv.ajuste_linea l
    JOIN inv.ajuste a ON a.ajuste_id = l.ajuste_id
    JOIN cat.articulo ar ON ar.articulo_id = l.articulo_id
    LEFT JOIN inv.movimiento m ON m.origen_tabla = 'inv.ajuste' AND m.origen_id = l.ajuste_id
                              AND m.articulo_id = l.articulo_id
    WHERE l.ajuste_id = p_ajuste_id
    ORDER BY l.orden
$$;

-- INV-03 · IMPRIMIR. Solo ajustes de la sucursal de la sesión (51513).
CREATE FUNCTION inv.fn_ajuste_imprimir(p_sucursal_id integer, p_id integer, p_usuario_accion_id integer,
                                       p_direccion_ip varchar)
RETURNS jsonb
LANGUAGE plpgsql
AS $$
DECLARE
    v_r record;
BEGIN
    SELECT * INTO v_r FROM inv.fn_ajuste_listar(p_sucursal_id, NULL, NULL, NULL, 1, p_id);
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51513', 'El ajuste no existe en esta sucursal.', 'NO_ENCONTRADO');
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'INV-03', 'IMPRIMIR', 'inv.ajuste', p_id,
        jsonb_build_object('numero', v_r.numero), p_direccion_ip);

    RETURN jsonb_build_object(
        'encabezado', cli.fn_encabezado_impresion(),
        'sucursal', (SELECT jsonb_build_object('codigo', s.codigo, 'nombre', s.nombre)
                     FROM cfg.sucursal s WHERE s.sucursal_id = p_sucursal_id),
        'ajuste', jsonb_build_object(
            'ajusteId', v_r.ajuste_id, 'numero', v_r.numero, 'fecha', v_r.fecha, 'motivo', v_r.motivo,
            'motivoNombre', v_r.motivo_nombre, 'observacion', v_r.observacion, 'usuario', v_r.usuario_nombre,
            'valor', v_r.valor,
            'lineas', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                                 'orden', l.orden, 'articuloId', l.articulo_id, 'codigo', l.codigo, 'nombre', l.nombre,
                                 'presentacion', l.presentacion, 'cantidad', l.cantidad,
                                 'costoUnitario', l.costo_unitario, 'valor', l.valor,
                                 'existenciaResultante', l.existencia_resultante) ORDER BY l.orden), '[]'::jsonb)
                       FROM inv.fn_ajuste_lineas(p_id) l)));
END
$$;

-- ---------- INV-01 Existencias e INV-05 Alertas ----------
-- Artículos con control de inventario: los activos, y los inactivos que aún tienen existencia.
-- Estado: AGOTADO (existencia ≤ 0), BAJO_MINIMO (mayor que 0 y menor que la mínima) o NORMAL.
-- p_estado: NORMAL | BAJO_MINIMO | AGOTADO | ALERTA (bajo mínimo o agotado, solo activos: INV-05) | NULL (todos).
CREATE FUNCTION inv.fn_existencia_estado(p_cantidad integer, p_minima integer)
RETURNS varchar
LANGUAGE sql
IMMUTABLE
AS $$
    SELECT CASE WHEN p_cantidad <= 0 THEN 'AGOTADO'
                WHEN p_cantidad < p_minima THEN 'BAJO_MINIMO'
                ELSE 'NORMAL' END
$$;

CREATE FUNCTION inv.fn_existencia_listar(p_sucursal_id integer, p_texto varchar, p_categoria_articulo_id integer,
                                         p_estado varchar, p_limite integer, p_articulo_id integer DEFAULT NULL)
RETURNS TABLE (
    articulo_id       integer,
    codigo            varchar,
    nombre            varchar,
    presentacion      varchar,
    categoria_nombre  varchar,
    activo            boolean,
    existencia        integer,
    existencia_minima integer,
    costo_promedio    numeric,
    estado            varchar,
    total_filas       bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT x.articulo_id, x.codigo, x.nombre, x.presentacion, x.categoria_nombre, x.activo, x.existencia,
           x.existencia_minima, x.costo_promedio, x.estado, count(*) OVER ()
    FROM (
        SELECT a.articulo_id, a.codigo, a.nombre, a.presentacion, c.nombre AS categoria_nombre, a.activo,
               coalesce(e.cantidad, 0) AS existencia, a.existencia_minima, a.costo_promedio,
               inv.fn_existencia_estado(coalesce(e.cantidad, 0), a.existencia_minima) AS estado
        FROM cat.articulo a
        JOIN cat.categoria_articulo c ON c.categoria_articulo_id = a.categoria_articulo_id
        LEFT JOIN inv.existencia e ON e.articulo_id = a.articulo_id AND e.sucursal_id = p_sucursal_id
        WHERE a.controla_inventario
          AND (a.activo OR coalesce(e.cantidad, 0) <> 0)
          AND (p_articulo_id IS NULL OR a.articulo_id = p_articulo_id)
          AND (p_categoria_articulo_id IS NULL OR a.categoria_articulo_id = p_categoria_articulo_id)
          AND cfg.fn_texto_contiene(coalesce(a.codigo, '') || ' ' || a.nombre || ' ' || coalesce(a.presentacion, ''), p_texto)
    ) x
    WHERE p_estado IS NULL
       OR x.estado = p_estado
       OR (p_estado = 'ALERTA' AND x.activo AND x.estado IN ('BAJO_MINIMO', 'AGOTADO'))
    ORDER BY CASE WHEN p_estado = 'ALERTA' THEN CASE x.estado WHEN 'AGOTADO' THEN 0 ELSE 1 END END,
             cfg.fn_texto_clave(x.nombre), x.articulo_id
    LIMIT p_limite
$$;

-- ---------- INV-04 Kárdex ----------
-- Existencia del artículo en la sucursal antes de p_desde (último movimiento anterior), o 0.
CREATE FUNCTION inv.fn_kardex_saldo_inicial(p_sucursal_id integer, p_articulo_id integer, p_desde date)
RETURNS integer
LANGUAGE sql
STABLE
AS $$
    SELECT coalesce((SELECT m.existencia_resultante
                     FROM inv.movimiento m
                     WHERE m.sucursal_id = p_sucursal_id AND m.articulo_id = p_articulo_id AND m.fecha < p_desde
                     ORDER BY m.movimiento_id DESC
                     LIMIT 1), 0)
$$;

CREATE FUNCTION inv.fn_kardex_validar(p_articulo_id integer, p_desde date, p_hasta date)
RETURNS void
LANGUAGE plpgsql
STABLE
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM cat.articulo a WHERE a.articulo_id = p_articulo_id) THEN
        PERFORM cfg.fn_error('51515', 'El artículo no existe.', 'NO_ENCONTRADO');
    END IF;
    IF p_desde IS NULL OR p_hasta IS NULL OR p_desde > p_hasta THEN
        PERFORM cfg.fn_error('51514', 'Indique un rango de fechas válido (desde no puede ser posterior a hasta).');
    END IF;
END
$$;

-- Movimientos del artículo en la sucursal dentro del rango, en el orden en que ocurrieron.
CREATE FUNCTION inv.fn_kardex(p_sucursal_id integer, p_articulo_id integer, p_desde date, p_hasta date, p_limite integer)
RETURNS TABLE (
    movimiento_id         bigint,
    fecha                 timestamp,
    tipo                  varchar,
    origen_tabla          varchar,
    origen_id             integer,
    documento             varchar,
    entrada               integer,
    salida                integer,
    costo_unitario        numeric,
    existencia_resultante integer,
    usuario_nombre        varchar,
    total_filas           bigint
)
LANGUAGE plpgsql
STABLE
AS $$
BEGIN
    PERFORM inv.fn_kardex_validar(p_articulo_id, p_desde, p_hasta);
    RETURN QUERY
    SELECT m.movimiento_id, m.fecha::timestamp, m.tipo, m.origen_tabla, m.origen_id,
           inv.fn_movimiento_documento(m.origen_tabla, m.origen_id),
           CASE WHEN m.cantidad > 0 THEN m.cantidad END, CASE WHEN m.cantidad < 0 THEN -m.cantidad END,
           m.costo_unitario, m.existencia_resultante, u.nombre_completo, count(*) OVER ()
    FROM inv.movimiento m
    JOIN seg.usuario u ON u.usuario_id = m.usuario_id
    WHERE m.sucursal_id = p_sucursal_id AND m.articulo_id = p_articulo_id
      AND m.fecha >= p_desde AND m.fecha < p_hasta + 1
    ORDER BY m.movimiento_id
    LIMIT p_limite;
END
$$;

-- INV-04 · IMPRIMIR. Hasta 5000 movimientos (truncado si hay más: se pide un rango menor).
CREATE FUNCTION inv.fn_kardex_imprimir(p_sucursal_id integer, p_articulo_id integer, p_desde date, p_hasta date,
                                       p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS jsonb
LANGUAGE plpgsql
AS $$
DECLARE
    v_movimientos jsonb;
    v_total       bigint;
    v_inicial     integer;
BEGIN
    PERFORM inv.fn_kardex_validar(p_articulo_id, p_desde, p_hasta);
    v_inicial := inv.fn_kardex_saldo_inicial(p_sucursal_id, p_articulo_id, p_desde);

    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'fecha', k.fecha, 'tipo', k.tipo, 'documento', k.documento, 'entrada', k.entrada, 'salida', k.salida,
               'costoUnitario', k.costo_unitario, 'existencia', k.existencia_resultante, 'usuario', k.usuario_nombre)
               ORDER BY k.movimiento_id), '[]'::jsonb),
           max(k.total_filas)
      INTO v_movimientos, v_total
    FROM inv.fn_kardex(p_sucursal_id, p_articulo_id, p_desde, p_hasta, 5000) k;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'INV-04', 'IMPRIMIR', 'cat.articulo', p_articulo_id,
        jsonb_build_object('desde', p_desde, 'hasta', p_hasta), p_direccion_ip);

    RETURN jsonb_build_object(
        'encabezado', cli.fn_encabezado_impresion(),
        'sucursal', (SELECT jsonb_build_object('codigo', s.codigo, 'nombre', s.nombre)
                     FROM cfg.sucursal s WHERE s.sucursal_id = p_sucursal_id),
        'articulo', (SELECT jsonb_build_object('articuloId', a.articulo_id, 'codigo', a.codigo, 'nombre', a.nombre,
                                               'presentacion', a.presentacion, 'costoPromedio', a.costo_promedio)
                     FROM cat.articulo a WHERE a.articulo_id = p_articulo_id),
        'desde', p_desde, 'hasta', p_hasta,
        'saldoInicial', v_inicial,
        'movimientos', v_movimientos,
        'saldoFinal', coalesce((v_movimientos -> -1 ->> 'existencia')::integer, v_inicial),
        'truncado', coalesce(v_total, 0) > 5000);
END
$$;

-- ---------- Pantallas construidas en la Fase 5A ----------
UPDATE seg.pantalla SET habilitada = true WHERE codigo IN ('INV-01', 'INV-03', 'INV-04', 'INV-05');
