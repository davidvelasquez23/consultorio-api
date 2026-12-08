-- V035: Fase 6A. Facturación: documentos (factura SAR y recibo interno), emisión (FAC-01) y datos de la hoja
-- matricial (FAC-02). Especificación §4.7, §5, §6 y §7; decisiones del usuario de la Fase 6 (progreso.md).
--
-- Reglas:
--   - El correlativo (SAR o del recibo) se asigna aquí, dentro de la transacción de emisión, sobre la fila
--     bloqueada: sin duplicados ni saltos. La factura usa el CAI activo de la sucursal de la sesión y suma 1
--     a cfg.cai.facturas_emitidas en la misma transacción. No se emite con el CAI vencido o el rango agotado.
--   - El recibo tiene su propia serie (cfg.tipo_documento) y nunca consume números SAR. Requiere RECIBO.
--   - Precios del catálogo, sin ISV (el cliente no los envía). Descuento en monto por línea, antes del ISV.
--     ISV por servicio o artículo; totales exento, gravado 15 y 18, ISV 15 y 18. El ISV se redondea una vez por
--     tasa sobre la suma gravada (decisión 4, provisional: pendiente con el contador, especificación §9).
--   - Recibo con RECIBO_CALCULA_ISV = NO: todo exento, sin ISV (decisión 5).
--   - Total 0: no se emite (decisión 2, pendiente con el contador). Pagos = total exactamente.
--   - Sin existencia: FACTURAR_SIN_STOCK = ADVERTIR → 409 CONFIRMAR:SIN_STOCK, y al confirmar se exige el
--     permiso SIN_STOCK; BLOQUEAR → rechazo. Vale también para las líneas no cobradas (decisión 3).
--   - Líneas no cobradas (solo artículos, sin descuento): no suman al total, descuentan inventario (CONSUMO) y
--     generan un egreso al costo promedio: uno por documento, origen DOCUMENTO, "Consumo de insumos"
--     (decisión 1). Costo 0: sin egreso.
--   - Atención opcional: si viene, el paciente y el médico salen de ella (decisión 9). Si se elimina el
--     historial clínico, el documento se conserva y pierde el enlace (ON DELETE SET NULL).
--   - CAJA_OBLIGATORIA = SI: se rechaza mientras no exista la caja (Fase 9, decisión 12). caja_sesion_id
--     queda nulo, listo para ligarse a la sesión de caja en la Fase 9.
--   - El documento emitido no se edita ni se borra: solo pasará de VIGENTE a ANULADO (Fase 6B).
--
-- Orden de bloqueos: mes abierto (1) → sucursal (2) → atención, paciente, médico y formas de pago (FOR SHARE /
-- FOR KEY SHARE) → tipo de documento (4: FOR UPDATE en el recibo, FOR SHARE en la factura) → CAI (5, FOR
-- UPDATE) → artículos FOR SHARE y existencias FOR UPDATE, por articulo_id (9) → egreso (10).
-- Errores 51601–51630.

