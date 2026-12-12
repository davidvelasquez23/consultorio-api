-- V045: Fase 9B. FAC-05 Caja. Especificación §4.7 (caja), §4.10 (sucursales) y §6 (orden de bloqueos).
-- Decisiones del usuario (2026-12-12):
--   1. Permisos: FAC-05 · CREAR abre la caja y registra salidas (con o sin gasto); EDITAR la cierra; ANULAR anula
--      salidas; IMPRIMIR imprime el cuadre o el corte parcial; VER la consulta.
--   2. Cada usuario ve sus sesiones; el administrador, todas las de la sucursal.
--   3. Salidas: solo el dueño, en su caja abierta; concepto obligatorio (hasta 500). Con gasto: categoría que no sea
--      de sistema, proveedor y número opcionales (las reglas y códigos 517xx de EGR-01); el comprobante se adjunta
--      después en EGR-01.
--   4. Anula una salida el dueño o el administrador, con la caja abierta y con motivo; anula también su gasto.
--   5. Cierre (dueño o administrador): lo contado del efectivo y de cada forma de pago con cobros en la sesión. El
--      esperado del efectivo = apertura + cobros en efectivo vigentes − salidas vigentes; el de las demás formas, sus
--      cobros vigentes. Con diferencia, la observación es obligatoria. Lo esperado queda congelado al cerrar.
--   6. Devolución al anular un documento con efectivo:
--      - de una caja todavía abierta: no hay salida, su esperado baja solo; si quedaría en negativo, se rechaza;
--      - de una caja cerrada o sin caja: salida DEVOLUCION en la caja abierta de quien anula (en esta sucursal); si no
--        alcanza, se rechaza; sin caja abierta: con CAJA_OBLIGATORIA = SI se rechaza, con NO se anula sin salida.
--   7. El cuadre advierte los documentos del dueño emitidos sin caja en la sucursal entre la apertura y el cierre.
--   8. Con la caja abierta en otra sucursal, lo que se emite en esta va sin caja (con CAJA_OBLIGATORIA = SI se rechaza).
--   9. El cuadre impreso lista cada documento y cada salida, con los totales al final.
--  10. Las diferencias solo se registran con la observación (pendiente con el contador, especificación §9.8).
-- Además: la salida DEVOLUCION no se anula (sale del efectivo ya devuelto al cliente).
-- Orden de bloqueos (database.md §7): mes (1) → sucursal (2) → sesión de caja (3; candado por usuario al abrir o al
-- buscar la caja propia, y las filas por id ascendente) → tipo de documento (4) → CAI (5) → documento (6) →
-- salida (7) → candado del par proveedor + número (8) → artículos (9) → egreso (10).
-- Errores 51605 (reemplazado) y 51640–51661; 51140 en CFG-06; 51731 y 51732 en EGR-01.

