-- V033: Fase 5B. Compras (INV-02) y estructura base de egresos. Especificación §4.6, §4.8, §5 y §9 punto 12.
-- Decisiones provisionales del usuario (pendientes de confirmar con el contador):
--   - La fecha de la compra es la de la factura del proveedor: pasada o de hoy, nunca futura, en un mes
--     abierto. El egreso toma esa misma fecha.
--   - El costo de la línea incluye el ISV pagado. Se captura el TOTAL de la línea (2 decimales); el costo
--     unitario es total / cantidad (6 decimales).
--   - Proveedor y número de factura obligatorios; el par no se repite en otra compra vigente.
--   - Al anular una compra, el costo promedio NO se revierte.
--   - Costo promedio GLOBAL: si la existencia total de la empresa (todas las sucursales) está en 0 o en
--     negativo, el costo nuevo es el de la compra; si no, (E·C + total) / (E + q). Las líneas con costo 0
--     (muestras) también entran al promedio. Total de la compra 0: sin egreso.
--   - Un artículo no se repite en la misma compra; hasta 500 líneas. Sin número propio: la compra se
--     identifica por proveedor + factura.
-- Orden de bloqueos: mes abierto (1) → sucursal (2) → proveedor FOR SHARE → compra (8: candado por
-- proveedor + factura al registrar; la compra FOR UPDATE al anular) → artículos (9: FOR NO KEY UPDATE al
-- registrar, porque cambia el costo global; FOR SHARE al anular) y existencias FOR UPDATE → egreso (10).
-- Como toda operación que cambia existencias toma antes el artículo FOR SHARE, mientras la compra tiene el
-- artículo FOR NO KEY UPDATE nadie mueve su existencia en ninguna sucursal: la suma total es estable.
-- Errores 51516–51528 (y 51508, 51509, 51512 de la Fase 5A).