-- ---------- Tablas ----------
CREATE TABLE fac.documento (
    documento_id         integer       GENERATED ALWAYS AS IDENTITY,
    sucursal_id          integer       NOT NULL,
    tipo                 varchar(10)   NOT NULL,
    tipo_documento_id    integer       NOT NULL,
    cai_id               integer,
    numero               integer       NOT NULL,
    numero_documento     varchar(25)   NOT NULL,
    fecha                timestamp(0)  NOT NULL DEFAULT cfg.fn_ahora(),
    paciente_id          integer,
    cliente_nombre       varchar(150)  NOT NULL,
    cliente_rtn          char(14),
    medico_id            integer,
    atencion_id          integer,
    calcula_isv          boolean       NOT NULL,
    porcentaje_isv_15    numeric(5,2)  NOT NULL,
    porcentaje_isv_18    numeric(5,2)  NOT NULL,
    subtotal             numeric(14,2) NOT NULL,
    descuento            numeric(14,2) NOT NULL,
    exento               numeric(14,2) NOT NULL,
    gravado_15           numeric(14,2) NOT NULL,
    gravado_18           numeric(14,2) NOT NULL,
    isv_15               numeric(14,2) NOT NULL,
    isv_18               numeric(14,2) NOT NULL,
    total                numeric(14,2) NOT NULL,
    sin_stock            boolean       NOT NULL DEFAULT false,
    caja_sesion_id       integer,
    estado               varchar(10)   NOT NULL DEFAULT 'VIGENTE',
    motivo_anulacion     varchar(500),
    fecha_anulacion      timestamp(0),
    usuario_anulacion_id integer,
    usuario_creacion_id  integer       NOT NULL,
    CONSTRAINT pk_documento PRIMARY KEY (documento_id),
    CONSTRAINT fk_documento_sucursal_id FOREIGN KEY (sucursal_id) REFERENCES cfg.sucursal (sucursal_id),
    CONSTRAINT fk_documento_tipo_documento_id FOREIGN KEY (tipo_documento_id) REFERENCES cfg.tipo_documento (tipo_documento_id),
    CONSTRAINT fk_documento_cai_id FOREIGN KEY (cai_id) REFERENCES cfg.cai (cai_id),
    CONSTRAINT fk_documento_paciente_id FOREIGN KEY (paciente_id) REFERENCES pac.paciente (paciente_id),
    CONSTRAINT fk_documento_medico_id FOREIGN KEY (medico_id) REFERENCES cat.medico (medico_id),
    CONSTRAINT fk_documento_atencion_id FOREIGN KEY (atencion_id) REFERENCES cli.atencion (atencion_id) ON DELETE SET NULL,
    CONSTRAINT fk_documento_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_documento_usuario_anulacion_id FOREIGN KEY (usuario_anulacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_documento_tipo CHECK (tipo IN ('FACTURA', 'RECIBO')),
    CONSTRAINT ck_documento_cai CHECK ((tipo = 'FACTURA') = (cai_id IS NOT NULL)),
    CONSTRAINT ck_documento_calcula_isv CHECK (tipo = 'RECIBO' OR calcula_isv),
    CONSTRAINT ck_documento_numero CHECK (numero >= 1),
    CONSTRAINT ck_documento_cliente_nombre CHECK (btrim(cliente_nombre) <> ''),
    CONSTRAINT ck_documento_cliente_rtn CHECK (cliente_rtn ~ '^[0-9]{14}$'),
    CONSTRAINT ck_documento_montos CHECK (subtotal >= 0 AND descuento >= 0 AND exento >= 0 AND gravado_15 >= 0
        AND gravado_18 >= 0 AND isv_15 >= 0 AND isv_18 >= 0 AND total > 0),
    CONSTRAINT ck_documento_total CHECK (total = exento + gravado_15 + gravado_18 + isv_15 + isv_18
        AND exento + gravado_15 + gravado_18 = subtotal - descuento),
    CONSTRAINT ck_documento_estado CHECK (estado IN ('VIGENTE', 'ANULADO')),
    CONSTRAINT ck_documento_anulacion CHECK (
        (estado = 'VIGENTE' AND motivo_anulacion IS NULL AND fecha_anulacion IS NULL AND usuario_anulacion_id IS NULL)
        OR (estado = 'ANULADO' AND motivo_anulacion IS NOT NULL AND fecha_anulacion IS NOT NULL
            AND usuario_anulacion_id IS NOT NULL))
);

-- Sin duplicados: un número por CAI (factura) y por serie (recibo). La función ya los asigna sobre la fila
-- bloqueada; los índices son la última barrera.
CREATE UNIQUE INDEX uq_documento_cai_numero ON fac.documento (cai_id, numero) WHERE cai_id IS NOT NULL;
CREATE UNIQUE INDEX uq_documento_recibo_numero ON fac.documento (tipo_documento_id, numero) WHERE cai_id IS NULL;
CREATE INDEX ix_documento_sucursal_fecha ON fac.documento (sucursal_id, fecha);
CREATE INDEX ix_documento_paciente ON fac.documento (paciente_id) WHERE paciente_id IS NOT NULL;
CREATE INDEX ix_documento_atencion ON fac.documento (atencion_id) WHERE atencion_id IS NOT NULL;

COMMENT ON TABLE fac.documento IS
    'Facturas SAR y recibos internos (FAC-01). Por sucursal. No se editan ni se borran: solo pasan de VIGENTE a '
    'ANULADO (Fase 6B). atencion_id se pierde (NULL) si se elimina el historial clínico. caja_sesion_id: Fase 9.';
COMMENT ON COLUMN fac.documento.subtotal IS 'Suma de cantidad × precio de las líneas cobradas, sin ISV ni descuento.';
COMMENT ON COLUMN fac.documento.calcula_isv IS 'false solo en un recibo con RECIBO_CALCULA_ISV = NO: todo va a exento.';
COMMENT ON COLUMN fac.documento.sin_stock IS 'Se emitió confirmando la falta de existencia (permiso SIN_STOCK).';
COMMENT ON COLUMN fac.documento.caja_sesion_id IS 'Sesión de caja del emisor (Fase 9). Nulo: sin caja.';

CREATE TABLE fac.documento_linea (
    documento_linea_id   bigint        GENERATED ALWAYS AS IDENTITY,
    documento_id         integer       NOT NULL,
    orden                smallint      NOT NULL,
    servicio_id          integer,
    articulo_id          integer,
    descripcion          varchar(250)  NOT NULL,
    cantidad             integer       NOT NULL,
    precio               numeric(14,2) NOT NULL,
    subtotal             numeric(14,2) NOT NULL,
    descuento            numeric(14,2) NOT NULL,
    importe              numeric(14,2) NOT NULL,
    impuesto_id          integer       NOT NULL,
    impuesto_codigo      varchar(10)   NOT NULL,
    impuesto_porcentaje  numeric(5,2)  NOT NULL,
    no_cobrado           boolean       NOT NULL,
    controla_inventario  boolean       NOT NULL,
    costo_unitario       numeric(18,6),
    CONSTRAINT pk_documento_linea PRIMARY KEY (documento_linea_id),
    CONSTRAINT uq_documento_linea_orden UNIQUE (documento_id, orden),
    CONSTRAINT fk_documento_linea_documento_id FOREIGN KEY (documento_id) REFERENCES fac.documento (documento_id),
    CONSTRAINT fk_documento_linea_servicio_id FOREIGN KEY (servicio_id) REFERENCES cat.servicio (servicio_id),
    CONSTRAINT fk_documento_linea_articulo_id FOREIGN KEY (articulo_id) REFERENCES cat.articulo (articulo_id),
    CONSTRAINT fk_documento_linea_impuesto_id FOREIGN KEY (impuesto_id) REFERENCES cat.impuesto (impuesto_id),
    CONSTRAINT ck_documento_linea_item CHECK ((servicio_id IS NULL) <> (articulo_id IS NULL)),
    CONSTRAINT ck_documento_linea_cantidad CHECK (cantidad BETWEEN 1 AND 9999),
    CONSTRAINT ck_documento_linea_precio CHECK (precio > 0 AND subtotal = round(cantidad * precio, 2)),
    CONSTRAINT ck_documento_linea_importe CHECK (descuento >= 0 AND descuento <= subtotal
        AND importe = CASE WHEN no_cobrado THEN 0 ELSE subtotal - descuento END),
    CONSTRAINT ck_documento_linea_no_cobrado CHECK (NOT no_cobrado OR (articulo_id IS NOT NULL AND descuento = 0)),
    CONSTRAINT ck_documento_linea_inventario CHECK (articulo_id IS NOT NULL OR NOT controla_inventario),
    CONSTRAINT ck_documento_linea_costo CHECK ((articulo_id IS NULL) = (costo_unitario IS NULL) AND coalesce(costo_unitario, 0) >= 0)
);

CREATE INDEX ix_documento_linea_documento ON fac.documento_linea (documento_id);

COMMENT ON TABLE fac.documento_linea IS
    'Líneas del documento: inmutables (51629). Precio del catálogo sin ISV, descuento en monto, impuesto con su '
    'código y porcentaje del momento. no_cobrado: importe 0, descuenta inventario (CONSUMO) y va al egreso al costo. '
    'controla_inventario y costo_unitario (costo promedio) son los del momento de emitir.';

CREATE TABLE fac.documento_pago (
    documento_pago_id    integer       GENERATED ALWAYS AS IDENTITY,
    documento_id         integer       NOT NULL,
    orden                smallint      NOT NULL,
    forma_pago_id        integer       NOT NULL,
    monto                numeric(14,2) NOT NULL,
    CONSTRAINT pk_documento_pago PRIMARY KEY (documento_pago_id),
    CONSTRAINT uq_documento_pago_forma UNIQUE (documento_id, forma_pago_id),
    CONSTRAINT fk_documento_pago_documento_id FOREIGN KEY (documento_id) REFERENCES fac.documento (documento_id),
    CONSTRAINT fk_documento_pago_forma_pago_id FOREIGN KEY (forma_pago_id) REFERENCES cat.forma_pago (forma_pago_id),
    CONSTRAINT ck_documento_pago_monto CHECK (monto > 0)
);

COMMENT ON TABLE fac.documento_pago IS 'Pagos del documento (una fila por forma de pago); suman el total. Inmutables (51629).';

-- ---------- Inmutabilidad ----------
-- Líneas y pagos: nunca cambian ni se borran. Encabezado: solo dos cambios permitidos:
--   - VIGENTE → ANULADO con sus datos de anulación (Fase 6B);
--   - atencion_id → NULL cuando la atención ya no existe: lo hace la FK (ON DELETE SET NULL) al eliminar el
--     historial clínico (cli.fn_historial_eliminar).
CREATE FUNCTION fac.fn_documento_proteger()
RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    v_anulacion text[] := ARRAY['estado', 'motivo_anulacion', 'fecha_anulacion', 'usuario_anulacion_id'];
BEGIN
    IF TG_TABLE_NAME = 'documento' AND TG_OP = 'UPDATE' THEN
        IF OLD.estado = 'VIGENTE' AND NEW.estado = 'ANULADO'
           AND (to_jsonb(NEW) - v_anulacion) = (to_jsonb(OLD) - v_anulacion) THEN
            RETURN NEW;
        END IF;
        IF OLD.atencion_id IS NOT NULL AND NEW.atencion_id IS NULL
           AND (to_jsonb(NEW) - 'atencion_id') = (to_jsonb(OLD) - 'atencion_id')
           AND NOT EXISTS (SELECT 1 FROM cli.atencion a WHERE a.atencion_id = OLD.atencion_id) THEN
            RETURN NEW;
        END IF;
    END IF;
    PERFORM cfg.fn_error('51629', 'Las facturas y los recibos no se modifican ni se borran; solo se anulan.');
    RETURN NULL;
END
$$;

CREATE TRIGGER tg_documento_proteger BEFORE UPDATE OR DELETE ON fac.documento
    FOR EACH ROW EXECUTE FUNCTION fac.fn_documento_proteger();
CREATE TRIGGER tg_documento_proteger_truncate BEFORE TRUNCATE ON fac.documento
    FOR EACH STATEMENT EXECUTE FUNCTION fac.fn_documento_proteger();
CREATE TRIGGER tg_documento_linea_proteger BEFORE UPDATE OR DELETE ON fac.documento_linea
    FOR EACH ROW EXECUTE FUNCTION fac.fn_documento_proteger();
CREATE TRIGGER tg_documento_linea_proteger_truncate BEFORE TRUNCATE ON fac.documento_linea
    FOR EACH STATEMENT EXECUTE FUNCTION fac.fn_documento_proteger();
CREATE TRIGGER tg_documento_pago_proteger BEFORE UPDATE OR DELETE ON fac.documento_pago
    FOR EACH ROW EXECUTE FUNCTION fac.fn_documento_proteger();
CREATE TRIGGER tg_documento_pago_proteger_truncate BEFORE TRUNCATE ON fac.documento_pago
    FOR EACH STATEMENT EXECUTE FUNCTION fac.fn_documento_proteger();

-- ---------- Ayudas ----------
-- Número de un objeto JSON; NULL si falta, es nulo o no es un número.
CREATE FUNCTION fac.fn_json_numero(p_objeto jsonb, p_clave text)
RETURNS numeric
LANGUAGE plpgsql
IMMUTABLE
AS $$
BEGIN
    IF jsonb_typeof(p_objeto -> p_clave) IN ('number', 'string') THEN
        RETURN nullif(btrim(p_objeto ->> p_clave), '')::numeric;
    END IF;
    RETURN NULL;
EXCEPTION WHEN invalid_text_representation OR numeric_value_out_of_range THEN
    RETURN NULL;
END
$$;

-- Nombre del documento para el kárdex, el egreso y la bitácora: "Factura 000-001-01-00000001", "Recibo RI-000001".
CREATE FUNCTION fac.fn_documento_nombre(p_tipo varchar, p_numero_documento varchar)
RETURNS varchar
LANGUAGE sql
IMMUTABLE
AS $$
    SELECT CASE p_tipo WHEN 'FACTURA' THEN 'Factura ' ELSE 'Recibo ' END || p_numero_documento
$$;

-- Documento de origen en el kárdex: ahora también facturas y recibos.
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
           END
$$;

-- Foto del documento para la bitácora (sin contenido clínico: solo ids).
CREATE FUNCTION fac.fn_documento_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
               'tipo', d.tipo, 'numero', d.numero_documento, 'sucursalId', d.sucursal_id, 'caiId', d.cai_id,
               'pacienteId', d.paciente_id, 'clienteNombre', d.cliente_nombre, 'clienteRtn', d.cliente_rtn,
               'medicoId', d.medico_id, 'atencionId', d.atencion_id, 'calculaIsv', d.calcula_isv,
               'subtotal', d.subtotal, 'descuento', d.descuento, 'exento', d.exento, 'gravado15', d.gravado_15,
               'gravado18', d.gravado_18, 'isv15', d.isv_15, 'isv18', d.isv_18, 'total', d.total,
               'sinStock', d.sin_stock, 'estado', d.estado, 'motivoAnulacion', d.motivo_anulacion,
               'egresoId', (SELECT e.egreso_id FROM egr.egreso e WHERE e.origen = 'DOCUMENTO' AND e.origen_id = d.documento_id),
               'lineas', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                                     'servicioId', l.servicio_id, 'articuloId', l.articulo_id, 'cantidad', l.cantidad,
                                     'precio', l.precio, 'descuento', l.descuento, 'importe', l.importe,
                                     'impuesto', l.impuesto_codigo, 'noCobrado', l.no_cobrado) ORDER BY l.orden), '[]'::jsonb)
                          FROM fac.documento_linea l WHERE l.documento_id = d.documento_id),
               'pagos', (SELECT coalesce(jsonb_agg(jsonb_build_object('formaPagoId', p.forma_pago_id, 'monto', p.monto)
                                                   ORDER BY p.orden), '[]'::jsonb)
                         FROM fac.documento_pago p WHERE p.documento_id = d.documento_id))
    FROM fac.documento d
    WHERE d.documento_id = p_id