-- ---------- Tablas ----------
CREATE TABLE fac.caja_sesion (
    caja_sesion_id      integer       GENERATED ALWAYS AS IDENTITY,
    sucursal_id         integer       NOT NULL,
    usuario_id          integer       NOT NULL,
    fecha_apertura      timestamp(0)  NOT NULL DEFAULT cfg.fn_ahora(),
    monto_apertura      numeric(14,2) NOT NULL,
    estado              varchar(10)   NOT NULL DEFAULT 'ABIERTA',
    fecha_cierre        timestamp(0),
    usuario_cierre_id   integer,
    observacion_cierre  varchar(500),
    CONSTRAINT pk_caja_sesion PRIMARY KEY (caja_sesion_id),
    CONSTRAINT fk_caja_sesion_sucursal_id FOREIGN KEY (sucursal_id) REFERENCES cfg.sucursal (sucursal_id),
    CONSTRAINT fk_caja_sesion_usuario_id FOREIGN KEY (usuario_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_caja_sesion_usuario_cierre_id FOREIGN KEY (usuario_cierre_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_caja_sesion_estado CHECK (estado IN ('ABIERTA', 'CERRADA')),
    CONSTRAINT ck_caja_sesion_apertura CHECK (monto_apertura >= 0),
    CONSTRAINT ck_caja_sesion_cierre CHECK (
        (estado = 'ABIERTA' AND fecha_cierre IS NULL AND usuario_cierre_id IS NULL AND observacion_cierre IS NULL)
        OR (estado = 'CERRADA' AND fecha_cierre IS NOT NULL AND usuario_cierre_id IS NOT NULL)),
    CONSTRAINT ck_caja_sesion_observacion CHECK (observacion_cierre IS NULL OR btrim(observacion_cierre) <> '')
);

-- Una caja abierta por usuario en total (en cualquier sucursal).
CREATE UNIQUE INDEX uq_caja_sesion_abierta ON fac.caja_sesion (usuario_id) WHERE estado = 'ABIERTA';
CREATE INDEX ix_caja_sesion_sucursal_apertura ON fac.caja_sesion (sucursal_id, fecha_apertura DESC);

COMMENT ON TABLE fac.caja_sesion IS
    'FAC-05: sesiones de caja por sucursal y usuario. Una abierta por usuario en total. Al cerrar, lo esperado y lo '
    'contado quedan en fac.caja_cierre_detalle. Nada se borra (51660).';

CREATE TABLE fac.caja_salida (
    caja_salida_id        integer       GENERATED ALWAYS AS IDENTITY,
    caja_sesion_id        integer       NOT NULL,
    tipo                  varchar(10)   NOT NULL,
    fecha                 timestamp(0)  NOT NULL DEFAULT cfg.fn_ahora(),
    monto                 numeric(14,2) NOT NULL,
    concepto              varchar(500)  NOT NULL,
    documento_id          integer,
    estado                varchar(10)   NOT NULL DEFAULT 'VIGENTE',
    motivo_anulacion      varchar(500),
    fecha_anulacion       timestamp(0),
    usuario_anulacion_id  integer,
    usuario_creacion_id   integer       NOT NULL,
    CONSTRAINT pk_caja_salida PRIMARY KEY (caja_salida_id),
    CONSTRAINT fk_caja_salida_caja_sesion_id FOREIGN KEY (caja_sesion_id) REFERENCES fac.caja_sesion (caja_sesion_id),
    CONSTRAINT fk_caja_salida_documento_id FOREIGN KEY (documento_id) REFERENCES fac.documento (documento_id),
    CONSTRAINT fk_caja_salida_usuario_anulacion_id FOREIGN KEY (usuario_anulacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_caja_salida_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_caja_salida_tipo CHECK (tipo IN ('SALIDA', 'DEVOLUCION')),
    CONSTRAINT ck_caja_salida_documento CHECK ((tipo = 'DEVOLUCION') = (documento_id IS NOT NULL)),
    CONSTRAINT ck_caja_salida_monto CHECK (monto > 0),
    CONSTRAINT ck_caja_salida_concepto CHECK (btrim(concepto) <> ''),
    CONSTRAINT ck_caja_salida_estado CHECK (estado IN ('VIGENTE', 'ANULADA')),
    CONSTRAINT ck_caja_salida_anulacion CHECK (
        (estado = 'VIGENTE' AND motivo_anulacion IS NULL AND fecha_anulacion IS NULL AND usuario_anulacion_id IS NULL)
        OR (estado = 'ANULADA' AND motivo_anulacion IS NOT NULL AND fecha_anulacion IS NOT NULL
            AND usuario_anulacion_id IS NOT NULL))
);

CREATE INDEX ix_caja_salida_sesion ON fac.caja_salida (caja_sesion_id);
-- Un documento se devuelve una sola vez.
CREATE UNIQUE INDEX uq_caja_salida_devolucion ON fac.caja_salida (documento_id) WHERE documento_id IS NOT NULL;

COMMENT ON TABLE fac.caja_salida IS
    'FAC-05: salidas de efectivo de una sesión. SALIDA (con gasto opcional en egr.egreso.caja_salida_id) o '
    'DEVOLUCION (al anular un documento de una caja cerrada o sin caja). Se anulan con motivo; nada se borra (51660).';

CREATE TABLE fac.caja_cierre_detalle (
    caja_sesion_id  integer       NOT NULL,
    forma_pago_id   integer       NOT NULL,
    esperado        numeric(14,2) NOT NULL,
    contado         numeric(14,2) NOT NULL,
    diferencia      numeric(14,2) GENERATED ALWAYS AS (contado - esperado) STORED,
    CONSTRAINT pk_caja_cierre_detalle PRIMARY KEY (caja_sesion_id, forma_pago_id),
    CONSTRAINT fk_caja_cierre_detalle_caja_sesion_id FOREIGN KEY (caja_sesion_id) REFERENCES fac.caja_sesion (caja_sesion_id),
    CONSTRAINT fk_caja_cierre_detalle_forma_pago_id FOREIGN KEY (forma_pago_id) REFERENCES cat.forma_pago (forma_pago_id),
    CONSTRAINT ck_caja_cierre_detalle_contado CHECK (contado >= 0)
);

COMMENT ON TABLE fac.caja_cierre_detalle IS
    'FAC-05: cuadre guardado al cerrar, por forma de pago (esperado congelado y contado). No cambia aunque después '
    'se anule un documento. Nada se modifica ni se borra (51660).';

-- Los documentos quedan en la sesión de su emisor (la columna existe desde la Fase 6A).
ALTER TABLE fac.documento
    ADD CONSTRAINT fk_documento_caja_sesion_id FOREIGN KEY (caja_sesion_id) REFERENCES fac.caja_sesion (caja_sesion_id);
CREATE INDEX ix_documento_caja_sesion ON fac.documento (caja_sesion_id) WHERE caja_sesion_id IS NOT NULL;
-- Documentos emitidos sin caja que advierte el cuadre (por emisor, sucursal y fecha).
CREATE INDEX ix_documento_sin_caja ON fac.documento (usuario_creacion_id, sucursal_id, fecha) WHERE caja_sesion_id IS NULL;

-- El gasto que crea una salida (gasto manual ligado).
ALTER TABLE egr.egreso
    ADD COLUMN caja_salida_id integer,
    ADD CONSTRAINT fk_egreso_caja_salida_id FOREIGN KEY (caja_salida_id) REFERENCES fac.caja_salida (caja_salida_id),
    ADD CONSTRAINT ck_egreso_caja_salida CHECK (caja_salida_id IS NULL OR origen = 'MANUAL');
CREATE UNIQUE INDEX uq_egreso_caja_salida ON egr.egreso (caja_salida_id) WHERE caja_salida_id IS NOT NULL;

-- ---------- "Nada se borra" en la caja ----------
-- caja_sesion: solo ABIERTA → CERRADA con sus datos de cierre. caja_salida: solo VIGENTE → ANULADA con sus datos.
-- caja_cierre_detalle: nada. Ni DELETE ni TRUNCATE.
CREATE FUNCTION fac.fn_caja_proteger()
RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    v_cierre    text[] := ARRAY['estado', 'fecha_cierre', 'usuario_cierre_id', 'observacion_cierre'];
    v_anulacion text[] := ARRAY['estado', 'motivo_anulacion', 'fecha_anulacion', 'usuario_anulacion_id'];
BEGIN
    IF TG_OP = 'UPDATE' AND TG_TABLE_NAME = 'caja_sesion' THEN
        IF OLD.estado = 'ABIERTA' AND NEW.estado = 'CERRADA' AND (to_jsonb(NEW) - v_cierre) = (to_jsonb(OLD) - v_cierre) THEN
            RETURN NEW;
        END IF;
    END IF;
    IF TG_OP = 'UPDATE' AND TG_TABLE_NAME = 'caja_salida' THEN
        IF OLD.estado = 'VIGENTE' AND NEW.estado = 'ANULADA'
           AND (to_jsonb(NEW) - v_anulacion) = (to_jsonb(OLD) - v_anulacion) THEN
            RETURN NEW;
        END IF;
    END IF;
    PERFORM cfg.fn_error('51660', 'Las cajas, sus salidas y sus cuadres no se modifican ni se borran: las cajas se '
        || 'cierran y las salidas se anulan.');
    RETURN NULL;
END
$$;

CREATE TRIGGER tg_caja_sesion_proteger BEFORE UPDATE OR DELETE ON fac.caja_sesion
    FOR EACH ROW EXECUTE FUNCTION fac.fn_caja_proteger();
CREATE TRIGGER tg_caja_sesion_proteger_truncate BEFORE TRUNCATE ON fac.caja_sesion
    FOR EACH STATEMENT EXECUTE FUNCTION fac.fn_caja_proteger();
CREATE TRIGGER tg_caja_salida_proteger BEFORE UPDATE OR DELETE ON fac.caja_salida
    FOR EACH ROW EXECUTE FUNCTION fac.fn_caja_proteger();
CREATE TRIGGER tg_caja_salida_proteger_truncate BEFORE TRUNCATE ON fac.caja_salida
    FOR EACH STATEMENT EXECUTE FUNCTION fac.fn_caja_proteger();
CREATE TRIGGER tg_caja_cierre_detalle_proteger BEFORE UPDATE OR DELETE ON fac.caja_cierre_detalle
    FOR EACH ROW EXECUTE FUNCTION fac.fn_caja_proteger();
CREATE TRIGGER tg_caja_cierre_detalle_proteger_truncate BEFORE TRUNCATE ON fac.caja_cierre_detalle
    FOR EACH STATEMENT EXECUTE FUNCTION fac.fn_caja_proteger();

-- El gasto de una salida no cambia fecha ni monto (también si se intenta por fuera de egr.fn_gasto_editar).
CREATE OR REPLACE FUNCTION egr.fn_egreso_proteger()
RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    v_anulacion text[] := ARRAY['estado', 'motivo_anulacion', 'fecha_anulacion', 'usuario_anulacion_id'];
    v_editables text[] := ARRAY['categoria_gasto_id', 'fecha', 'proveedor_id', 'numero_documento', 'descripcion', 'monto',
                                'fecha_modificacion', 'usuario_modificacion_id'];
    v_de_caja   text[] := ARRAY['categoria_gasto_id', 'proveedor_id', 'numero_documento', 'descripcion',
                                'fecha_modificacion', 'usuario_modificacion_id'];
    v_reemplazo text[] := ARRAY['vigente', 'fecha_reemplazo', 'usuario_reemplazo_id'];
BEGIN
    IF TG_OP = 'UPDATE' AND TG_TABLE_NAME = 'egreso' THEN
        IF OLD.estado = 'VIGENTE' AND NEW.estado = 'ANULADO'
           AND (to_jsonb(NEW) - v_anulacion) = (to_jsonb(OLD) - v_anulacion) THEN
            RETURN NEW;
        END IF;
        IF OLD.origen = 'MANUAL' AND OLD.estado = 'VIGENTE' AND NEW.estado = 'VIGENTE'
           AND (to_jsonb(NEW) - CASE WHEN OLD.caja_salida_id IS NULL THEN v_editables ELSE v_de_caja END)
             = (to_jsonb(OLD) - CASE WHEN OLD.caja_salida_id IS NULL THEN v_editables ELSE v_de_caja END) THEN
            RETURN NEW;
        END IF;
    END IF;
    IF TG_OP = 'UPDATE' AND TG_TABLE_NAME = 'egreso_comprobante' THEN
        IF OLD.vigente AND NOT NEW.vigente AND (to_jsonb(NEW) - v_reemplazo) = (to_jsonb(OLD) - v_reemplazo) THEN
            RETURN NEW;
        END IF;
    END IF;
    PERFORM cfg.fn_error('51715', 'Los egresos y sus comprobantes no se borran: los gastos se editan o se anulan.');
    RETURN NULL;
END
$$;

-- ---------- Ayudas ----------
-- Lo esperado de una sesión, en este momento, por forma de pago: el efectivo siempre, y las demás formas con cobros
-- vigentes en la sesión. Efectivo = apertura + cobros en efectivo vigentes − salidas vigentes.
CREATE FUNCTION fac.fn_caja_esperado(p_caja_sesion_id integer)
RETURNS TABLE (forma_pago_id integer, forma_pago varchar, es_efectivo boolean, cobrado numeric, salidas numeric,
               esperado numeric)
LANGUAGE sql
STABLE
AS $$
    WITH cobros AS (
        SELECT x.forma_pago_id, sum(x.monto) AS monto
        FROM fac.documento d JOIN fac.documento_pago x ON x.documento_id = d.documento_id
        WHERE d.caja_sesion_id = p_caja_sesion_id AND d.estado = 'VIGENTE'
        GROUP BY x.forma_pago_id),
    sal AS (
        SELECT coalesce(sum(s.monto), 0) AS monto FROM fac.caja_salida s
        WHERE s.caja_sesion_id = p_caja_sesion_id AND s.estado = 'VIGENTE')
    SELECT f.forma_pago_id, f.nombre::varchar, f.es_efectivo, coalesce(c.monto, 0)::numeric,
           CASE WHEN f.es_efectivo THEN (SELECT monto FROM sal) ELSE 0 END::numeric,
           CASE WHEN f.es_efectivo
                THEN (SELECT cs.monto_apertura FROM fac.caja_sesion cs WHERE cs.caja_sesion_id = p_caja_sesion_id)
                     + coalesce(c.monto, 0) - (SELECT monto FROM sal)
                ELSE coalesce(c.monto, 0) END::numeric
    FROM cat.forma_pago f
    LEFT JOIN cobros c ON c.forma_pago_id = f.forma_pago_id
    WHERE f.es_efectivo OR c.forma_pago_id IS NOT NULL
    ORDER BY f.es_efectivo DESC, f.nombre
$$;

-- Efectivo esperado de la sesión, en este momento.
CREATE FUNCTION fac.fn_caja_efectivo_esperado(p_caja_sesion_id integer)
RETURNS numeric
LANGUAGE sql
STABLE
AS $$
    SELECT coalesce((SELECT e.esperado FROM fac.fn_caja_esperado(p_caja_sesion_id) e WHERE e.es_efectivo LIMIT 1), 0)
$$;

-- "L 1,234.50" para los mensajes.
CREATE FUNCTION fac.fn_lempiras(p_monto numeric)
RETURNS varchar
LANGUAGE sql
IMMUTABLE
AS $$
    SELECT 'L ' || to_char(p_monto, 'FM999,999,999,990.00')
$$;

-- Foto de la sesión para la bitácora.
CREATE FUNCTION fac.fn_caja_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
               'sucursalId', c.sucursal_id, 'usuarioId', c.usuario_id, 'montoApertura', c.monto_apertura,
               'estado', c.estado, 'usuarioCierreId', c.usuario_cierre_id, 'observacionCierre', c.observacion_cierre,
               'cuadre', (SELECT jsonb_agg(jsonb_build_object('formaPagoId', d.forma_pago_id, 'esperado', d.esperado,
                                                              'contado', d.contado, 'diferencia', d.diferencia)
                                           ORDER BY d.forma_pago_id)
                          FROM fac.caja_cierre_detalle d WHERE d.caja_sesion_id = c.caja_sesion_id))
    FROM fac.caja_sesion c
    WHERE c.caja_sesion_id = p_id
$$;

-- Foto de la salida para la bitácora.
CREATE FUNCTION fac.fn_caja_salida_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
               'cajaSesionId', s.caja_sesion_id, 'tipo', s.tipo, 'monto', s.monto, 'concepto', s.concepto,
               'documentoId', s.documento_id, 'estado', s.estado, 'motivoAnulacion', s.motivo_anulacion,
               'egresoId', (SELECT e.egreso_id FROM egr.egreso e WHERE e.caja_salida_id = s.caja_salida_id))
    FROM fac.caja_salida s
    WHERE s.caja_salida_id = p_id
$$;

-- La sesión de la sucursal que el usuario puede ver (la suya o, si es administrador, cualquiera de la sucursal).
-- 51651 si no existe en la sucursal; 51656 si es de otro usuario y no es administrador.
CREATE FUNCTION fac.fn_caja_obtener(p_sucursal_id integer, p_id integer, p_usuario_id integer)
RETURNS fac.caja_sesion
LANGUAGE plpgsql
STABLE
AS $$
DECLARE
    v_c fac.caja_sesion;
BEGIN
    SELECT * INTO v_c FROM fac.caja_sesion c WHERE c.caja_sesion_id = p_id AND c.sucursal_id = p_sucursal_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51651', 'La caja no existe en esta sucursal.', 'NO_ENCONTRADO');
    END IF;
    IF v_c.usuario_id <> p_usuario_id AND NOT seg.fn_usuario_es_administrador(p_usuario_id) THEN
        PERFORM cfg.fn_error('51656', 'Solo el dueño de la caja o el administrador la consultan.', 'NO_AUTORIZADO');
    END IF;
    RETURN v_c;
END
$$;

-- ---------- FAC-05 · Abrir (CREAR) ----------
CREATE FUNCTION fac.fn_caja_abrir(p_sucursal_id integer, p_monto_apertura numeric, p_usuario_accion_id integer,
                                  p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_sucursal varchar;
    v_id       integer;
BEGIN
    IF p_monto_apertura IS NULL OR p_monto_apertura < 0 OR p_monto_apertura <> round(p_monto_apertura, 2)
       OR p_monto_apertura > 99999999.99 THEN
        PERFORM cfg.fn_error('51640', 'El fondo de apertura debe ser 0 o más, con hasta 2 decimales.');
    END IF;

    -- 1) Mes de hoy abierto; 2) sucursal activa
    PERFORM cfg.fn_periodo_verificar_abierto(cfg.fn_ahora()::date);
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);

    -- 3) Candado de la caja del usuario: dos aperturas a la vez, la segunda espera y ve la primera
    PERFORM pg_advisory_xact_lock(hashtext('fac.caja_sesion'), p_usuario_accion_id);
    SELECT s.nombre INTO v_sucursal
    FROM fac.caja_sesion c JOIN cfg.sucursal s ON s.sucursal_id = c.sucursal_id
    WHERE c.usuario_id = p_usuario_accion_id AND c.estado = 'ABIERTA';
    IF FOUND THEN
        PERFORM cfg.fn_error('51641', 'Ya tiene una caja abierta en la sucursal ' || v_sucursal
            || ': ciérrela antes de abrir otra.');
    END IF;

    INSERT INTO fac.caja_sesion (sucursal_id, usuario_id, monto_apertura)
    VALUES (p_sucursal_id, p_usuario_accion_id, p_monto_apertura)
    RETURNING caja_sesion_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'FAC-05', 'CREAR', 'fac.caja_sesion', v_id,
        jsonb_build_object('antes', NULL, 'despues', fac.fn_caja_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- ---------- FAC-05 · Salida (CREAR) ----------
-- Con p_categoria_gasto_id crea el gasto manual ligado (fecha de hoy, el monto y el concepto de la salida).
CREATE FUNCTION fac.fn_caja_salida_registrar(p_sucursal_id integer, p_monto numeric, p_concepto varchar,
                                             p_categoria_gasto_id integer, p_proveedor_id integer,
                                             p_numero_documento varchar, p_usuario_accion_id integer,
                                             p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_hoy       date := cfg.fn_ahora()::date;
    v_concepto  varchar := btrim(coalesce(p_concepto, ''));
    v_caja      record;
    v_esperado  numeric;
    v_numero    varchar;
    v_proveedor varchar;
    v_id        integer;
    v_egreso    integer;
BEGIN
    IF p_monto IS NULL OR p_monto <= 0 OR p_monto <> round(p_monto, 2) OR p_monto > 99999999.99 THEN
        PERFORM cfg.fn_error('51643', 'El monto de la salida debe ser mayor que 0, con hasta 2 decimales.');
    END IF;
    IF v_concepto = '' OR length(v_concepto) > 500 THEN
        PERFORM cfg.fn_error('51644', 'Escriba el concepto de la salida (hasta 500 caracteres).');
    END IF;
    IF p_categoria_gasto_id IS NOT NULL THEN
        v_numero := egr.fn_gasto_validar(p_categoria_gasto_id, v_hoy, p_monto, p_proveedor_id, p_numero_documento,
                                         v_concepto);
    ELSIF p_proveedor_id IS NOT NULL OR nullif(btrim(coalesce(p_numero_documento, '')), '') IS NOT NULL THEN
        PERFORM cfg.fn_error('51701', 'Elija la categoría del gasto.');
    END IF;

    -- 1) Mes de hoy abierto; 2) sucursal activa
    PERFORM cfg.fn_periodo_verificar_abierto(v_hoy);
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);

    -- 3) Su caja abierta FOR UPDATE: las salidas de la caja van de una en una y el esperado no cambia mientras tanto
    SELECT c.caja_sesion_id, c.sucursal_id, s.nombre AS sucursal INTO v_caja
    FROM fac.caja_sesion c JOIN cfg.sucursal s ON s.sucursal_id = c.sucursal_id
    WHERE c.usuario_id = p_usuario_accion_id AND c.estado = 'ABIERTA'
    FOR UPDATE OF c;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51642', 'No tiene una caja abierta: ábrala para registrar salidas.');
    END IF;
    IF v_caja.sucursal_id <> p_sucursal_id THEN
        PERFORM cfg.fn_error('51642', 'Su caja abierta es de la sucursal ' || v_caja.sucursal
            || ': sus salidas se registran desde esa sucursal.');
    END IF;
    v_esperado := fac.fn_caja_efectivo_esperado(v_caja.caja_sesion_id);
    IF p_monto > v_esperado THEN
        PERFORM cfg.fn_error('51645', 'La salida deja el efectivo esperado en negativo: en la caja hay '
            || fac.fn_lempiras(v_esperado) || '.');
    END IF;

    -- Gasto: categoría y proveedor FOR SHARE; 8) candado del par proveedor + número
    IF p_categoria_gasto_id IS NOT NULL THEN
        PERFORM egr.fn_gasto_categoria_verificar(p_categoria_gasto_id);
        IF p_proveedor_id IS NOT NULL THEN
            v_proveedor := egr.fn_gasto_proveedor_verificar(p_proveedor_id);
        END IF;
        IF p_proveedor_id IS NOT NULL AND v_numero IS NOT NULL THEN
            PERFORM egr.fn_documento_par_bloquear(p_proveedor_id, v_numero);
            PERFORM egr.fn_documento_par_verificar(p_proveedor_id, v_proveedor, v_numero, NULL);
        END IF;
    END IF;

    INSERT INTO fac.caja_salida (caja_sesion_id, tipo, monto, concepto, usuario_creacion_id)
    VALUES (v_caja.caja_sesion_id, 'SALIDA', p_monto, v_concepto, p_usuario_accion_id)
    RETURNING caja_salida_id INTO v_id;

    IF p_categoria_gasto_id IS NOT NULL THEN
        INSERT INTO egr.egreso (sucursal_id, origen, origen_id, categoria_gasto_id, fecha, proveedor_id, numero_documento,
                                descripcion, monto, usuario_creacion_id, caja_salida_id)
        VALUES (p_sucursal_id, 'MANUAL', NULL, p_categoria_gasto_id, v_hoy, p_proveedor_id, v_numero, v_concepto, p_monto,
                p_usuario_accion_id, v_id)
        RETURNING egreso_id INTO v_egreso;
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'FAC-05', 'CREAR', 'egr.egreso', v_egreso,
            jsonb_build_object('antes', NULL, 'despues', egr.fn_egreso_json(v_egreso)), p_direccion_ip);
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'FAC-05', 'CREAR', 'fac.caja_salida', v_id,
        jsonb_build_object('antes', NULL, 'despues', fac.fn_caja_salida_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- ---------- FAC-05 · Anular salida (ANULAR) ----------
CREATE FUNCTION fac.fn_caja_salida_anular(p_sucursal_id integer, p_id integer, p_motivo varchar,
                                          p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_motivo varchar := nullif(btrim(coalesce(p_motivo, '')), '');
    v_s      record;
    v_estado varchar;
    v_egreso egr.egreso;
    v_antes  jsonb;
    v_antes_egreso jsonb;
BEGIN
    SELECT sa.caja_salida_id, sa.caja_sesion_id, sa.tipo, sa.fecha, sa.estado, c.usuario_id, c.sucursal_id,
           c.estado AS caja_estado
      INTO v_s
    FROM fac.caja_salida sa JOIN fac.caja_sesion c ON c.caja_sesion_id = sa.caja_sesion_id
    WHERE sa.caja_salida_id = p_id;
    IF NOT FOUND OR v_s.sucursal_id <> p_sucursal_id THEN
        PERFORM cfg.fn_error('51646', 'La salida no existe en esta sucursal.', 'NO_ENCONTRADO');
    END IF;
    IF v_s.usuario_id <> p_usuario_accion_id AND NOT seg.fn_usuario_es_administrador(p_usuario_accion_id) THEN
        PERFORM cfg.fn_error('51649', 'Solo el dueño de la caja o el administrador anulan sus salidas.', 'NO_AUTORIZADO');
    END IF;
    IF v_s.tipo = 'DEVOLUCION' THEN
        PERFORM cfg.fn_error('51661', 'La devolución de un documento anulado no se anula: el efectivo ya se entregó.');
    END IF;
    IF v_motivo IS NULL OR length(v_motivo) > 500 THEN
        PERFORM cfg.fn_error('51648', 'El motivo de la anulación es obligatorio (hasta 500 caracteres).');
    END IF;
    IF v_s.estado = 'ANULADA' THEN
        PERFORM cfg.fn_error('51647', 'La salida ya está anulada.');
    END IF;
    IF v_s.caja_estado = 'CERRADA' THEN
        PERFORM cfg.fn_error('51650', 'La caja ya está cerrada: sus salidas no se anulan.');
    END IF;

    -- 1) Mes de la salida; 2) sucursal activa
    PERFORM cfg.fn_periodo_verificar_abierto(v_s.fecha::date);
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);

    -- 3) La caja, abierta (un cierre en curso termina antes)
    SELECT c.estado INTO v_estado FROM fac.caja_sesion c WHERE c.caja_sesion_id = v_s.caja_sesion_id FOR UPDATE;
    IF v_estado = 'CERRADA' THEN
        PERFORM cfg.fn_error('51650', 'La caja ya está cerrada: sus salidas no se anulan.');
    END IF;
    -- 7) La salida
    SELECT sa.estado INTO v_estado FROM fac.caja_salida sa WHERE sa.caja_salida_id = p_id FOR UPDATE;
    IF v_estado = 'ANULADA' THEN
        PERFORM cfg.fn_error('51647', 'La salida ya está anulada.');
    END IF;

    v_antes := fac.fn_caja_salida_json(p_id);
    UPDATE fac.caja_salida
       SET estado = 'ANULADA', motivo_anulacion = v_motivo, fecha_anulacion = cfg.fn_ahora(),
           usuario_anulacion_id = p_usuario_accion_id
     WHERE caja_salida_id = p_id;

    -- 10) Su gasto
    SELECT * INTO v_egreso FROM egr.egreso e WHERE e.caja_salida_id = p_id FOR UPDATE;
    IF FOUND AND v_egreso.estado = 'VIGENTE' THEN
        v_antes_egreso := egr.fn_egreso_json(v_egreso.egreso_id);
        UPDATE egr.egreso
           SET estado = 'ANULADO', motivo_anulacion = v_motivo, fecha_anulacion = cfg.fn_ahora(),
               usuario_anulacion_id = p_usuario_accion_id
         WHERE egreso_id = v_egreso.egreso_id;
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'FAC-05', 'ANULAR', 'egr.egreso', v_egreso.egreso_id,
            jsonb_build_object('antes', v_antes_egreso, 'despues', egr.fn_egreso_json(v_egreso.egreso_id)), p_direccion_ip);
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'FAC-05', 'ANULAR', 'fac.caja_salida', p_id,
        jsonb_build_object('antes', v_antes, 'despues', fac.fn_caja_salida_json(p_id)), p_direccion_ip);