-- ---------- Egresos: estructura base (la Fase 7 agrega el gasto manual, el comprobante y el consumo) ----------
CREATE TABLE egr.egreso (
    egreso_id            integer       GENERATED ALWAYS AS IDENTITY,
    sucursal_id          integer       NOT NULL,
    origen               varchar(10)   NOT NULL,
    origen_id            integer,
    categoria_gasto_id   integer       NOT NULL,
    fecha                date          NOT NULL,
    proveedor_id         integer,
    numero_documento     varchar(30),
    descripcion          varchar(500)  NOT NULL,
    monto                numeric(14,2) NOT NULL,
    estado               varchar(10)   NOT NULL DEFAULT 'VIGENTE',
    motivo_anulacion     varchar(500),
    fecha_anulacion      timestamp(0),
    usuario_anulacion_id integer,
    fecha_creacion       timestamp(0)  NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id  integer       NOT NULL,
    CONSTRAINT pk_egreso PRIMARY KEY (egreso_id),
    CONSTRAINT fk_egreso_sucursal_id FOREIGN KEY (sucursal_id) REFERENCES cfg.sucursal (sucursal_id),
    CONSTRAINT fk_egreso_categoria_gasto_id FOREIGN KEY (categoria_gasto_id) REFERENCES cat.categoria_gasto (categoria_gasto_id),
    CONSTRAINT fk_egreso_proveedor_id FOREIGN KEY (proveedor_id) REFERENCES cat.proveedor (proveedor_id),
    CONSTRAINT fk_egreso_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_egreso_usuario_anulacion_id FOREIGN KEY (usuario_anulacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_egreso_origen CHECK (origen IN ('MANUAL', 'COMPRA', 'CONSUMO')),
    CONSTRAINT ck_egreso_origen_id CHECK ((origen = 'MANUAL') = (origen_id IS NULL)),
    CONSTRAINT ck_egreso_monto CHECK (monto > 0),
    CONSTRAINT ck_egreso_descripcion CHECK (btrim(descripcion) <> ''),
    CONSTRAINT ck_egreso_estado CHECK (estado IN ('VIGENTE', 'ANULADO')),
    CONSTRAINT ck_egreso_anulacion CHECK (
        (estado = 'VIGENTE' AND motivo_anulacion IS NULL AND fecha_anulacion IS NULL AND usuario_anulacion_id IS NULL)
        OR (estado = 'ANULADO' AND motivo_anulacion IS NOT NULL AND fecha_anulacion IS NOT NULL
            AND usuario_anulacion_id IS NOT NULL))
);

-- Un egreso por compra o consumo (el de una compra anulada queda ANULADO, no se crea otro).
CREATE UNIQUE INDEX uq_egreso_origen ON egr.egreso (origen, origen_id) WHERE origen <> 'MANUAL';
CREATE INDEX ix_egreso_sucursal_fecha ON egr.egreso (sucursal_id, fecha);

COMMENT ON TABLE egr.egreso IS
    'Egresos por sucursal: MANUAL (EGR-01, Fase 7), COMPRA (INV-02, Fase 5B) y CONSUMO (Fase 6/7). Nada se borra: '
    'se anulan. La fecha es la del gasto (en una compra, la de la factura del proveedor).';

-- ---------- Compras ----------
CREATE TABLE inv.compra (
    compra_id            integer       GENERATED ALWAYS AS IDENTITY,
    sucursal_id          integer       NOT NULL,
    proveedor_id         integer       NOT NULL,
    numero_factura       varchar(30)   NOT NULL,
    fecha                date          NOT NULL,
    total                numeric(14,2) NOT NULL,
    estado               varchar(10)   NOT NULL DEFAULT 'VIGENTE',
    motivo_anulacion     varchar(500),
    fecha_anulacion      timestamp(0),
    usuario_anulacion_id integer,
    fecha_creacion       timestamp(0)  NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id  integer       NOT NULL,
    CONSTRAINT pk_compra PRIMARY KEY (compra_id),
    CONSTRAINT fk_compra_sucursal_id FOREIGN KEY (sucursal_id) REFERENCES cfg.sucursal (sucursal_id),
    CONSTRAINT fk_compra_proveedor_id FOREIGN KEY (proveedor_id) REFERENCES cat.proveedor (proveedor_id),
    CONSTRAINT fk_compra_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_compra_usuario_anulacion_id FOREIGN KEY (usuario_anulacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_compra_numero_factura CHECK (btrim(numero_factura) <> '' AND numero_factura = btrim(numero_factura)),
    CONSTRAINT ck_compra_total CHECK (total >= 0),
    CONSTRAINT ck_compra_estado CHECK (estado IN ('VIGENTE', 'ANULADA')),
    CONSTRAINT ck_compra_anulacion CHECK (
        (estado = 'VIGENTE' AND motivo_anulacion IS NULL AND fecha_anulacion IS NULL AND usuario_anulacion_id IS NULL)
        OR (estado = 'ANULADA' AND motivo_anulacion IS NOT NULL AND fecha_anulacion IS NOT NULL
            AND usuario_anulacion_id IS NOT NULL))
);

-- Proveedor + factura no se repiten entre las compras vigentes (sin distinguir mayúsculas). La función lo
-- valida antes (51524) con un candado; el índice cubre cualquier otro camino.
CREATE UNIQUE INDEX uq_compra_factura ON inv.compra (proveedor_id, upper(numero_factura)) WHERE estado = 'VIGENTE';
CREATE INDEX ix_compra_sucursal_fecha ON inv.compra (sucursal_id, fecha);

COMMENT ON TABLE inv.compra IS
    'Compras (INV-02) por sucursal. fecha = fecha de la factura del proveedor. No se editan: solo pasan de '
    'VIGENTE a ANULADA, con motivo (51528).';

CREATE TABLE inv.compra_linea (
    compra_linea_id         integer       GENERATED ALWAYS AS IDENTITY,
    compra_id               integer       NOT NULL,
    orden                   smallint      NOT NULL,
    articulo_id             integer       NOT NULL,
    cantidad                integer       NOT NULL,
    total                   numeric(12,2) NOT NULL,
    costo_unitario          numeric(18,6) NOT NULL,
    costo_promedio_anterior numeric(18,6) NOT NULL,
    costo_promedio_nuevo    numeric(18,6) NOT NULL,
    CONSTRAINT pk_compra_linea PRIMARY KEY (compra_linea_id),
    CONSTRAINT uq_compra_linea_orden UNIQUE (compra_id, orden),
    CONSTRAINT uq_compra_linea_articulo UNIQUE (compra_id, articulo_id),
    CONSTRAINT fk_compra_linea_compra_id FOREIGN KEY (compra_id) REFERENCES inv.compra (compra_id),
    CONSTRAINT fk_compra_linea_articulo_id FOREIGN KEY (articulo_id) REFERENCES cat.articulo (articulo_id),
    CONSTRAINT ck_compra_linea_cantidad CHECK (cantidad BETWEEN 1 AND 999999),
    CONSTRAINT ck_compra_linea_total CHECK (total >= 0),
    CONSTRAINT ck_compra_linea_costos CHECK (costo_unitario >= 0 AND costo_promedio_anterior >= 0 AND costo_promedio_nuevo >= 0)
);

COMMENT ON TABLE inv.compra_linea IS
    'Líneas de la compra: inmutables (51528). total = lo pagado por la línea, ISV incluido; costo_unitario = '
    'total / cantidad. Guarda el costo promedio global antes y después de la línea.';

-- ---------- Inmutabilidad de las compras ----------
-- Líneas: nunca se modifican ni se borran. Encabezado: solo VIGENTE → ANULADA con sus datos de anulación.
-- (Un encabezado con líneas tampoco se puede borrar: las líneas lo referencian y no se borran.)
CREATE FUNCTION inv.fn_compra_proteger()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF TG_TABLE_NAME = 'compra' AND TG_OP = 'UPDATE' THEN
        IF OLD.estado = 'VIGENTE' AND NEW.estado = 'ANULADA'
           AND (NEW.compra_id, NEW.sucursal_id, NEW.proveedor_id, NEW.numero_factura, NEW.fecha, NEW.total,
                NEW.fecha_creacion, NEW.usuario_creacion_id)
               IS NOT DISTINCT FROM
               (OLD.compra_id, OLD.sucursal_id, OLD.proveedor_id, OLD.numero_factura, OLD.fecha, OLD.total,
                OLD.fecha_creacion, OLD.usuario_creacion_id) THEN
            RETURN NEW;
        END IF;
    END IF;
    PERFORM cfg.fn_error('51528', 'Las compras no se modifican ni se borran; solo se anulan.');
    RETURN NULL;
END
$$;

CREATE TRIGGER tg_compra_proteger BEFORE UPDATE ON inv.compra
    FOR EACH ROW EXECUTE FUNCTION inv.fn_compra_proteger();
CREATE TRIGGER tg_compra_linea_proteger BEFORE UPDATE OR DELETE ON inv.compra_linea
    FOR EACH ROW EXECUTE FUNCTION inv.fn_compra_proteger();
CREATE TRIGGER tg_compra_linea_proteger_truncate BEFORE TRUNCATE ON inv.compra_linea
    FOR EACH STATEMENT EXECUTE FUNCTION inv.fn_compra_proteger();

-- ---------- Costo promedio ponderado global ----------
-- p_existencia_total: existencia de la empresa (todas las sucursales) ANTES de la línea; p_costo_actual: costo
-- promedio antes de la línea; p_cantidad y p_total: la línea (total con ISV, lo que se pagó).
-- Con existencia total ≤ 0 el costo nuevo es el de la compra (total / cantidad). 6 decimales.
CREATE FUNCTION inv.fn_costo_promedio_calcular(p_existencia_total integer, p_costo_actual numeric, p_cantidad integer,
                                               p_total numeric)
RETURNS numeric
LANGUAGE sql
IMMUTABLE
AS $$
    SELECT CASE WHEN p_existencia_total <= 0 THEN round(p_total / p_cantidad, 6)
                ELSE round((p_existencia_total * p_costo_actual + p_total) / (p_existencia_total + p_cantidad), 6)
           END
$$;

-- ---------- Documento de origen en el kárdex: ahora también compras ----------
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
           END
$$;

-- ---------- INV-02 Compras ----------
CREATE FUNCTION inv.fn_compra_lineas_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'articuloId', l.articulo_id, 'cantidad', l.cantidad, 'total', l.total, 'costoUnitario', l.costo_unitario,
               'costoPromedioAnterior', l.costo_promedio_anterior, 'costoPromedioNuevo', l.costo_promedio_nuevo)
               ORDER BY l.orden), '[]'::jsonb)
    FROM inv.compra_linea l
    WHERE l.compra_id = p_id