$$;

-- ---------- FAC-01 · Emitir ----------
-- p_tipo: FACTURA | RECIBO.
-- p_lineas: [{"servicio_id": 1, "cantidad": 1, "descuento": 0}, {"articulo_id": 3, "cantidad": 2, "no_cobrado": true}]
-- p_pagos:  [{"forma_pago_id": 1, "monto": 250.00}]
-- p_confirmar_sin_stock: true cuando el usuario ya confirmó la falta de existencia (respuesta 409 anterior).
CREATE FUNCTION fac.fn_documento_emitir(
    p_sucursal_id         integer,
    p_tipo                varchar,
    p_paciente_id         integer,
    p_cliente_nombre      varchar,
    p_cliente_rtn         varchar,
    p_medico_id           integer,
    p_atencion_id         integer,
    p_lineas              jsonb,
    p_pagos               jsonb,
    p_confirmar_sin_stock boolean,
    p_usuario_accion_id   integer,
    p_direccion_ip        varchar
)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_hoy          date := cfg.fn_ahora()::date;
    v_tipo         varchar := upper(btrim(coalesce(p_tipo, '')));
    v_nombre       varchar := nullif(regexp_replace(btrim(coalesce(p_cliente_nombre, '')), '\s+', ' ', 'g'), '');
    v_rtn          varchar := nullif(btrim(coalesce(p_cliente_rtn, '')), '');
    v_paciente_id  integer := p_paciente_id;
    v_medico_id    integer := p_medico_id;
    v_rol_id       integer;
    v_calcula_isv  boolean;
    v_sin_stock    boolean := false;
    v_param_stock  varchar;
    -- Líneas (una posición por línea, en el orden recibido)
    v_serv         integer[] := '{}';
    v_art          integer[] := '{}';
    v_cant         integer[] := '{}';
    v_desc         numeric[] := '{}';
    v_nocob        boolean[] := '{}';
    v_claves       text[] := '{}';
    v_articulos    integer[] := '{}';
    -- Pagos
    v_formas       integer[] := '{}';
    v_montos       numeric[] := '{}';
    v_suma_pagos   numeric := 0;
    -- Cálculo
    v_descripcion  varchar[] := '{}';
    v_precio       numeric[] := '{}';
    v_subtotal_l   numeric[] := '{}';
    v_importe      numeric[] := '{}';
    v_imp_id       integer[] := '{}';
    v_imp_codigo   varchar[] := '{}';
    v_imp_pct      numeric[] := '{}';
    v_controla     boolean[] := '{}';
    v_costo        numeric[] := '{}';
    v_p15          numeric;
    v_p18          numeric;
    v_subtotal     numeric := 0;
    v_descuento    numeric := 0;
    v_exento       numeric := 0;
    v_gravado_15   numeric := 0;
    v_gravado_18   numeric := 0;
    v_isv_15       numeric;
    v_isv_18       numeric;
    v_total        numeric;
    v_costo_egreso numeric := 0;
    -- Correlativo
    v_td           cfg.tipo_documento;
    v_cai          cfg.cai;
    v_numero       integer;
    v_numero_doc   varchar;
    -- Trabajo
    v_linea        jsonb;
    v_valor        numeric;
    v_id_s         integer;
    v_id_a         integer;
    v_texto        text;
    v_nc           boolean;
    v_prefijo      text;
    v_n            integer := 0;
    v_s            record;
    v_a            record;
    v_faltan       text;
    v_id           integer;
    i              integer;