END
$$;

-- ---------- FAC-05 · Cerrar (EDITAR) ----------
-- p_contado: [{"forma_pago_id": 1, "monto": 1500.00}, ...], una fila por cada forma que espera el cuadre (el efectivo
-- siempre y las formas con cobros en la sesión).
CREATE FUNCTION fac.fn_caja_cerrar(p_sucursal_id integer, p_id integer, p_contado jsonb, p_observacion varchar,
                                   p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_obs      varchar := nullif(btrim(coalesce(p_observacion, '')), '');
    v_c        fac.caja_sesion;
    v_estado   varchar;
    v_formas   integer[] := '{}';
    v_montos   numeric[] := '{}';
    v_linea    jsonb;
    v_valor    numeric;
    v_e        record;
    v_pos      integer;
    v_hay_dif  boolean := false;
    v_antes    jsonb;
BEGIN
    SELECT * INTO v_c FROM fac.caja_sesion c WHERE c.caja_sesion_id = p_id AND c.sucursal_id = p_sucursal_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51651', 'La caja no existe en esta sucursal.', 'NO_ENCONTRADO');
    END IF;
    IF v_c.usuario_id <> p_usuario_accion_id AND NOT seg.fn_usuario_es_administrador(p_usuario_accion_id) THEN
        PERFORM cfg.fn_error('51652', 'Solo el dueño de la caja o el administrador la cierran.', 'NO_AUTORIZADO');
    END IF;
    IF v_c.estado = 'CERRADA' THEN
        PERFORM cfg.fn_error('51653', 'La caja ya está cerrada.');
    END IF;
    IF v_obs IS NOT NULL AND length(v_obs) > 500 THEN
        PERFORM cfg.fn_error('51655', 'La observación admite hasta 500 caracteres.');
    END IF;
    IF p_contado IS NULL OR jsonb_typeof(p_contado) <> 'array' THEN
        PERFORM cfg.fn_error('51654', 'Lo contado no tiene el formato esperado.');
    END IF;
    FOR v_linea IN SELECT value FROM jsonb_array_elements(p_contado) LOOP
        IF jsonb_typeof(v_linea) <> 'object' THEN
            PERFORM cfg.fn_error('51654', 'Lo contado no tiene el formato esperado.');
        END IF;
        v_valor := fac.fn_json_numero(v_linea, 'forma_pago_id');
        IF v_valor IS NULL OR v_valor <> trunc(v_valor) OR v_valor < 1 OR v_valor > 2147483647
           OR v_valor::integer = ANY (v_formas) THEN
            PERFORM cfg.fn_error('51654', 'Lo contado no tiene el formato esperado (una fila por forma de pago).');
        END IF;
        v_formas := v_formas || v_valor::integer;
        v_valor := fac.fn_json_numero(v_linea, 'monto');
        IF v_valor IS NULL OR v_valor < 0 OR v_valor <> round(v_valor, 2) OR v_valor > 99999999.99 THEN
            PERFORM cfg.fn_error('51654', 'Lo contado debe ser 0 o más, con hasta 2 decimales.');
        END IF;
        v_montos := v_montos || v_valor;
    END LOOP;

    -- 2) Sucursal activa (no se desactiva con una caja abierta)
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);

    -- 3) La caja FOR UPDATE: las emisiones (FOR SHARE), salidas y anulaciones en curso terminan antes, y las que
    -- vengan después ya la ven cerrada. Lo esperado queda fijo desde aquí.
    SELECT c.estado INTO v_estado FROM fac.caja_sesion c WHERE c.caja_sesion_id = p_id FOR UPDATE;
    IF v_estado = 'CERRADA' THEN
        PERFORM cfg.fn_error('51653', 'La caja ya está cerrada.');
    END IF;

    FOR v_e IN SELECT * FROM fac.fn_caja_esperado(p_id) LOOP
        v_pos := array_position(v_formas, v_e.forma_pago_id);
        IF v_pos IS NULL THEN
            PERFORM cfg.fn_error('51654', 'Indique lo contado en ' || v_e.forma_pago || '.');
        END IF;
        IF v_montos[v_pos] <> v_e.esperado THEN
            v_hay_dif := true;
        END IF;
        INSERT INTO fac.caja_cierre_detalle (caja_sesion_id, forma_pago_id, esperado, contado)
        VALUES (p_id, v_e.forma_pago_id, v_e.esperado, v_montos[v_pos]);
        v_formas[v_pos] := NULL;
    END LOOP;
    IF EXISTS (SELECT 1 FROM unnest(v_formas) f WHERE f IS NOT NULL) THEN
        PERFORM cfg.fn_error('51654', 'Lo contado incluye una forma de pago sin cobros en esta caja.');
    END IF;
    IF v_hay_dif AND v_obs IS NULL THEN
        PERFORM cfg.fn_error('51655', 'Lo contado no coincide con lo esperado: escriba una observación que explique la '
            || 'diferencia.');
    END IF;

    v_antes := fac.fn_caja_json(p_id) - 'cuadre';
    UPDATE fac.caja_sesion
       SET estado = 'CERRADA', fecha_cierre = cfg.fn_ahora(), usuario_cierre_id = p_usuario_accion_id,
           observacion_cierre = v_obs
     WHERE caja_sesion_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'FAC-05', 'EDITAR', 'fac.caja_sesion', p_id,
        jsonb_build_object('antes', v_antes, 'despues', fac.fn_caja_json(p_id)), p_direccion_ip);