$$;

CREATE FUNCTION inv.fn_compra_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
               'sucursalId', c.sucursal_id, 'proveedorId', c.proveedor_id, 'numeroFactura', c.numero_factura,
               'fecha', c.fecha, 'total', c.total, 'estado', c.estado, 'motivoAnulacion', c.motivo_anulacion,
               'egresoId', (SELECT e.egreso_id FROM egr.egreso e WHERE e.origen = 'COMPRA' AND e.origen_id = c.compra_id),
               'lineas', inv.fn_compra_lineas_json(c.compra_id))
    FROM inv.compra c
    WHERE c.compra_id = p_id
$$;

-- INV-02 · CREAR. p_lineas: [{"articulo_id": 3, "cantidad": 10, "total": 125.50}] (total de la línea, ISV incluido).
CREATE FUNCTION inv.fn_compra_registrar(
    p_sucursal_id       integer,
    p_proveedor_id      integer,
    p_numero_factura    varchar,
    p_fecha             date,
    p_lineas            jsonb,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_hoy         date := cfg.fn_ahora()::date;
    v_factura     varchar := nullif(btrim(p_numero_factura), '');
    v_articulos   integer[] := '{}';
    v_cantidades  integer[] := '{}';
    v_totales     numeric[] := '{}';
    v_linea       jsonb;
    v_valor       numeric;
    v_total_linea numeric;
    v_articulo_id integer;
    v_n           integer := 0;
    v_prefijo     text;
    v_proveedor   cat.proveedor;
    v_a           cat.articulo;
    v_existencia  integer;
    v_costo_nuevo numeric;
    v_costo_linea numeric;
    v_total       numeric := 0;
    v_id          integer;
    i             integer;
BEGIN
    -- Validaciones sin bloqueos
    IF p_proveedor_id IS NULL THEN
        PERFORM cfg.fn_error('51516', 'Elija el proveedor.');
    END IF;
    IF v_factura IS NULL OR length(v_factura) > 30 THEN
        PERFORM cfg.fn_error('51517', 'Escriba el número de factura del proveedor (hasta 30 caracteres).');
    END IF;
    IF p_fecha IS NULL THEN
        PERFORM cfg.fn_error('51518', 'Indique la fecha de la factura.');
    END IF;
    IF p_fecha > v_hoy THEN
        PERFORM cfg.fn_error('51518', 'La fecha de la factura no puede ser futura.');
    END IF;
    IF p_lineas IS NULL OR jsonb_typeof(p_lineas) <> 'array' OR jsonb_array_length(p_lineas) = 0 THEN
        PERFORM cfg.fn_error('51519', 'La compra debe tener al menos un artículo.');
    END IF;
    IF jsonb_array_length(p_lineas) > 500 THEN
        PERFORM cfg.fn_error('51523', 'Una compra admite hasta 500 artículos.');
    END IF;

    FOR v_linea IN SELECT value FROM jsonb_array_elements(p_lineas) LOOP
        v_n := v_n + 1;
        v_prefijo := 'Línea ' || v_n || ': ';
        IF jsonb_typeof(v_linea) <> 'object' THEN
            PERFORM cfg.fn_error('51519', v_prefijo || 'formato no válido.');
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
            PERFORM cfg.fn_error('51522', v_prefijo || 'el artículo ya está en otra línea de la compra.');
        END IF;
        BEGIN
            v_valor := nullif(btrim(v_linea ->> 'cantidad'), '')::numeric;
        EXCEPTION WHEN invalid_text_representation THEN
            v_valor := NULL;
        END;
        IF v_valor IS NULL OR v_valor <> trunc(v_valor) OR v_valor < 1 OR v_valor > 999999 THEN
            PERFORM cfg.fn_error('51520', v_prefijo || 'la cantidad debe ser un número entero de 1 a 999999.');
        END IF;
        BEGIN
            v_total_linea := nullif(btrim(v_linea ->> 'total'), '')::numeric;
        EXCEPTION WHEN invalid_text_representation THEN
            v_total_linea := NULL;
        END;
        IF v_total_linea IS NULL OR v_total_linea < 0 OR v_total_linea <> round(v_total_linea, 2)
           OR v_total_linea > 99999999.99 THEN
            PERFORM cfg.fn_error('51521', v_prefijo || 'el total de la línea debe ser un monto de 0 o más, con hasta '
                || '2 decimales y hasta 99999999.99.');
        END IF;
        v_articulos := v_articulos || v_articulo_id;
        v_cantidades := v_cantidades || v_valor::integer;
        v_totales := v_totales || v_total_linea;
        v_total := v_total + v_total_linea;
    END LOOP;

    -- 1) Mes abierto: el de la factura y el de hoy (los movimientos llevan la hora de registro)
    PERFORM cfg.fn_periodo_verificar_abierto(p_fecha);
    IF date_trunc('month', p_fecha) <> date_trunc('month', v_hoy) THEN
        PERFORM cfg.fn_periodo_verificar_abierto(v_hoy);
    END IF;

    -- 2) Sucursal activa y proveedor activo (FOR SHARE: no se desactiva mientras tanto)
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);
    SELECT * INTO v_proveedor FROM cat.proveedor p WHERE p.proveedor_id = p_proveedor_id FOR SHARE;
    IF NOT FOUND OR NOT v_proveedor.activo THEN
        PERFORM cfg.fn_error('51516', 'El proveedor no existe o está inactivo.');
    END IF;

    -- 8) Proveedor + factura: candado del par, y luego no debe haber otra compra vigente con él
    PERFORM pg_advisory_xact_lock(hashtext('inv.compra'), hashtext(p_proveedor_id || ':' || upper(v_factura)));
    IF EXISTS (SELECT 1 FROM inv.compra c
               WHERE c.proveedor_id = p_proveedor_id AND upper(c.numero_factura) = upper(v_factura)
                 AND c.estado = 'VIGENTE') THEN
        PERFORM cfg.fn_error('51524', 'Ya hay una compra vigente de ' || v_proveedor.nombre || ' con la factura '
            || v_factura || '.');
    END IF;

    -- 9) Artículos FOR NO KEY UPDATE (la compra cambia su costo global; ninguna otra operación mueve su
    --    existencia en ninguna sucursal mientras tanto) y existencias de la sucursal FOR UPDATE
    PERFORM 1 FROM cat.articulo a WHERE a.articulo_id = ANY (v_articulos) ORDER BY a.articulo_id FOR NO KEY UPDATE;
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

    INSERT INTO inv.compra (sucursal_id, proveedor_id, numero_factura, fecha, total, usuario_creacion_id)
    VALUES (p_sucursal_id, p_proveedor_id, v_factura, p_fecha, v_total, p_usuario_accion_id)
    RETURNING compra_id INTO v_id;

    FOR i IN 1 .. cardinality(v_articulos) LOOP
        SELECT * INTO v_a FROM cat.articulo a WHERE a.articulo_id = v_articulos[i];
        SELECT coalesce(sum(e.cantidad), 0) INTO v_existencia FROM inv.existencia e WHERE e.articulo_id = v_articulos[i];
        v_costo_linea := round(v_totales[i] / v_cantidades[i], 6);
        v_costo_nuevo := inv.fn_costo_promedio_calcular(v_existencia, v_a.costo_promedio, v_cantidades[i], v_totales[i]);

        INSERT INTO inv.compra_linea (compra_id, orden, articulo_id, cantidad, total, costo_unitario,
                                      costo_promedio_anterior, costo_promedio_nuevo)
        VALUES (v_id, i, v_articulos[i], v_cantidades[i], v_totales[i], v_costo_linea, v_a.costo_promedio, v_costo_nuevo);
        PERFORM inv.fn_movimiento_aplicar(p_sucursal_id, v_articulos[i], 'COMPRA', v_cantidades[i], v_costo_linea,
                                          'inv.compra', v_id, p_usuario_accion_id);
        UPDATE cat.articulo SET costo_promedio = v_costo_nuevo WHERE articulo_id = v_articulos[i];
    END LOOP;

    -- 10) Egreso "Compras de insumos" con la fecha de la factura (sin egreso si el total es 0)
    IF v_total > 0 THEN
        INSERT INTO egr.egreso (sucursal_id, origen, origen_id, categoria_gasto_id, fecha, proveedor_id, numero_documento,
                                descripcion, monto, usuario_creacion_id)
        VALUES (p_sucursal_id, 'COMPRA', v_id,
                (SELECT g.categoria_gasto_id FROM cat.categoria_gasto g WHERE g.codigo = 'COMPRAS'),
                p_fecha, p_proveedor_id, v_factura,
                'Compra · ' || v_proveedor.nombre || ' · Fact. ' || v_factura, v_total, p_usuario_accion_id);
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'INV-02', 'CREAR', 'inv.compra', v_id,
        jsonb_build_object('antes', NULL, 'despues', inv.fn_compra_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- INV-02 · ANULAR con motivo, solo desde la sucursal de la compra. Exige existencia suficiente de cada
-- línea en esa sucursal (51512), saca lo que entró (ANULA_COMPRA, al costo de la línea) y anula el egreso.
-- El costo promedio NO se revierte (decisión provisional del usuario).
CREATE FUNCTION inv.fn_compra_anular(p_sucursal_id integer, p_id integer, p_motivo varchar, p_usuario_accion_id integer,
                                     p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_hoy       date := cfg.fn_ahora()::date;
    v_motivo    varchar := nullif(btrim(p_motivo), '');
    v_fecha     date;
    v_estado    varchar;
    v_articulos integer[];
    v_antes     jsonb;
    v_l         record;
BEGIN
    SELECT c.fecha INTO v_fecha FROM inv.compra c WHERE c.compra_id = p_id AND c.sucursal_id = p_sucursal_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51525', 'La compra no existe en esta sucursal.', 'NO_ENCONTRADO');
    END IF;
    IF v_motivo IS NULL OR length(v_motivo) > 500 THEN
        PERFORM cfg.fn_error('51527', 'El motivo de la anulación es obligatorio (hasta 500 caracteres).');
    END IF;

    -- 1) Mes abierto: el de la compra y el de hoy
    PERFORM cfg.fn_periodo_verificar_abierto(v_fecha);
    IF date_trunc('month', v_fecha) <> date_trunc('month', v_hoy) THEN
        PERFORM cfg.fn_periodo_verificar_abierto(v_hoy);
    END IF;

    -- 2) Sucursal activa; 8) la compra
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);
    SELECT c.estado INTO v_estado FROM inv.compra c WHERE c.compra_id = p_id FOR UPDATE;
    IF v_estado = 'ANULADA' THEN
        PERFORM cfg.fn_error('51526', 'La compra ya está anulada.');
    END IF;

    -- 9) Artículos FOR SHARE y existencias FOR UPDATE, por articulo_id
    SELECT array_agg(l.articulo_id ORDER BY l.articulo_id) INTO v_articulos FROM inv.compra_linea l WHERE l.compra_id = p_id;
    PERFORM 1 FROM cat.articulo a WHERE a.articulo_id = ANY (v_articulos) ORDER BY a.articulo_id FOR SHARE;
    PERFORM inv.fn_existencias_bloquear(p_sucursal_id, v_articulos);

    v_antes := inv.fn_compra_json(p_id);
    FOR v_l IN SELECT l.articulo_id, l.cantidad, l.costo_unitario FROM inv.compra_linea l
               WHERE l.compra_id = p_id ORDER BY l.orden LOOP
        PERFORM inv.fn_movimiento_aplicar(p_sucursal_id, v_l.articulo_id, 'ANULA_COMPRA', -v_l.cantidad, v_l.costo_unitario,
                                          'inv.compra', p_id, p_usuario_accion_id);
    END LOOP;

    UPDATE inv.compra
       SET estado = 'ANULADA', motivo_anulacion = v_motivo, fecha_anulacion = cfg.fn_ahora(),
           usuario_anulacion_id = p_usuario_accion_id
     WHERE compra_id = p_id;

    -- 10) Su egreso
    PERFORM 1 FROM egr.egreso e WHERE e.origen = 'COMPRA' AND e.origen_id = p_id FOR UPDATE;
    UPDATE egr.egreso
       SET estado = 'ANULADO', motivo_anulacion = v_motivo, fecha_anulacion = cfg.fn_ahora(),
           usuario_anulacion_id = p_usuario_accion_id
     WHERE origen = 'COMPRA' AND origen_id = p_id AND estado = 'VIGENTE';

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'INV-02', 'ANULAR', 'inv.compra', p_id,
        jsonb_build_object('antes', v_antes, 'despues', inv.fn_compra_json(p_id)), p_direccion_ip);