BEGIN
    -- ---- Validaciones sin bloqueos ----
    IF v_tipo NOT IN ('FACTURA', 'RECIBO') THEN
        PERFORM cfg.fn_error('51601', 'Elija si emite una factura o un recibo interno.');
    END IF;
    IF v_nombre IS NULL OR length(v_nombre) > 150 THEN
        PERFORM cfg.fn_error('51603', 'Escriba el nombre del cliente (por ejemplo, Consumidor final), hasta 150 caracteres.');
    END IF;
    IF v_rtn IS NOT NULL AND v_rtn !~ '^[0-9]{14}$' THEN
        PERFORM cfg.fn_error('51604', 'El RTN del cliente debe tener 14 dígitos, sin guiones.');
    END IF;

    SELECT u.rol_id INTO v_rol_id FROM seg.usuario u WHERE u.usuario_id = p_usuario_accion_id;
    IF v_tipo = 'RECIBO' AND NOT seg.fn_permiso_tiene(v_rol_id, 'FAC-01', 'RECIBO') THEN
        PERFORM cfg.fn_error('51602', 'No tiene permiso para emitir recibos internos.', 'NO_AUTORIZADO');
    END IF;
    IF cfg.fn_parametro_valor('CAJA_OBLIGATORIA') = 'SI' THEN
        PERFORM cfg.fn_error('51605', 'La caja es obligatoria (CAJA_OBLIGATORIA = SI) y todavía no está disponible: '
            || 'no se pueden emitir documentos sin una caja abierta.');
    END IF;
    v_calcula_isv := v_tipo = 'FACTURA' OR cfg.fn_parametro_valor('RECIBO_CALCULA_ISV') = 'SI';
    v_param_stock := cfg.fn_parametro_valor('FACTURAR_SIN_STOCK');

    IF p_lineas IS NULL OR jsonb_typeof(p_lineas) <> 'array' OR jsonb_array_length(p_lineas) = 0 THEN
        PERFORM cfg.fn_error('51606', 'Agregue al menos un servicio o artículo.');
    END IF;
    IF jsonb_array_length(p_lineas) > 100 THEN
        PERFORM cfg.fn_error('51606', 'Un documento admite hasta 100 líneas.');
    END IF;

    FOR v_linea IN SELECT value FROM jsonb_array_elements(p_lineas) LOOP
        v_n := v_n + 1;
        v_prefijo := 'Línea ' || v_n || ': ';
        IF jsonb_typeof(v_linea) <> 'object' THEN
            PERFORM cfg.fn_error('51606', v_prefijo || 'formato no válido.');
        END IF;
        v_valor := fac.fn_json_numero(v_linea, 'servicio_id');
        v_id_s := CASE WHEN v_valor = trunc(v_valor) AND v_valor BETWEEN 1 AND 2147483647 THEN v_valor::integer END;
        v_valor := fac.fn_json_numero(v_linea, 'articulo_id');
        v_id_a := CASE WHEN v_valor = trunc(v_valor) AND v_valor BETWEEN 1 AND 2147483647 THEN v_valor::integer END;
        IF (v_id_s IS NULL) = (v_id_a IS NULL) THEN
            PERFORM cfg.fn_error('51607', v_prefijo || 'elija un servicio o un artículo.');
        END IF;

        v_valor := fac.fn_json_numero(v_linea, 'cantidad');
        IF v_valor IS NULL OR v_valor <> trunc(v_valor) OR v_valor < 1 OR v_valor > 9999 THEN
            PERFORM cfg.fn_error('51608', v_prefijo || 'la cantidad debe ser un número entero de 1 a 9999.');
        END IF;
        v_cant := v_cant || v_valor::integer;

        IF jsonb_typeof(v_linea -> 'descuento') IS NULL OR jsonb_typeof(v_linea -> 'descuento') = 'null' THEN
            v_valor := 0;
        ELSE
            v_valor := fac.fn_json_numero(v_linea, 'descuento');
            IF v_valor IS NULL OR v_valor < 0 OR v_valor <> round(v_valor, 2) OR v_valor > 99999999.99 THEN
                PERFORM cfg.fn_error('51609', v_prefijo || 'el descuento debe ser un monto de 0 o más, con hasta 2 decimales.');
            END IF;
        END IF;
        v_desc := v_desc || v_valor;

        v_texto := v_linea ->> 'no_cobrado';
        IF v_texto IS NOT NULL AND v_texto NOT IN ('true', 'false') THEN
            PERFORM cfg.fn_error('51610', v_prefijo || 'el valor de "no cobrado" no es válido.');
        END IF;
        v_nc := coalesce(v_texto = 'true', false);
        IF v_nc AND v_id_a IS NULL THEN
            PERFORM cfg.fn_error('51610', v_prefijo || 'solo los artículos pueden ir como no cobrados.');
        END IF;
        IF v_nc AND v_valor > 0 THEN
            PERFORM cfg.fn_error('51610', v_prefijo || 'una línea no cobrada no lleva descuento.');
        END IF;

        v_texto := CASE WHEN v_id_s IS NOT NULL THEN 'S' || v_id_s ELSE 'A' || v_id_a || CASE WHEN v_nc THEN 'N' ELSE 'C' END END;
        IF v_texto = ANY (v_claves) THEN
            PERFORM cfg.fn_error('51611', v_prefijo || CASE WHEN v_id_s IS NOT NULL THEN 'el servicio' ELSE 'el artículo' END
                || ' ya está en otra línea: aumente la cantidad de esa línea.');
        END IF;
        v_claves := v_claves || v_texto;
        v_serv := v_serv || v_id_s;
        v_art := v_art || v_id_a;
        v_nocob := v_nocob || v_nc;
        IF v_id_a IS NOT NULL AND NOT v_id_a = ANY (v_articulos) THEN
            v_articulos := v_articulos || v_id_a;
        END IF;
    END LOOP;

    IF p_pagos IS NULL OR jsonb_typeof(p_pagos) <> 'array' THEN
        PERFORM cfg.fn_error('51612', 'Los pagos no tienen el formato esperado.');
    END IF;
    v_n := 0;
    FOR v_linea IN SELECT value FROM jsonb_array_elements(p_pagos) LOOP
        v_n := v_n + 1;
        v_prefijo := 'Pago ' || v_n || ': ';
        IF jsonb_typeof(v_linea) <> 'object' THEN
            PERFORM cfg.fn_error('51612', v_prefijo || 'formato no válido.');
        END IF;
        v_valor := fac.fn_json_numero(v_linea, 'forma_pago_id');
        IF v_valor IS NULL OR v_valor <> trunc(v_valor) OR v_valor < 1 OR v_valor > 2147483647 THEN
            PERFORM cfg.fn_error('51612', v_prefijo || 'elija la forma de pago.');
        END IF;
        IF v_valor::integer = ANY (v_formas) THEN
            PERFORM cfg.fn_error('51612', v_prefijo || 'la forma de pago ya está en otra fila.');
        END IF;
        v_formas := v_formas || v_valor::integer;
        v_valor := fac.fn_json_numero(v_linea, 'monto');
        IF v_valor IS NULL OR v_valor <= 0 OR v_valor <> round(v_valor, 2) OR v_valor > 99999999.99 THEN
            PERFORM cfg.fn_error('51613', v_prefijo || 'el monto debe ser mayor que 0, con hasta 2 decimales.');
        END IF;
        v_montos := v_montos || v_valor;
        v_suma_pagos := v_suma_pagos + v_valor;
    END LOOP;

    -- ---- 1) Mes abierto (la fecha del documento es hoy) y 2) sucursal activa ----
    PERFORM cfg.fn_periodo_verificar_abierto(v_hoy);
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);

    -- ---- Atención, paciente, médico y formas de pago (no se borran ni se desactivan mientras tanto) ----
    IF p_atencion_id IS NOT NULL THEN
        SELECT a.paciente_id, a.medico_id INTO v_s FROM cli.atencion a WHERE a.atencion_id = p_atencion_id FOR KEY SHARE;
        IF NOT FOUND THEN
            PERFORM cfg.fn_error('51614', 'La atención no existe.', 'NO_ENCONTRADO');
        END IF;
        IF p_paciente_id IS NOT NULL AND p_paciente_id <> v_s.paciente_id THEN
            PERFORM cfg.fn_error('51614', 'La atención es de otro paciente.');
        END IF;
        IF p_medico_id IS NOT NULL AND p_medico_id <> v_s.medico_id THEN
            PERFORM cfg.fn_error('51615', 'La atención es de otro médico: el documento queda a nombre del médico que atendió.');
        END IF;
        v_paciente_id := v_s.paciente_id;
        v_medico_id := v_s.medico_id;
    ELSIF v_medico_id IS NOT NULL THEN
        SELECT m.activo INTO v_s FROM cat.medico m WHERE m.medico_id = v_medico_id FOR SHARE;
        IF NOT FOUND OR NOT v_s.activo THEN
            PERFORM cfg.fn_error('51615', 'El médico no existe o está inactivo.');
        END IF;
    END IF;
    IF v_paciente_id IS NOT NULL THEN
        PERFORM 1 FROM pac.paciente p WHERE p.paciente_id = v_paciente_id FOR KEY SHARE;
        IF NOT FOUND THEN
            PERFORM cfg.fn_error('51616', 'El paciente no existe.', 'NO_ENCONTRADO');
        END IF;
    END IF;
    PERFORM 1 FROM cat.forma_pago f WHERE f.forma_pago_id = ANY (v_formas) ORDER BY f.forma_pago_id FOR SHARE;
    FOR i IN 1 .. coalesce(cardinality(v_formas), 0) LOOP
        IF NOT EXISTS (SELECT 1 FROM cat.forma_pago f WHERE f.forma_pago_id = v_formas[i] AND f.activo) THEN
            PERFORM cfg.fn_error('51617', 'Pago ' || i || ': la forma de pago no existe o está inactiva.');
        END IF;
    END LOOP;

    -- ---- 4) Tipo de documento y 5) CAI ----
    IF v_tipo = 'RECIBO' THEN
        SELECT * INTO v_td FROM cfg.tipo_documento t WHERE t.codigo = 'RECIBO' FOR UPDATE;
        IF v_td.numero_siguiente > 999999 THEN
            PERFORM cfg.fn_error('51621', 'La serie de recibos internos llegó a su último número (999999).');
        END IF;
        v_numero := v_td.numero_siguiente;
        v_numero_doc := cfg.fn_numero_recibo(v_td.prefijo, v_numero);
    ELSE
        -- FOR SHARE: registrar un CAI nuevo (que toma el tipo FOR UPDATE) espera a las emisiones en curso.
        SELECT * INTO v_td FROM cfg.tipo_documento t WHERE t.codigo = 'FACTURA' FOR SHARE;
        SELECT * INTO v_cai FROM cfg.cai c
        WHERE c.sucursal_id = p_sucursal_id AND c.tipo_documento_id = v_td.tipo_documento_id AND c.activo
        FOR UPDATE;
        IF NOT FOUND THEN
            PERFORM cfg.fn_error('51618', 'Esta sucursal no tiene un CAI activo: solo se pueden emitir recibos internos.');
        END IF;
        IF v_cai.fecha_limite < v_hoy THEN
            PERFORM cfg.fn_error('51619', 'El CAI venció el ' || to_char(v_cai.fecha_limite, 'DD/MM/YYYY')
                || ': registre un CAI nuevo para emitir facturas.');
        END IF;
        IF v_cai.numero_siguiente > v_cai.rango_final THEN
            PERFORM cfg.fn_error('51620', 'El rango del CAI está agotado: registre un CAI nuevo para emitir facturas.');
        END IF;
        v_numero := v_cai.numero_siguiente;
        v_numero_doc := cfg.fn_numero_sar(v_cai.establecimiento, v_cai.punto_emision, v_cai.tipo, v_numero);
    END IF;

    -- ---- 9) Artículos FOR SHARE (una compra en curso cambia su costo global) y existencias FOR UPDATE ----
    PERFORM 1 FROM cat.articulo a WHERE a.articulo_id = ANY (v_articulos) ORDER BY a.articulo_id FOR SHARE;
    PERFORM inv.fn_existencias_bloquear(p_sucursal_id,
        ARRAY(SELECT a.articulo_id FROM cat.articulo a WHERE a.articulo_id = ANY (v_articulos) AND a.controla_inventario));

    -- ---- Cálculo por línea (precio e impuesto del catálogo) ----
    SELECT i2.porcentaje INTO v_p15 FROM cat.impuesto i2 WHERE i2.codigo = 'ISV15';
    SELECT i2.porcentaje INTO v_p18 FROM cat.impuesto i2 WHERE i2.codigo = 'ISV18';
    FOR i IN 1 .. cardinality(v_cant) LOOP
        v_prefijo := 'Línea ' || i || ': ';
        IF v_serv[i] IS NOT NULL THEN
            SELECT s.nombre AS descripcion, s.precio, s.activo, s.impuesto_id, im.codigo, im.porcentaje,
                   false AS controla, NULL::numeric AS costo
              INTO v_a
              FROM cat.servicio s JOIN cat.impuesto im ON im.impuesto_id = s.impuesto_id
             WHERE s.servicio_id = v_serv[i];
            IF NOT FOUND OR NOT v_a.activo THEN
                PERFORM cfg.fn_error('51622', v_prefijo || 'el servicio no existe o está inactivo.');
            END IF;
        ELSE
            SELECT a.nombre || coalesce(' ' || a.presentacion, '') AS descripcion, a.precio, a.activo, a.impuesto_id,
                   im.codigo, im.porcentaje, a.controla_inventario AS controla, a.costo_promedio AS costo
              INTO v_a
              FROM cat.articulo a JOIN cat.impuesto im ON im.impuesto_id = a.impuesto_id
             WHERE a.articulo_id = v_art[i];
            IF NOT FOUND OR NOT v_a.activo THEN
                PERFORM cfg.fn_error('51623', v_prefijo || 'el artículo no existe o está inactivo.');
            END IF;
        END IF;

        v_valor := round(v_cant[i] * v_a.precio, 2);
        IF v_desc[i] > v_valor THEN
            PERFORM cfg.fn_error('51609', v_prefijo || 'el descuento (' || to_char(v_desc[i], 'FM999999990.00')
                || ') no puede ser mayor que el subtotal de la línea (' || to_char(v_valor, 'FM999999990.00') || ').');
        END IF;
        v_descripcion := v_descripcion || left(v_a.descripcion, 250)::varchar;
        v_precio := v_precio || v_a.precio;
        v_subtotal_l := v_subtotal_l || v_valor;
        v_imp_id := v_imp_id || v_a.impuesto_id;
        v_imp_codigo := v_imp_codigo || v_a.codigo::varchar;
        v_imp_pct := v_imp_pct || v_a.porcentaje;
        v_controla := v_controla || v_a.controla;
        v_costo := v_costo || v_a.costo;

        IF v_nocob[i] THEN
            v_importe := v_importe || 0::numeric;
            v_costo_egreso := v_costo_egreso + round(v_cant[i] * v_a.costo, 2);
        ELSE
            v_importe := v_importe || (v_valor - v_desc[i]);
            v_subtotal := v_subtotal + v_valor;
            v_descuento := v_descuento + v_desc[i];
            IF NOT v_calcula_isv OR v_a.codigo = 'EXENTO' THEN
                v_exento := v_exento + (v_valor - v_desc[i]);
            ELSIF v_a.codigo = 'ISV15' THEN
                v_gravado_15 := v_gravado_15 + (v_valor - v_desc[i]);
            ELSE
                v_gravado_18 := v_gravado_18 + (v_valor - v_desc[i]);
            END IF;
        END IF;
    END LOOP;

    -- ISV: un redondeo por tasa sobre la suma gravada (decisión 4, provisional)
    v_isv_15 := round(v_gravado_15 * v_p15 / 100, 2);
    v_isv_18 := round(v_gravado_18 * v_p18 / 100, 2);
    v_total := v_exento + v_gravado_15 + v_gravado_18 + v_isv_15 + v_isv_18;

    -- ---- Total y pagos ----
    IF v_total <= 0 THEN
        PERFORM cfg.fn_error('51627', 'El total del documento es 0: no se emite. Las líneas no cobradas solas se '
            || 'registran como consumo interno.');
    END IF;
    IF v_suma_pagos <> v_total THEN
        PERFORM cfg.fn_error('51628', 'Los pagos deben sumar exactamente el total: suman '
            || to_char(v_suma_pagos, 'FM999999990.00') || ' y el total es ' || to_char(v_total, 'FM999999990.00') || '.');
    END IF;

    -- ---- Existencia (cobradas y no cobradas, por artículo con control de inventario) ----
    SELECT string_agg(x.nombre || ' (hay ' || x.hay || ', se necesitan ' || x.necesita || ')', '; ' ORDER BY x.nombre)
      INTO v_faltan
      FROM (SELECT a.nombre, e.cantidad AS hay, sum(l.cant) AS necesita
              FROM unnest(v_art, v_cant) AS l(articulo_id, cant)
              JOIN cat.articulo a ON a.articulo_id = l.articulo_id AND a.controla_inventario
              JOIN inv.existencia e ON e.articulo_id = l.articulo_id AND e.sucursal_id = p_sucursal_id
             GROUP BY l.articulo_id, a.nombre, e.cantidad
            HAVING sum(l.cant) > e.cantidad) x;
    IF v_faltan IS NOT NULL THEN
        IF v_param_stock = 'BLOQUEAR' THEN
            PERFORM cfg.fn_error('51624', 'No hay existencia suficiente: ' || v_faltan || '.');
        ELSIF NOT coalesce(p_confirmar_sin_stock, false) THEN
            PERFORM cfg.fn_error('51625', 'No hay existencia suficiente: ' || v_faltan || '. ¿Emitir de todos modos?',
                'CONFIRMAR:SIN_STOCK');
        ELSIF NOT seg.fn_permiso_tiene(v_rol_id, 'FAC-01', 'SIN_STOCK') THEN
            PERFORM cfg.fn_error('51626', 'No tiene permiso para emitir sin existencia.', 'NO_AUTORIZADO');
        END IF;
        v_sin_stock := true;
    END IF;

    -- ---- Correlativo sobre la fila bloqueada ----
    IF v_tipo = 'RECIBO' THEN
        UPDATE cfg.tipo_documento SET numero_siguiente = numero_siguiente + 1
         WHERE tipo_documento_id = v_td.tipo_documento_id;
    ELSE
        UPDATE cfg.cai SET numero_siguiente = numero_siguiente + 1, facturas_emitidas = facturas_emitidas + 1
         WHERE cai_id = v_cai.cai_id;
    END IF;

    INSERT INTO fac.documento (sucursal_id, tipo, tipo_documento_id, cai_id, numero, numero_documento, paciente_id,
                               cliente_nombre, cliente_rtn, medico_id, atencion_id, calcula_isv, porcentaje_isv_15,
                               porcentaje_isv_18, subtotal, descuento, exento, gravado_15, gravado_18, isv_15, isv_18,
                               total, sin_stock, usuario_creacion_id)
    VALUES (p_sucursal_id, v_tipo, v_td.tipo_documento_id, v_cai.cai_id, v_numero, v_numero_doc, v_paciente_id,
            v_nombre, v_rtn, v_medico_id, p_atencion_id, v_calcula_isv, v_p15, v_p18, v_subtotal, v_descuento, v_exento,
            v_gravado_15, v_gravado_18, v_isv_15, v_isv_18, v_total, v_sin_stock, p_usuario_accion_id)
    RETURNING documento_id INTO v_id;

    FOR i IN 1 .. cardinality(v_cant) LOOP
        INSERT INTO fac.documento_linea (documento_id, orden, servicio_id, articulo_id, descripcion, cantidad, precio,
                                         subtotal, descuento, importe, impuesto_id, impuesto_codigo, impuesto_porcentaje,
                                         no_cobrado, controla_inventario, costo_unitario)
        VALUES (v_id, i, v_serv[i], v_art[i], v_descripcion[i], v_cant[i], v_precio[i], v_subtotal_l[i], v_desc[i],
                v_importe[i], v_imp_id[i], v_imp_codigo[i], v_imp_pct[i], v_nocob[i], v_controla[i], v_costo[i]);
        IF v_controla[i] THEN
            PERFORM inv.fn_movimiento_aplicar(p_sucursal_id, v_art[i], CASE WHEN v_nocob[i] THEN 'CONSUMO' ELSE 'VENTA' END,
                                              -v_cant[i], v_costo[i], 'fac.documento', v_id, p_usuario_accion_id, v_sin_stock);
        END IF;
    END LOOP;

    FOR i IN 1 .. coalesce(cardinality(v_formas), 0) LOOP
        INSERT INTO fac.documento_pago (documento_id, orden, forma_pago_id, monto) VALUES (v_id, i, v_formas[i], v_montos[i]);
    END LOOP;

    -- ---- 10) Egreso al costo de las líneas no cobradas (sin egreso si el costo es 0) ----
    IF v_costo_egreso > 0 THEN
        INSERT INTO egr.egreso (sucursal_id, origen, origen_id, categoria_gasto_id, fecha, descripcion, monto,
                                usuario_creacion_id)
        VALUES (p_sucursal_id, 'DOCUMENTO', v_id,
                (SELECT g.categoria_gasto_id FROM cat.categoria_gasto g WHERE g.codigo = 'CONSUMO'),
                v_hoy, 'Insumos no cobrados · ' || fac.fn_documento_nombre(v_tipo, v_numero_doc), v_costo_egreso,
                p_usuario_accion_id);
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'FAC-01', CASE v_tipo WHEN 'RECIBO' THEN 'RECIBO' ELSE 'CREAR' END,
        'fac.documento', v_id, jsonb_build_object('antes', NULL, 'despues', fac.fn_documento_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- ---------- FAC-02 · Datos de la hoja matricial ----------
-- Hoja provisional (decisión 6; pendiente con el contador): nombre, RTN y correo del consultorio; logo DE
-- FACTURA solo con MOSTRAR_LOGO_FACTURA = SI; dirección y teléfono de la sucursal del documento; pie con la
-- leyenda de factura o de recibo de CFG-01. Sin campos del adquirente exonerado. El total en letras lo agrega la API.
CREATE FUNCTION fac.fn_documento_hoja(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
        'consultorio', jsonb_build_object(
            'nombre', c.nombre, 'rtn', c.rtn, 'correo', c.correo,
            'logo', CASE WHEN cfg.fn_parametro_valor('MOSTRAR_LOGO_FACTURA') = 'SI' AND c.logo_factura IS NOT NULL
                         THEN jsonb_build_object('tipoMime', c.logo_factura_tipo_mime, 'base64', encode(c.logo_factura, 'base64'))
                    END),
        'sucursal', jsonb_build_object('nombre', s.nombre, 'direccion', coalesce(s.direccion, c.direccion),
                                       'telefono', coalesce(s.telefono, c.telefonos)),
        'documento', jsonb_build_object(
            'documentoId', d.documento_id, 'tipo', d.tipo, 'tipoNombre', td.nombre, 'numero', d.numero_documento,
            'fecha', d.fecha, 'estado', d.estado, 'clienteNombre', d.cliente_nombre, 'clienteRtn', d.cliente_rtn,
            'medico', cat.fn_medico_nombre_mostrar(m.titulo, m.nombre), 'calculaIsv', d.calcula_isv,
            'usuario', u.nombre_completo),
        'cai', CASE WHEN ca.cai_id IS NULL THEN NULL ELSE jsonb_build_object(
            'cai', ca.cai,
            'rangoDesde', cfg.fn_numero_sar(ca.establecimiento, ca.punto_emision, ca.tipo, ca.rango_inicial),
            'rangoHasta', cfg.fn_numero_sar(ca.establecimiento, ca.punto_emision, ca.tipo, ca.rango_final),
            'fechaLimite', ca.fecha_limite) END,
        'lineas', (SELECT coalesce(jsonb_agg(jsonb_build_object(
                              'orden', l.orden, 'descripcion', l.descripcion, 'cantidad', l.cantidad, 'precio', l.precio,
                              'subtotal', l.subtotal, 'descuento', l.descuento, 'importe', l.importe,
                              'impuestoCodigo', l.impuesto_codigo, 'noCobrado', l.no_cobrado) ORDER BY l.orden), '[]'::jsonb)
                   FROM fac.documento_linea l WHERE l.documento_id = d.documento_id),
        'totales', jsonb_build_object(
            'subtotal', d.subtotal, 'descuento', d.descuento, 'exento', d.exento, 'gravado15', d.gravado_15,
            'gravado18', d.gravado_18, 'isv15', d.isv_15, 'isv18', d.isv_18, 'porcentaje15', d.porcentaje_isv_15,
            'porcentaje18', d.porcentaje_isv_18, 'total', d.total),
        'pagos', (SELECT coalesce(jsonb_agg(jsonb_build_object('formaPago', f.nombre, 'monto', p.monto) ORDER BY p.orden),
                                  '[]'::jsonb)
                  FROM fac.documento_pago p JOIN cat.forma_pago f ON f.forma_pago_id = p.forma_pago_id
                  WHERE p.documento_id = d.documento_id),
        'leyenda', CASE d.tipo WHEN 'FACTURA' THEN c.leyenda_factura ELSE c.leyenda_recibo END)
    FROM fac.documento d
    JOIN cfg.tipo_documento td ON td.tipo_documento_id = d.tipo_documento_id
    JOIN cfg.sucursal s ON s.sucursal_id = d.sucursal_id
    JOIN seg.usuario u ON u.usuario_id = d.usuario_creacion_id
    LEFT JOIN cfg.cai ca ON ca.cai_id = d.cai_id
    LEFT JOIN cat.medico m ON m.medico_id = d.medico_id
    CROSS JOIN LATERAL (SELECT * FROM cfg.consultorio LIMIT 1) c
    WHERE d.documento_id = p_id
$$;

-- La hoja que se abre al emitir: solo el documento que el mismo usuario emitió hoy en esta sucursal. Para
-- volver a imprimirlo después se usa FAC-03 (Fase 6B), que deja la reimpresión en la bitácora.
CREATE FUNCTION fac.fn_documento_hoja_emision(p_sucursal_id integer, p_id integer, p_usuario_id integer)
RETURNS jsonb
LANGUAGE plpgsql
STABLE
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM fac.documento d
                   WHERE d.documento_id = p_id AND d.sucursal_id = p_sucursal_id AND d.usuario_creacion_id = p_usuario_id
                     AND d.fecha::date = cfg.fn_ahora()::date) THEN
        PERFORM cfg.fn_error('51630', 'El documento no está disponible para imprimir desde la emisión: búsquelo en la '
            || 'consulta de documentos para reimprimirlo.', 'NO_ENCONTRADO');
    END IF;
    RETURN fac.fn_documento_hoja(p_id);