END
$$;

-- ---------- FAC-05 · Consulta (VER) ----------
-- La caja abierta del usuario (en cualquier sucursal), o NULL.
CREATE FUNCTION fac.fn_caja_actual(p_sucursal_id integer, p_usuario_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('cajaSesionId', c.caja_sesion_id, 'sucursalId', c.sucursal_id, 'sucursal', s.nombre,
                              'enEstaSucursal', c.sucursal_id = p_sucursal_id, 'fechaApertura', c.fecha_apertura)
    FROM fac.caja_sesion c JOIN cfg.sucursal s ON s.sucursal_id = c.sucursal_id
    WHERE c.usuario_id = p_usuario_id AND c.estado = 'ABIERTA'
$$;

-- Detalle de la sesión: lo esperado (en vivo si está abierta; congelado si está cerrada), documentos, salidas y
-- documentos del dueño emitidos sin caja mientras estuvo abierta. Solo el dueño o el administrador.
CREATE FUNCTION fac.fn_caja_detalle(p_sucursal_id integer, p_id integer, p_usuario_id integer)
RETURNS jsonb
LANGUAGE plpgsql
STABLE
AS $$
DECLARE
    v_c       fac.caja_sesion;
    v_admin   boolean := seg.fn_usuario_es_administrador(p_usuario_id);
    v_formas  jsonb;
    v_salidas numeric;
    v_ef      numeric;
BEGIN
    v_c := fac.fn_caja_obtener(p_sucursal_id, p_id, p_usuario_id);
    SELECT coalesce(sum(s.monto), 0) INTO v_salidas FROM fac.caja_salida s
    WHERE s.caja_sesion_id = p_id AND s.estado = 'VIGENTE';

    IF v_c.estado = 'ABIERTA' THEN
        SELECT jsonb_agg(jsonb_build_object('formaPagoId', e.forma_pago_id, 'formaPago', e.forma_pago,
                                            'esEfectivo', e.es_efectivo, 'esperado', e.esperado, 'contado', NULL,
                                            'diferencia', NULL) ORDER BY e.es_efectivo DESC, e.forma_pago)
          INTO v_formas FROM fac.fn_caja_esperado(p_id) e;
        v_ef := fac.fn_caja_efectivo_esperado(p_id);
    ELSE
        SELECT jsonb_agg(jsonb_build_object('formaPagoId', d.forma_pago_id, 'formaPago', f.nombre,
                                            'esEfectivo', f.es_efectivo, 'esperado', d.esperado, 'contado', d.contado,
                                            'diferencia', d.diferencia) ORDER BY f.es_efectivo DESC, f.nombre)
          INTO v_formas
        FROM fac.caja_cierre_detalle d JOIN cat.forma_pago f ON f.forma_pago_id = d.forma_pago_id
        WHERE d.caja_sesion_id = p_id;
        SELECT d.esperado INTO v_ef
        FROM fac.caja_cierre_detalle d JOIN cat.forma_pago f ON f.forma_pago_id = d.forma_pago_id AND f.es_efectivo
        WHERE d.caja_sesion_id = p_id;
    END IF;

    RETURN jsonb_build_object(
        'cajaSesionId', v_c.caja_sesion_id,
        'sucursal', (SELECT s.nombre FROM cfg.sucursal s WHERE s.sucursal_id = v_c.sucursal_id),
        'usuarioId', v_c.usuario_id,
        'usuarioNombre', (SELECT u.nombre_completo FROM seg.usuario u WHERE u.usuario_id = v_c.usuario_id),
        'fechaApertura', v_c.fecha_apertura, 'montoApertura', v_c.monto_apertura, 'estado', v_c.estado,
        'fechaCierre', v_c.fecha_cierre,
        'usuarioCierre', (SELECT u.nombre_completo FROM seg.usuario u WHERE u.usuario_id = v_c.usuario_cierre_id),
        'observacionCierre', v_c.observacion_cierre,
        'esPropia', v_c.usuario_id = p_usuario_id,
        'puedeCerrar', v_c.estado = 'ABIERTA' AND (v_c.usuario_id = p_usuario_id OR v_admin),
        'puedeRegistrarSalidas', v_c.estado = 'ABIERTA' AND v_c.usuario_id = p_usuario_id,
        'puedeAnularSalidas', v_c.estado = 'ABIERTA' AND (v_c.usuario_id = p_usuario_id OR v_admin),
        -- Efectivo: lo cobrado se deduce del esperado (congelado al cerrar), para que el cuadre no cambie después.
        'efectivo', jsonb_build_object('apertura', v_c.monto_apertura, 'cobrado', v_ef - v_c.monto_apertura + v_salidas,
                                       'salidas', v_salidas, 'esperado', v_ef),
        'formas', coalesce(v_formas, '[]'::jsonb),
        'documentos', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'documentoId', d.documento_id, 'tipo', d.tipo, 'numeroDocumento', d.numero_documento,
                       'fecha', d.fecha, 'clienteNombre', d.cliente_nombre, 'total', d.total, 'estado', d.estado,
                       'efectivo', (SELECT coalesce(sum(x.monto), 0) FROM fac.documento_pago x
                                    JOIN cat.forma_pago f ON f.forma_pago_id = x.forma_pago_id AND f.es_efectivo
                                    WHERE x.documento_id = d.documento_id))
                     ORDER BY d.fecha, d.documento_id), '[]'::jsonb)
            FROM fac.documento d WHERE d.caja_sesion_id = p_id),
        'salidas', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'cajaSalidaId', s.caja_salida_id, 'tipo', s.tipo, 'fecha', s.fecha, 'monto', s.monto,
                       'concepto', s.concepto, 'estado', s.estado, 'motivoAnulacion', s.motivo_anulacion,
                       'documento', (SELECT fac.fn_documento_nombre(d.tipo, d.numero_documento)
                                     FROM fac.documento d WHERE d.documento_id = s.documento_id),
                       'egresoId', e.egreso_id, 'egresoEstado', e.estado, 'categoria', g.nombre)
                     ORDER BY s.fecha, s.caja_salida_id), '[]'::jsonb)
            FROM fac.caja_salida s
            LEFT JOIN egr.egreso e ON e.caja_salida_id = s.caja_salida_id
            LEFT JOIN cat.categoria_gasto g ON g.categoria_gasto_id = e.categoria_gasto_id
            WHERE s.caja_sesion_id = p_id),
        'sinCaja', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'documentoId', d.documento_id, 'tipo', d.tipo, 'numeroDocumento', d.numero_documento,
                       'fecha', d.fecha, 'clienteNombre', d.cliente_nombre, 'total', d.total, 'estado', d.estado)
                     ORDER BY d.fecha, d.documento_id), '[]'::jsonb)
            FROM fac.documento d
            WHERE d.caja_sesion_id IS NULL AND d.usuario_creacion_id = v_c.usuario_id AND d.sucursal_id = v_c.sucursal_id
              AND d.fecha >= v_c.fecha_apertura AND d.fecha <= coalesce(v_c.fecha_cierre, cfg.fn_ahora())));