END
$$;

-- Compras de una sucursal (o una, con p_id, solo si es de esa sucursal), de la factura más reciente a la más antigua.
-- p_factura busca dentro del número de factura; p_estado: VIGENTE | ANULADA | NULL.
CREATE FUNCTION inv.fn_compra_listar(p_sucursal_id integer, p_desde date, p_hasta date, p_proveedor_id integer,
                                     p_factura varchar, p_estado varchar, p_limite integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    compra_id          integer,
    fecha              date,
    proveedor_id       integer,
    proveedor_nombre   varchar,
    proveedor_rtn      varchar,
    numero_factura     varchar,
    total              numeric,
    estado             varchar,
    lineas             bigint,
    unidades           bigint,
    motivo_anulacion   varchar,
    fecha_anulacion    timestamp,
    usuario_anulacion  varchar,
    usuario_nombre     varchar,
    fecha_creacion     timestamp,
    egreso_id          integer,
    egreso_estado      varchar,
    total_filas        bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT c.compra_id, c.fecha, c.proveedor_id, p.nombre, p.rtn::varchar, c.numero_factura, c.total, c.estado,
           l.lineas, l.unidades, c.motivo_anulacion, c.fecha_anulacion::timestamp, ua.nombre_completo,
           u.nombre_completo, c.fecha_creacion::timestamp, e.egreso_id, e.estado, count(*) OVER ()
    FROM inv.compra c
    JOIN cat.proveedor p ON p.proveedor_id = c.proveedor_id
    JOIN seg.usuario u ON u.usuario_id = c.usuario_creacion_id
    LEFT JOIN seg.usuario ua ON ua.usuario_id = c.usuario_anulacion_id
    LEFT JOIN egr.egreso e ON e.origen = 'COMPRA' AND e.origen_id = c.compra_id
    CROSS JOIN LATERAL (
        SELECT count(*) AS lineas, coalesce(sum(x.cantidad), 0) AS unidades
        FROM inv.compra_linea x WHERE x.compra_id = c.compra_id) l
    WHERE c.sucursal_id = p_sucursal_id
      AND ((p_id IS NOT NULL AND c.compra_id = p_id)
           OR (p_id IS NULL AND (p_desde IS NULL OR c.fecha >= p_desde)
                            AND (p_hasta IS NULL OR c.fecha <= p_hasta)
                            AND (p_proveedor_id IS NULL OR c.proveedor_id = p_proveedor_id)
                            AND cfg.fn_texto_contiene(c.numero_factura, p_factura)
                            AND (p_estado IS NULL OR c.estado = p_estado)))
    ORDER BY c.fecha DESC, c.compra_id DESC
    LIMIT p_limite
$$;

-- Líneas de una compra con el artículo, los costos y la existencia que dejó cada una al entrar.
CREATE FUNCTION inv.fn_compra_lineas(p_compra_id integer)
RETURNS TABLE (
    orden                   smallint,
    articulo_id             integer,
    codigo                  varchar,
    nombre                  varchar,
    presentacion            varchar,
    cantidad                integer,
    total                   numeric,
    costo_unitario          numeric,
    costo_promedio_anterior numeric,
    costo_promedio_nuevo    numeric,
    existencia_resultante   integer
)
LANGUAGE sql
STABLE
AS $$
    SELECT l.orden, l.articulo_id, ar.codigo, ar.nombre, ar.presentacion, l.cantidad, l.total, l.costo_unitario,
           l.costo_promedio_anterior, l.costo_promedio_nuevo, m.existencia_resultante
    FROM inv.compra_linea l
    JOIN cat.articulo ar ON ar.articulo_id = l.articulo_id
    LEFT JOIN inv.movimiento m ON m.origen_tabla = 'inv.compra' AND m.origen_id = l.compra_id
                              AND m.articulo_id = l.articulo_id AND m.tipo = 'COMPRA'
    WHERE l.compra_id = p_compra_id
    ORDER BY l.orden
$$;

-- ---------- Pantalla construida en la Fase 5B ----------
UPDATE seg.pantalla SET habilitada = true WHERE codigo = 'INV-02';