END
$$;

-- Resumen de un documento de la sucursal (respuesta de la emisión).
CREATE FUNCTION fac.fn_documento_resumen(p_sucursal_id integer, p_id integer)
RETURNS TABLE (
    documento_id     integer,
    tipo             varchar,
    numero_documento varchar,
    fecha            timestamp,
    cliente_nombre   varchar,
    total            numeric,
    sin_stock        boolean,
    egreso_id        integer
)
LANGUAGE sql
STABLE
AS $$
    SELECT d.documento_id, d.tipo, d.numero_documento, d.fecha::timestamp, d.cliente_nombre, d.total, d.sin_stock,
           (SELECT e.egreso_id FROM egr.egreso e WHERE e.origen = 'DOCUMENTO' AND e.origen_id = d.documento_id)
    FROM fac.documento d
    WHERE d.documento_id = p_id AND d.sucursal_id = p_sucursal_id
$$;

-- ---------- FAC-01 · Búsqueda de servicios y artículos activos ----------
-- Con precio sin ISV, impuesto y, en los artículos con control, la existencia de la sucursal.
CREATE FUNCTION fac.fn_item_buscar(p_sucursal_id integer, p_texto varchar, p_limite integer)
RETURNS TABLE (
    tipo                varchar,
    item_id             integer,
    codigo              varchar,
    nombre              varchar,
    presentacion        varchar,
    precio              numeric,
    impuesto_codigo     varchar,
    impuesto_porcentaje numeric,
    controla_inventario boolean,
    existencia          integer,
    total_filas         bigint
)
LANGUAGE sql
STABLE
AS $$
    WITH items AS (
        SELECT 'SERVICIO'::varchar AS tipo, s.servicio_id AS item_id, NULL::varchar AS codigo, s.nombre,
               NULL::varchar AS presentacion, s.precio, s.impuesto_id, false AS controla_inventario, NULL::integer AS existencia
        FROM cat.servicio s
        WHERE s.activo AND cfg.fn_texto_contiene(s.nombre, p_texto)
        UNION ALL
        SELECT 'ARTICULO', a.articulo_id, a.codigo, a.nombre, a.presentacion, a.precio, a.impuesto_id, a.controla_inventario,
               CASE WHEN a.controla_inventario THEN coalesce(e.cantidad, 0) END
        FROM cat.articulo a
        LEFT JOIN inv.existencia e ON e.articulo_id = a.articulo_id AND e.sucursal_id = p_sucursal_id
        WHERE a.activo
          AND cfg.fn_texto_contiene(coalesce(a.codigo, '') || ' ' || a.nombre || ' ' || coalesce(a.presentacion, ''), p_texto)
    )
    SELECT i.tipo, i.item_id, i.codigo, i.nombre, i.presentacion, i.precio, im.codigo, im.porcentaje, i.controla_inventario,
           i.existencia, count(*) OVER ()
    FROM items i
    JOIN cat.impuesto im ON im.impuesto_id = i.impuesto_id
    ORDER BY i.tipo DESC, cfg.fn_texto_clave(i.nombre), i.item_id
    LIMIT p_limite
$$;

-- ---------- Pantalla construida en la Fase 6A ----------
UPDATE seg.pantalla SET habilitada = true WHERE codigo = 'FAC-01';