END
$$;

-- Sesiones de la sucursal: las del usuario o, si es administrador, todas. Más reciente primero, con tope.
CREATE FUNCTION fac.fn_caja_listar(p_sucursal_id integer, p_usuario_id integer, p_desde date, p_hasta date,
                                   p_estado varchar, p_limite integer)
RETURNS TABLE (
    caja_sesion_id     integer,
    usuario_id         integer,
    usuario_nombre     varchar,
    fecha_apertura     timestamp,
    monto_apertura     numeric,
    estado             varchar,
    fecha_cierre       timestamp,
    usuario_cierre     varchar,
    efectivo_esperado  numeric,
    diferencia         numeric,
    total_filas        bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT c.caja_sesion_id, c.usuario_id, u.nombre_completo, c.fecha_apertura::timestamp, c.monto_apertura, c.estado,
           c.fecha_cierre::timestamp, uc.nombre_completo,
           CASE WHEN c.estado = 'ABIERTA' THEN fac.fn_caja_efectivo_esperado(c.caja_sesion_id)
                ELSE (SELECT d.esperado FROM fac.caja_cierre_detalle d
                      JOIN cat.forma_pago f ON f.forma_pago_id = d.forma_pago_id AND f.es_efectivo
                      WHERE d.caja_sesion_id = c.caja_sesion_id) END,
           (SELECT sum(d.diferencia) FROM fac.caja_cierre_detalle d WHERE d.caja_sesion_id = c.caja_sesion_id),
           count(*) OVER ()
    FROM fac.caja_sesion c
    JOIN seg.usuario u ON u.usuario_id = c.usuario_id
    LEFT JOIN seg.usuario uc ON uc.usuario_id = c.usuario_cierre_id
    WHERE c.sucursal_id = p_sucursal_id
      AND (c.usuario_id = p_usuario_id OR seg.fn_usuario_es_administrador(p_usuario_id))
      AND (p_desde IS NULL OR c.fecha_apertura::date >= p_desde)
      AND (p_hasta IS NULL OR c.fecha_apertura::date <= p_hasta)
      AND (p_estado IS NULL OR c.estado = p_estado)
    ORDER BY c.fecha_apertura DESC, c.caja_sesion_id DESC
    LIMIT p_limite
$$;

-- ---------- FAC-05 · Cuadre o corte parcial (IMPRIMIR) ----------
-- Con la caja abierta es un corte parcial ("CORTE PARCIAL — NO ES CIERRE", lo pone la pantalla). Queda en la bitácora.
CREATE FUNCTION fac.fn_caja_imprimir(p_sucursal_id integer, p_id integer, p_usuario_accion_id integer,
                                     p_direccion_ip varchar)
RETURNS jsonb
LANGUAGE plpgsql
AS $$
DECLARE
    v_detalle jsonb;
BEGIN
    v_detalle := fac.fn_caja_detalle(p_sucursal_id, p_id, p_usuario_accion_id);
    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'FAC-05', 'IMPRIMIR', 'fac.caja_sesion', p_id,
        jsonb_build_object('corteParcial', v_detalle ->> 'estado' = 'ABIERTA'), p_direccion_ip);
    RETURN jsonb_build_object(
        'encabezado', cli.fn_encabezado_impresion(p_sucursal_id),
        'corteParcial', v_detalle ->> 'estado' = 'ABIERTA',
        'impreso', cfg.fn_ahora(),
        'caja', v_detalle);
END
$$;

-- ---------- FAC-01 · Emitir: el documento queda en la caja abierta del emisor ----------
CREATE OR REPLACE FUNCTION fac.fn_documento_emitir(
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
    v_caja         record;
    v_caja_id      integer;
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

    -- ---- 3) Caja abierta del emisor, FOR SHARE: su cierre espera a esta emisión y, si la cerraron antes, ya no se
    -- encuentra. Abierta en otra sucursal: lo de esta va sin caja (con CAJA_OBLIGATORIA = SI se rechaza). ----
    SELECT c.caja_sesion_id, c.sucursal_id, s.nombre AS sucursal INTO v_caja
    FROM fac.caja_sesion c JOIN cfg.sucursal s ON s.sucursal_id = c.sucursal_id
    WHERE c.usuario_id = p_usuario_accion_id AND c.estado = 'ABIERTA'
    FOR SHARE OF c;
    IF FOUND AND v_caja.sucursal_id = p_sucursal_id THEN
        v_caja_id := v_caja.caja_sesion_id;
    ELSIF cfg.fn_parametro_valor('CAJA_OBLIGATORIA') = 'SI' THEN
        IF FOUND THEN
            PERFORM cfg.fn_error('51605', 'La caja es obligatoria y su caja está abierta en la sucursal ' || v_caja.sucursal
                || ': emita desde esa sucursal o cierre esa caja y abra una aquí.');
        END IF;
        PERFORM cfg.fn_error('51605', 'La caja es obligatoria: abra su caja para emitir documentos.');
    END IF;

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
            SELECT s.nombre::varchar AS descripcion, s.precio::numeric AS precio, s.activo, s.impuesto_id,
                   im.codigo::varchar AS codigo, im.porcentaje::numeric AS porcentaje, false AS controla,
                   NULL::numeric AS costo
              INTO v_a
              FROM cat.servicio s JOIN cat.impuesto im ON im.impuesto_id = s.impuesto_id
             WHERE s.servicio_id = v_serv[i];
            IF NOT FOUND OR NOT v_a.activo THEN
                PERFORM cfg.fn_error('51622', v_prefijo || 'el servicio no existe o está inactivo.');
            END IF;
        ELSE
            SELECT (a.nombre || coalesce(' ' || a.presentacion, ''))::varchar AS descripcion, a.precio::numeric AS precio,
                   a.activo, a.impuesto_id, im.codigo::varchar AS codigo, im.porcentaje::numeric AS porcentaje,
                   a.controla_inventario AS controla, a.costo_promedio::numeric AS costo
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
                               total, sin_stock, caja_sesion_id, usuario_creacion_id)
    VALUES (p_sucursal_id, v_tipo, v_td.tipo_documento_id, v_cai.cai_id, v_numero, v_numero_doc, v_paciente_id,
            v_nombre, v_rtn, v_medico_id, p_atencion_id, v_calcula_isv, v_p15, v_p18, v_subtotal, v_descuento, v_exento,
            v_gravado_15, v_gravado_18, v_isv_15, v_isv_18, v_total, v_sin_stock, v_caja_id, p_usuario_accion_id)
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

-- ---------- FAC-04 · Devolución del efectivo al anular ----------
-- Qué pasa con el efectivo del documento si lo anula este usuario, según el estado actual (sin bloqueos; la
-- anulación lo vuelve a calcular con las cajas bloqueadas):
--   SIN_EFECTIVO  no cobró en efectivo;
--   CAJA_ABIERTA  su caja sigue abierta: el esperado baja solo (51659 si quedaría en negativo);
--   DEVOLUCION    salida de devolución en la caja abierta del usuario en esta sucursal (51658 si no alcanza);
--   SIN_CAJA      el usuario no tiene caja abierta en esta sucursal: con CAJA_OBLIGATORIA = SI, 51657; con NO, se
--                 anula sin salida.
-- Devuelve {efectivo, modo, cajaSesionId, codigo, impedimento}.
CREATE FUNCTION fac.fn_documento_devolucion(p_sucursal_id integer, p_id integer, p_usuario_id integer)
RETURNS jsonb
LANGUAGE plpgsql
STABLE
AS $$
DECLARE
    v_efectivo numeric;
    v_caja     fac.caja_sesion;
    v_propia   integer;
    v_esperado numeric;
    v_numero   varchar;
BEGIN
    SELECT coalesce(sum(x.monto), 0) INTO v_efectivo
    FROM fac.documento_pago x JOIN cat.forma_pago f ON f.forma_pago_id = x.forma_pago_id AND f.es_efectivo
    WHERE x.documento_id = p_id;
    IF v_efectivo = 0 THEN
        RETURN jsonb_build_object('efectivo', 0, 'modo', 'SIN_EFECTIVO', 'cajaSesionId', NULL);
    END IF;

    SELECT c.* INTO v_caja
    FROM fac.documento d JOIN fac.caja_sesion c ON c.caja_sesion_id = d.caja_sesion_id
    WHERE d.documento_id = p_id;
    IF FOUND AND v_caja.estado = 'ABIERTA' THEN
        v_esperado := fac.fn_caja_efectivo_esperado(v_caja.caja_sesion_id);
        IF v_esperado < v_efectivo THEN
            RETURN jsonb_build_object('efectivo', v_efectivo, 'modo', 'CAJA_ABIERTA', 'cajaSesionId', v_caja.caja_sesion_id,
                'codigo', '51659',
                'impedimento', 'El documento cobró ' || fac.fn_lempiras(v_efectivo) || ' en efectivo y su caja (N.º '
                    || v_caja.caja_sesion_id || ') solo tiene ' || fac.fn_lempiras(v_esperado)
                    || ': anularlo dejaría el efectivo esperado en negativo.');
        END IF;
        RETURN jsonb_build_object('efectivo', v_efectivo, 'modo', 'CAJA_ABIERTA', 'cajaSesionId', v_caja.caja_sesion_id);
    END IF;

    SELECT c.caja_sesion_id INTO v_propia FROM fac.caja_sesion c
    WHERE c.usuario_id = p_usuario_id AND c.estado = 'ABIERTA' AND c.sucursal_id = p_sucursal_id;
    IF v_propia IS NOT NULL THEN
        v_esperado := fac.fn_caja_efectivo_esperado(v_propia);
        IF v_esperado < v_efectivo THEN
            RETURN jsonb_build_object('efectivo', v_efectivo, 'modo', 'DEVOLUCION', 'cajaSesionId', v_propia,
                'codigo', '51658',
                'impedimento', 'Hay que devolver ' || fac.fn_lempiras(v_efectivo) || ' en efectivo y su caja solo tiene '
                    || fac.fn_lempiras(v_esperado) || '.');
        END IF;
        RETURN jsonb_build_object('efectivo', v_efectivo, 'modo', 'DEVOLUCION', 'cajaSesionId', v_propia);
    END IF;

    IF cfg.fn_parametro_valor('CAJA_OBLIGATORIA') = 'SI' THEN
        SELECT d.numero_documento INTO v_numero FROM fac.documento d WHERE d.documento_id = p_id;
        RETURN jsonb_build_object('efectivo', v_efectivo, 'modo', 'SIN_CAJA', 'cajaSesionId', NULL, 'codigo', '51657',
            'impedimento', 'La caja es obligatoria: abra su caja en esta sucursal para devolver el efectivo ('
                || fac.fn_lempiras(v_efectivo) || ').');
    END IF;
    RETURN jsonb_build_object('efectivo', v_efectivo, 'modo', 'SIN_CAJA', 'cajaSesionId', NULL);
END
$$;

-- Anulación con la devolución del efectivo (la Fase 6B dejó la liga). Devuelve {efectivo, cajaSesionId, devolucion}:
-- devolucion = {modo, cajaSesionId, cajaSalidaId, monto} (ver fac.fn_documento_devolucion).
CREATE OR REPLACE FUNCTION fac.fn_documento_anular(p_sucursal_id integer, p_id integer, p_motivo varchar,
                                                   p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS jsonb
LANGUAGE plpgsql
AS $$
DECLARE
    v_hoy       date := cfg.fn_ahora()::date;
    v_motivo    varchar := nullif(btrim(coalesce(p_motivo, '')), '');
    v_doc       record;
    v_estado    varchar;
    v_articulos integer[];
    v_antes     jsonb;
    v_l         record;
    v_dev       jsonb;
    v_salida    integer;
BEGIN
    SELECT d.tipo, d.fecha::date AS fecha, d.sucursal_id, d.estado, d.numero_documento, d.caja_sesion_id, s.nombre AS sucursal
      INTO v_doc
    FROM fac.documento d JOIN cfg.sucursal s ON s.sucursal_id = d.sucursal_id
    WHERE d.documento_id = p_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51631', 'El documento no existe en esta sucursal.', 'NO_ENCONTRADO');
    END IF;
    IF v_doc.sucursal_id <> p_sucursal_id THEN
        PERFORM cfg.fn_error('51632', fac.fn_documento_nombre(v_doc.tipo, v_doc.numero_documento) || ' se emitió en la '
            || 'sucursal ' || v_doc.sucursal || ': solo se anula desde esa sucursal.');
    END IF;
    IF v_motivo IS NULL OR length(v_motivo) > 500 THEN
        PERFORM cfg.fn_error('51633', 'El motivo de la anulación es obligatorio (hasta 500 caracteres).');
    END IF;
    IF v_doc.estado = 'ANULADO' THEN
        PERFORM cfg.fn_error('51634', 'El documento ya está anulado.');
    END IF;
    IF v_doc.tipo = 'FACTURA' AND date_trunc('month', v_doc.fecha) <> date_trunc('month', v_hoy) THEN
        PERFORM cfg.fn_error('51635', 'La factura ' || v_doc.numero_documento || ' es de ' || to_char(v_doc.fecha, 'MM/YYYY')
            || ': una factura SAR solo se anula en su mes de emisión.');
    END IF;

    -- 1) Mes abierto: el del documento y el de hoy (los movimientos llevan la hora de registro)
    PERFORM cfg.fn_periodo_verificar_abierto(v_doc.fecha);
    IF date_trunc('month', v_doc.fecha) <> date_trunc('month', v_hoy) THEN
        PERFORM cfg.fn_periodo_verificar_abierto(v_hoy);
    END IF;

    -- 2) Sucursal activa
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);

    -- 3) Sesiones de caja: el candado de la caja de quien anula (nadie la abre mientras tanto) y, por id, la caja
    -- del documento y la caja abierta de quien anula en esta sucursal, FOR UPDATE (un cierre o una salida en curso
    -- terminan antes, y el esperado no cambia hasta el final).
    PERFORM pg_advisory_xact_lock(hashtext('fac.caja_sesion'), p_usuario_accion_id);
    PERFORM 1 FROM fac.caja_sesion c
    WHERE c.caja_sesion_id = v_doc.caja_sesion_id
       OR (c.usuario_id = p_usuario_accion_id AND c.estado = 'ABIERTA' AND c.sucursal_id = p_sucursal_id)
    ORDER BY c.caja_sesion_id
    FOR UPDATE;

    -- 6) El documento; el estado se vuelve a leer con el bloqueo (dos anulaciones a la vez: entra solo una)
    SELECT d.estado INTO v_estado FROM fac.documento d WHERE d.documento_id = p_id FOR UPDATE;
    IF v_estado = 'ANULADO' THEN
        PERFORM cfg.fn_error('51634', 'El documento ya está anulado.');
    END IF;

    -- Devolución del efectivo, con las cajas ya bloqueadas
    v_dev := fac.fn_documento_devolucion(p_sucursal_id, p_id, p_usuario_accion_id);
    IF v_dev ->> 'codigo' IS NOT NULL THEN
        PERFORM cfg.fn_error(v_dev ->> 'codigo', v_dev ->> 'impedimento');
    END IF;

    -- 9) Artículos FOR SHARE y existencias FOR UPDATE, por articulo_id (solo los que movieron inventario)
    SELECT array_agg(DISTINCT l.articulo_id ORDER BY l.articulo_id) INTO v_articulos
    FROM fac.documento_linea l WHERE l.documento_id = p_id AND l.controla_inventario;
    IF v_articulos IS NOT NULL THEN
        PERFORM 1 FROM cat.articulo a WHERE a.articulo_id = ANY (v_articulos) ORDER BY a.articulo_id FOR SHARE;
        PERFORM inv.fn_existencias_bloquear(p_sucursal_id, v_articulos);
    END IF;

    v_antes := fac.fn_documento_json(p_id);

    FOR v_l IN SELECT l.articulo_id, l.cantidad, l.costo_unitario FROM fac.documento_linea l
               WHERE l.documento_id = p_id AND l.controla_inventario ORDER BY l.orden LOOP
        PERFORM inv.fn_movimiento_aplicar(p_sucursal_id, v_l.articulo_id, 'DEV_ANULACION', v_l.cantidad, v_l.costo_unitario,
                                          'fac.documento', p_id, p_usuario_accion_id);
    END LOOP;

    UPDATE fac.documento
       SET estado = 'ANULADO', motivo_anulacion = v_motivo, fecha_anulacion = cfg.fn_ahora(),
           usuario_anulacion_id = p_usuario_accion_id
     WHERE documento_id = p_id;

    -- 7) La salida de devolución en la caja de quien anula
    IF v_dev ->> 'modo' = 'DEVOLUCION' THEN
        INSERT INTO fac.caja_salida (caja_sesion_id, tipo, monto, concepto, documento_id, usuario_creacion_id)
        VALUES ((v_dev ->> 'cajaSesionId')::integer, 'DEVOLUCION', (v_dev ->> 'efectivo')::numeric,
                'Devolución · ' || fac.fn_documento_nombre(v_doc.tipo, v_doc.numero_documento) || ' anulado', p_id,
                p_usuario_accion_id)
        RETURNING caja_salida_id INTO v_salida;
    END IF;
    v_dev := jsonb_build_object('modo', v_dev ->> 'modo', 'cajaSesionId', (v_dev ->> 'cajaSesionId')::integer,
                                'cajaSalidaId', v_salida, 'monto', (v_dev ->> 'efectivo')::numeric);

    -- 10) El egreso de las líneas no cobradas
    PERFORM 1 FROM egr.egreso e WHERE e.origen = 'DOCUMENTO' AND e.origen_id = p_id FOR UPDATE;
    UPDATE egr.egreso
       SET estado = 'ANULADO', motivo_anulacion = v_motivo, fecha_anulacion = cfg.fn_ahora(),
           usuario_anulacion_id = p_usuario_accion_id
     WHERE origen = 'DOCUMENTO' AND origen_id = p_id AND estado = 'VIGENTE';

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'FAC-04', 'ANULAR', 'fac.documento', p_id,
        jsonb_build_object('antes', v_antes, 'despues', fac.fn_documento_json(p_id), 'devolucion', v_dev), p_direccion_ip);

    RETURN jsonb_build_object('efectivo', v_dev -> 'monto', 'cajaSesionId', v_doc.caja_sesion_id, 'devolucion', v_dev);
END
$$;

-- ---------- EGR-01: el gasto de una salida de caja ----------
-- Referencia en el listado ("Salida de caja N.º 7") y sin edición de fecha y monto. Misma firma y columnas.
CREATE OR REPLACE FUNCTION egr.fn_egreso_listar(p_sucursal_id integer, p_desde date, p_hasta date, p_origen varchar,
                                                p_categoria_gasto_id integer, p_proveedor_id integer, p_estado varchar,
                                                p_texto varchar, p_limite integer, p_id integer DEFAULT NULL)
RETURNS TABLE (
    egreso_id             integer,
    origen                varchar,
    origen_id             integer,
    origen_referencia     varchar,
    categoria_gasto_id    integer,
    categoria_nombre      varchar,
    fecha                 date,
    proveedor_id          integer,
    proveedor_nombre      varchar,
    numero_documento      varchar,
    descripcion           varchar,
    monto                 numeric,
    estado                varchar,
    motivo_anulacion      varchar,
    fecha_anulacion       timestamp,
    usuario_anulacion     varchar,
    usuario_nombre        varchar,
    fecha_creacion        timestamp,
    fecha_modificacion    timestamp,
    usuario_modificacion  varchar,
    comprobante_id        integer,
    comprobante_nombre    varchar,
    comprobante_tipo      varchar,
    comprobantes          bigint,
    mes_cerrado           boolean,
    editable_fecha_monto  boolean,
    total_filas           bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT e.egreso_id, e.origen, e.origen_id,
           coalesce(egr.fn_egreso_origen_referencia(e.origen, e.origen_id),
                    CASE WHEN e.caja_salida_id IS NOT NULL THEN ('Salida de caja N.º ' || e.caja_salida_id)::varchar END),
           e.categoria_gasto_id, g.nombre, e.fecha, e.proveedor_id, p.nombre, e.numero_documento, e.descripcion,
           e.monto, e.estado, e.motivo_anulacion, e.fecha_anulacion::timestamp, ua.nombre_completo, u.nombre_completo,
           e.fecha_creacion::timestamp, e.fecha_modificacion::timestamp, um.nombre_completo,
           cv.egreso_comprobante_id, cv.nombre_archivo, cv.tipo_mime,
           (SELECT count(*) FROM egr.egreso_comprobante x WHERE x.egreso_id = e.egreso_id),
           egr.fn_mes_cerrado(e.fecha),
           (e.origen = 'MANUAL' AND e.estado = 'VIGENTE' AND e.caja_salida_id IS NULL
            AND date_trunc('month', e.fecha) = date_trunc('month', cfg.fn_ahora()::date)
            AND NOT egr.fn_mes_cerrado(e.fecha)),
           count(*) OVER ()
    FROM egr.egreso e
    JOIN cat.categoria_gasto g ON g.categoria_gasto_id = e.categoria_gasto_id
    JOIN seg.usuario u ON u.usuario_id = e.usuario_creacion_id
    LEFT JOIN cat.proveedor p ON p.proveedor_id = e.proveedor_id
    LEFT JOIN seg.usuario ua ON ua.usuario_id = e.usuario_anulacion_id
    LEFT JOIN seg.usuario um ON um.usuario_id = e.usuario_modificacion_id
    LEFT JOIN egr.egreso_comprobante cv ON cv.egreso_id = e.egreso_id AND cv.vigente
    WHERE e.sucursal_id = p_sucursal_id
      AND ((p_id IS NOT NULL AND e.egreso_id = p_id)
           OR (p_id IS NULL AND (p_desde IS NULL OR e.fecha >= p_desde)
                            AND (p_hasta IS NULL OR e.fecha <= p_hasta)
                            AND (p_origen IS NULL OR e.origen = p_origen)
                            AND (p_categoria_gasto_id IS NULL OR e.categoria_gasto_id = p_categoria_gasto_id)
                            AND (p_proveedor_id IS NULL OR e.proveedor_id = p_proveedor_id)
                            AND (p_estado IS NULL OR e.estado = p_estado)
                            AND cfg.fn_texto_contiene(concat_ws(' ', e.descripcion, e.numero_documento), p_texto)))
    ORDER BY e.fecha DESC, e.egreso_id DESC
    LIMIT p_limite
$$;

-- ---------- EGR-01: el gasto de una salida no cambia fecha ni monto (51731) ni se anula aquí (51732) ----------
CREATE OR REPLACE FUNCTION egr.fn_gasto_editar(
    p_sucursal_id         integer,
    p_id                  integer,
    p_categoria_gasto_id  integer,
    p_fecha               date,
    p_monto               numeric,
    p_proveedor_id        integer,
    p_numero_documento    varchar,
    p_descripcion         varchar,
    p_usuario_accion_id   integer,
    p_direccion_ip        varchar
)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_hoy            date := cfg.fn_ahora()::date;
    v_e              egr.egreso;
    v_bloqueado      egr.egreso;
    v_numero         varchar;
    v_descripcion    varchar := btrim(coalesce(p_descripcion, ''));
    v_cambia_fecha   boolean;
    v_cambia_datos   boolean;
    v_proveedor      varchar;
    v_antes          jsonb;
BEGIN
    v_e := egr.fn_gasto_obtener(p_sucursal_id, p_id);
    IF v_e.estado = 'ANULADO' THEN
        PERFORM cfg.fn_error('51712', 'El gasto está anulado: no se modifica.');
    END IF;
    v_numero := egr.fn_gasto_validar(p_categoria_gasto_id, p_fecha, p_monto, p_proveedor_id, p_numero_documento,
                                     p_descripcion);

    v_cambia_fecha := p_fecha <> v_e.fecha OR p_monto <> v_e.monto;
    v_cambia_datos := v_cambia_fecha OR p_categoria_gasto_id <> v_e.categoria_gasto_id
        OR p_proveedor_id IS DISTINCT FROM v_e.proveedor_id
        OR upper(v_numero) IS DISTINCT FROM upper(v_e.numero_documento)
        OR v_numero IS DISTINCT FROM v_e.numero_documento;

    IF NOT v_cambia_datos AND v_descripcion = v_e.descripcion THEN
        RETURN;
    END IF;

    IF v_cambia_fecha AND v_e.caja_salida_id IS NOT NULL THEN
        PERFORM cfg.fn_error('51731', 'Este gasto es de la salida de caja N.º ' || v_e.caja_salida_id
            || ': la fecha y el monto no cambian.');
    END IF;
    IF v_cambia_fecha AND (date_trunc('month', v_e.fecha) <> date_trunc('month', v_hoy)
                           OR date_trunc('month', p_fecha) <> date_trunc('month', v_hoy)) THEN
        PERFORM cfg.fn_error('51713', 'La fecha y el monto solo se editan en un gasto del mes en curso, y la fecha nueva '
            || 'también debe ser del mes en curso.');
    END IF;

    -- 1) Mes del gasto abierto (y el de la fecha nueva), solo si cambia algo más que la descripción
    IF v_cambia_datos THEN
        PERFORM cfg.fn_periodo_verificar_abierto(v_e.fecha);
        IF date_trunc('month', p_fecha) <> date_trunc('month', v_e.fecha) THEN
            PERFORM cfg.fn_periodo_verificar_abierto(p_fecha);
        END IF;
    END IF;

    -- 2) Sucursal activa
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);

    IF v_cambia_datos THEN
        IF p_categoria_gasto_id <> v_e.categoria_gasto_id THEN
            PERFORM egr.fn_gasto_categoria_verificar(p_categoria_gasto_id);
        END IF;
        IF p_proveedor_id IS NOT NULL THEN
            IF p_proveedor_id IS DISTINCT FROM v_e.proveedor_id THEN
                v_proveedor := egr.fn_gasto_proveedor_verificar(p_proveedor_id);
            ELSE
                SELECT p.nombre INTO v_proveedor FROM cat.proveedor p WHERE p.proveedor_id = p_proveedor_id;
            END IF;
        END IF;
        -- 8) Candado del par (si cambia el proveedor o el número)
        IF p_proveedor_id IS NOT NULL AND v_numero IS NOT NULL
           AND (p_proveedor_id IS DISTINCT FROM v_e.proveedor_id
                OR upper(v_numero) IS DISTINCT FROM upper(v_e.numero_documento)) THEN
            PERFORM egr.fn_documento_par_bloquear(p_proveedor_id, v_numero);
            PERFORM egr.fn_documento_par_verificar(p_proveedor_id, v_proveedor, v_numero, p_id);
        END IF;
    END IF;

    -- 10) El egreso; si otro lo cambió o anuló mientras tanto, se pide repetir
    SELECT * INTO v_bloqueado FROM egr.egreso e WHERE e.egreso_id = p_id FOR UPDATE;
    IF v_bloqueado.estado = 'ANULADO' THEN
        PERFORM cfg.fn_error('51712', 'El gasto está anulado: no se modifica.');
    END IF;
    IF v_bloqueado.fecha <> v_e.fecha OR v_bloqueado.monto <> v_e.monto
       OR v_bloqueado.categoria_gasto_id <> v_e.categoria_gasto_id
       OR v_bloqueado.proveedor_id IS DISTINCT FROM v_e.proveedor_id
       OR v_bloqueado.numero_documento IS DISTINCT FROM v_e.numero_documento THEN
        PERFORM cfg.fn_error('51718', 'El gasto cambió mientras se guardaba: vuelva a abrirlo e intente de nuevo.');
    END IF;

    v_antes := egr.fn_egreso_json(p_id);
    UPDATE egr.egreso
       SET categoria_gasto_id = p_categoria_gasto_id, fecha = p_fecha, monto = p_monto, proveedor_id = p_proveedor_id,
           numero_documento = v_numero, descripcion = v_descripcion, fecha_modificacion = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE egreso_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'EGR-01', 'EDITAR', 'egr.egreso', p_id,
        jsonb_build_object('antes', v_antes, 'despues', egr.fn_egreso_json(p_id)), p_direccion_ip);
END
$$;

CREATE OR REPLACE FUNCTION egr.fn_gasto_anular(p_sucursal_id integer, p_id integer, p_motivo varchar, p_usuario_accion_id integer,
                                    p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_motivo varchar := nullif(btrim(coalesce(p_motivo, '')), '');
    v_e      egr.egreso;
    v_estado varchar;
    v_antes  jsonb;
BEGIN
    v_e := egr.fn_gasto_obtener(p_sucursal_id, p_id);
    IF v_motivo IS NULL OR length(v_motivo) > 500 THEN
        PERFORM cfg.fn_error('51714', 'El motivo de la anulación es obligatorio (hasta 500 caracteres).');
    END IF;
    IF v_e.estado = 'ANULADO' THEN
        PERFORM cfg.fn_error('51712', 'El gasto ya está anulado.');
    END IF;
    IF v_e.caja_salida_id IS NOT NULL THEN
        PERFORM cfg.fn_error('51732', 'Este gasto es de la salida de caja N.º ' || v_e.caja_salida_id
            || ': se anula anulando la salida en Caja.');
    END IF;

    PERFORM cfg.fn_periodo_verificar_abierto(v_e.fecha);
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);

    SELECT e.estado INTO v_estado FROM egr.egreso e WHERE e.egreso_id = p_id FOR UPDATE;
    IF v_estado = 'ANULADO' THEN
        PERFORM cfg.fn_error('51712', 'El gasto ya está anulado.');
    END IF;

    v_antes := egr.fn_egreso_json(p_id);
    UPDATE egr.egreso
       SET estado = 'ANULADO', motivo_anulacion = v_motivo, fecha_anulacion = cfg.fn_ahora(),
           usuario_anulacion_id = p_usuario_accion_id
     WHERE egreso_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'EGR-01', 'ANULAR', 'egr.egreso', p_id,
        jsonb_build_object('antes', v_antes, 'despues', egr.fn_egreso_json(p_id)), p_direccion_ip);
END
$$;

-- ---------- CFG-06: no se desactiva una sucursal con una caja abierta ----------
CREATE OR REPLACE FUNCTION cfg.fn_sucursal_cambiar_estado(p_id integer, p_activo boolean, p_usuario_accion_id integer,
                                                          p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_s     cfg.sucursal;
    v_antes jsonb;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('cfg.fn_sucursal_cambiar_estado'));
    SELECT * INTO v_s FROM cfg.sucursal WHERE sucursal_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51136', 'La sucursal no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_s.activo = p_activo THEN
        RETURN;
    END IF;
    IF NOT p_activo AND NOT EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.activo AND s.sucursal_id <> p_id) THEN
        PERFORM cfg.fn_error('51138', 'Es la única sucursal activa: no se puede desactivar.');
    END IF;
    -- Con la sucursal FOR UPDATE, una apertura en curso (que la toma FOR SHARE) ya terminó y las siguientes esperan.
    IF NOT p_activo AND EXISTS (SELECT 1 FROM fac.caja_sesion c WHERE c.sucursal_id = p_id AND c.estado = 'ABIERTA') THEN
        PERFORM cfg.fn_error('51140', 'La sucursal tiene una caja abierta: ciérrela antes de desactivar la sucursal.');
    END IF;

    v_antes := cfg.fn_sucursal_json(p_id);
    UPDATE cfg.sucursal
       SET activo = p_activo, fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE sucursal_id = p_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CFG-06', CASE WHEN p_activo THEN 'ACTIVAR' ELSE 'DESACTIVAR' END,
        'cfg.sucursal', p_id, jsonb_build_object('antes', v_antes, 'despues', cfg.fn_sucursal_json(p_id)), p_direccion_ip);
END
$$;

-- ---------- Pantalla construida en la Fase 9B ----------
UPDATE seg.pantalla SET habilitada = true WHERE codigo = 'FAC-05';
