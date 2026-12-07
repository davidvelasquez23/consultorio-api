-- V010: CFG-03 Tipos de documento y CFG-02 Parámetros SAR (CAI) (especificación §4.2 y §6).
--   - Dos tipos fijos: FACTURA (SAR, numeración del CAI) y RECIBO (interno, serie propia).
--     Solo se edita el nombre; no se crean ni se desactivan (F3-8).
--   - Recibo: prefijo editable (RI- por defecto) y 6 dígitos fijos: RI-000001. El correlativo
--     solo sube; cada cambio de prefijo o correlativo queda en la bitácora y en
--     cfg.tipo_documento_cambio (REP-05 lo usa para explicar saltos). Nunca consume números SAR.
--   - Factura SAR: 000-001-01-00000001 = establecimiento-punto de emisión-tipo-número.
--   - CAI: formato XXXXXX-XXXXXX-XXXXXX-XXXXXX-XXXXXX-XX hexadecimal, en mayúsculas (F3-1).
--     Un CAI nuevo deja inactivo al anterior, que se conserva para reimprimir. Los rangos no
--     se cruzan entre CAIs del mismo establecimiento, punto y tipo. Fecha límite hoy o después.
--     El número siguiente arranca en el inicial y se corrige mientras no haya facturas (F3-2).
--     Solo se corrige el CAI activo y sin facturas emitidas.
--   - facturas_emitidas la sube la emisión de facturas (Fase 6) en su misma transacción.
-- Orden global de bloqueos: tipo de documento → CAI.
-- Errores 511xx.

-- ---------------------------------------------------------------------------
-- Tipos de documento
-- ---------------------------------------------------------------------------
CREATE TABLE cfg.tipo_documento (
    tipo_documento_id       integer      GENERATED ALWAYS AS IDENTITY,
    codigo                  varchar(20)  NOT NULL,
    nombre                  varchar(100) NOT NULL,
    es_fiscal               boolean      NOT NULL,
    prefijo                 varchar(10),
    digitos                 smallint,
    numero_siguiente        integer,
    fecha_creacion          timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_tipo_documento PRIMARY KEY (tipo_documento_id),
    CONSTRAINT uq_tipo_documento_codigo UNIQUE (codigo),
    CONSTRAINT fk_tipo_documento_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_tipo_documento_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_tipo_documento_codigo CHECK (codigo IN ('FACTURA', 'RECIBO')),
    CONSTRAINT ck_tipo_documento_nombre CHECK (btrim(nombre) <> ''),
    -- La factura SAR numera con su CAI; el recibo con su propia serie.
    CONSTRAINT ck_tipo_documento_numeracion CHECK (
        (es_fiscal AND prefijo IS NULL AND digitos IS NULL AND numero_siguiente IS NULL)
        OR (NOT es_fiscal AND prefijo ~ '^[A-Z0-9-]{1,10}$' AND digitos = 6
            AND numero_siguiente BETWEEN 1 AND 999999))
);

COMMENT ON TABLE cfg.tipo_documento IS 'Tipos de documento (CFG-03): FACTURA (SAR) y RECIBO (interno).';
COMMENT ON COLUMN cfg.tipo_documento.numero_siguiente IS 'Recibo: próximo número a emitir. Solo sube.';

INSERT INTO cfg.tipo_documento (codigo, nombre, es_fiscal, prefijo, digitos, numero_siguiente) VALUES
    ('FACTURA', 'Factura', true, NULL, NULL, NULL),
    ('RECIBO', 'Recibo interno', false, 'RI-', 6, 1);

-- Historial de cambios del prefijo y del correlativo (REP-05). Inmutable.
CREATE TABLE cfg.tipo_documento_cambio (
    tipo_documento_cambio_id integer      GENERATED ALWAYS AS IDENTITY,
    tipo_documento_id        integer      NOT NULL,
    campo                    varchar(20)  NOT NULL,
    valor_anterior           varchar(20)  NOT NULL,
    valor_nuevo              varchar(20)  NOT NULL,
    fecha                    timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_id               integer,
    CONSTRAINT pk_tipo_documento_cambio PRIMARY KEY (tipo_documento_cambio_id),
    CONSTRAINT fk_tipo_documento_cambio_tipo_documento_id FOREIGN KEY (tipo_documento_id) REFERENCES cfg.tipo_documento (tipo_documento_id),
    CONSTRAINT fk_tipo_documento_cambio_usuario_id FOREIGN KEY (usuario_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_tipo_documento_cambio_campo CHECK (campo IN ('PREFIJO', 'NUMERO_SIGUIENTE'))
);

CREATE INDEX ix_tipo_documento_cambio_tipo_documento_id_fecha ON cfg.tipo_documento_cambio (tipo_documento_id, fecha);

COMMENT ON TABLE cfg.tipo_documento_cambio IS
    'Cambios del prefijo y del correlativo del recibo (CFG-03). REP-05 los usa para explicar saltos.';

-- ---------------------------------------------------------------------------
-- CAI
-- ---------------------------------------------------------------------------
CREATE TABLE cfg.cai (
    cai_id                  integer      GENERATED ALWAYS AS IDENTITY,
    tipo_documento_id       integer      NOT NULL,
    cai                     char(37)     NOT NULL,
    establecimiento         char(3)      NOT NULL,
    punto_emision           char(3)      NOT NULL,
    tipo                    char(2)      NOT NULL,
    rango_inicial           integer      NOT NULL,
    rango_final             integer      NOT NULL,
    numero_siguiente        integer      NOT NULL,
    fecha_limite            date         NOT NULL,
    activo                  boolean      NOT NULL DEFAULT true,
    facturas_emitidas       integer      NOT NULL DEFAULT 0,
    fecha_creacion          timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id     integer,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_cai PRIMARY KEY (cai_id),
    CONSTRAINT uq_cai_cai UNIQUE (cai),
    CONSTRAINT fk_cai_tipo_documento_id FOREIGN KEY (tipo_documento_id) REFERENCES cfg.tipo_documento (tipo_documento_id),
    CONSTRAINT fk_cai_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_cai_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_cai_cai CHECK (cai ~ '^[0-9A-F]{6}(-[0-9A-F]{6}){4}-[0-9A-F]{2}$'),
    CONSTRAINT ck_cai_establecimiento CHECK (establecimiento ~ '^[0-9]{3}$'),
    CONSTRAINT ck_cai_punto_emision CHECK (punto_emision ~ '^[0-9]{3}$'),
    CONSTRAINT ck_cai_tipo CHECK (tipo ~ '^[0-9]{2}$'),
    CONSTRAINT ck_cai_rango CHECK (rango_inicial BETWEEN 1 AND 99999999 AND rango_final BETWEEN rango_inicial AND 99999999),
    -- numero_siguiente = rango_final + 1 significa rango agotado
    CONSTRAINT ck_cai_numero_siguiente CHECK (numero_siguiente BETWEEN rango_inicial AND rango_final + 1),
    CONSTRAINT ck_cai_facturas_emitidas CHECK (facturas_emitidas >= 0)
);

-- Un solo CAI activo por tipo de documento.
CREATE UNIQUE INDEX uq_cai_activo ON cfg.cai (tipo_documento_id) WHERE activo;
CREATE INDEX ix_cai_establecimiento_punto_tipo ON cfg.cai (establecimiento, punto_emision, tipo);

COMMENT ON TABLE cfg.cai IS 'CAI de la SAR (CFG-02). El anterior queda inactivo y se conserva para reimprimir.';
COMMENT ON COLUMN cfg.cai.facturas_emitidas IS 'Lo sube la emisión de facturas (Fase 6). Con facturas, el CAI no se corrige.';

-- ---------------------------------------------------------------------------
-- Formatos
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_numero_sar(p_establecimiento varchar, p_punto_emision varchar, p_tipo varchar, p_numero integer)
RETURNS varchar
LANGUAGE sql
IMMUTABLE
AS $$
    SELECT p_establecimiento || '-' || p_punto_emision || '-' || p_tipo || '-' || lpad(p_numero::text, 8, '0')
$$;

CREATE FUNCTION cfg.fn_numero_recibo(p_prefijo varchar, p_numero integer)
RETURNS varchar
LANGUAGE sql
IMMUTABLE
AS $$
    SELECT p_prefijo || lpad(p_numero::text, 6, '0')
$$;

-- ---------------------------------------------------------------------------
-- Tipos de documento: consulta y edición (CFG-03)
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_tipo_documento_json(p_tipo_documento_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('codigo', t.codigo, 'nombre', t.nombre, 'prefijo', t.prefijo,
                              'numeroSiguiente', t.numero_siguiente)
    FROM cfg.tipo_documento t
    WHERE t.tipo_documento_id = p_tipo_documento_id
$$;

-- Lista los tipos con el próximo número de ejemplo: el recibo con su serie, la factura con
-- su CAI activo (NULL si no hay CAI activo).
CREATE FUNCTION cfg.fn_tipo_documento_listar()
RETURNS TABLE (
    tipo_documento_id integer,
    codigo            varchar,
    nombre            varchar,
    es_fiscal         boolean,
    prefijo           varchar,
    digitos           smallint,
    numero_siguiente  integer,
    proximo_numero    varchar
)
LANGUAGE sql
STABLE
AS $$
    SELECT t.tipo_documento_id, t.codigo, t.nombre, t.es_fiscal, t.prefijo, t.digitos, t.numero_siguiente,
           CASE WHEN t.es_fiscal THEN
                    (SELECT cfg.fn_numero_sar(c.establecimiento, c.punto_emision, c.tipo, c.numero_siguiente)
                     FROM cfg.cai c
                     WHERE c.tipo_documento_id = t.tipo_documento_id AND c.activo
                       AND c.numero_siguiente <= c.rango_final)
                ELSE cfg.fn_numero_recibo(t.prefijo, t.numero_siguiente) END
    FROM cfg.tipo_documento t
    ORDER BY t.es_fiscal DESC, t.codigo
$$;

-- Edita el nombre; en el recibo también el prefijo y el correlativo (solo sube).
-- p_prefijo y p_numero_siguiente NULL = sin cambio.
CREATE FUNCTION cfg.fn_tipo_documento_editar(
    p_tipo_documento_id integer,
    p_nombre            varchar,
    p_prefijo           varchar,
    p_numero_siguiente  integer,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_t       cfg.tipo_documento;
    v_antes   jsonb;
    v_prefijo varchar := upper(nullif(btrim(p_prefijo), ''));
BEGIN
    SELECT * INTO v_t FROM cfg.tipo_documento WHERE tipo_documento_id = p_tipo_documento_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51110', 'El tipo de documento no existe.', 'NO_ENCONTRADO');
    END IF;
    IF nullif(btrim(p_nombre), '') IS NULL THEN
        PERFORM cfg.fn_error('51111', 'El nombre del tipo de documento es obligatorio.');
    END IF;
    IF v_t.es_fiscal AND (v_prefijo IS NOT NULL OR p_numero_siguiente IS NOT NULL) THEN
        PERFORM cfg.fn_error('51112', 'La factura SAR toma su numeración del CAI (Parámetros SAR).');
    END IF;
    IF v_prefijo IS NOT NULL AND v_prefijo !~ '^[A-Z0-9-]{1,10}$' THEN
        PERFORM cfg.fn_error('51113', 'El prefijo admite de 1 a 10 letras, números o guiones.');
    END IF;
    IF p_numero_siguiente IS NOT NULL AND p_numero_siguiente < v_t.numero_siguiente THEN
        PERFORM cfg.fn_error('51114', 'El correlativo del recibo solo puede subir: el siguiente número es '
            || cfg.fn_numero_recibo(v_t.prefijo, v_t.numero_siguiente) || '.');
    END IF;
    IF p_numero_siguiente IS NOT NULL AND p_numero_siguiente > 999999 THEN
        PERFORM cfg.fn_error('51114', 'El correlativo del recibo no puede pasar de 999999.');
    END IF;

    v_antes := cfg.fn_tipo_documento_json(p_tipo_documento_id);

    UPDATE cfg.tipo_documento
       SET nombre                  = btrim(p_nombre),
           prefijo                 = coalesce(v_prefijo, prefijo),
           numero_siguiente        = coalesce(p_numero_siguiente, numero_siguiente),
           fecha_modificacion      = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE tipo_documento_id = p_tipo_documento_id;

    IF v_prefijo IS NOT NULL AND v_prefijo <> v_t.prefijo THEN
        INSERT INTO cfg.tipo_documento_cambio (tipo_documento_id, campo, valor_anterior, valor_nuevo, usuario_id)
        VALUES (p_tipo_documento_id, 'PREFIJO', v_t.prefijo, v_prefijo, p_usuario_accion_id);
    END IF;
    IF p_numero_siguiente IS NOT NULL AND p_numero_siguiente <> v_t.numero_siguiente THEN
        INSERT INTO cfg.tipo_documento_cambio (tipo_documento_id, campo, valor_anterior, valor_nuevo, usuario_id)
        VALUES (p_tipo_documento_id, 'NUMERO_SIGUIENTE', v_t.numero_siguiente::text, p_numero_siguiente::text, p_usuario_accion_id);
    END IF;

    IF v_antes <> cfg.fn_tipo_documento_json(p_tipo_documento_id) THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CFG-03', 'EDITAR', 'cfg.tipo_documento', p_tipo_documento_id,
            jsonb_build_object('antes', v_antes, 'despues', cfg.fn_tipo_documento_json(p_tipo_documento_id)), p_direccion_ip);
    END IF;
END
$$;

-- ---------------------------------------------------------------------------
-- CAI: consulta (CFG-02 · VER)
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_cai_json(p_cai_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('cai', c.cai, 'establecimiento', c.establecimiento, 'puntoEmision', c.punto_emision,
        'tipo', c.tipo, 'rangoInicial', c.rango_inicial, 'rangoFinal', c.rango_final,
        'numeroSiguiente', c.numero_siguiente, 'fechaLimite', c.fecha_limite, 'activo', c.activo)
    FROM cfg.cai c
    WHERE c.cai_id = p_cai_id
$$;

CREATE FUNCTION cfg.fn_cai_listar(p_limite integer)
RETURNS TABLE (
    cai_id            integer,
    cai               char(37),
    establecimiento   char(3),
    punto_emision     char(3),
    tipo              char(2),
    rango_inicial     integer,
    rango_final       integer,
    numero_siguiente  integer,
    fecha_limite      date,
    activo            boolean,
    facturas_emitidas integer,
    fecha_creacion    timestamp(0),
    numero_desde      varchar,
    numero_hasta      varchar,
    total_filas       bigint
)
LANGUAGE sql
STABLE
AS $$
    SELECT c.cai_id, c.cai, c.establecimiento, c.punto_emision, c.tipo, c.rango_inicial, c.rango_final,
           c.numero_siguiente, c.fecha_limite, c.activo, c.facturas_emitidas, c.fecha_creacion,
           cfg.fn_numero_sar(c.establecimiento, c.punto_emision, c.tipo, c.rango_inicial),
           cfg.fn_numero_sar(c.establecimiento, c.punto_emision, c.tipo, c.rango_final),
           count(*) OVER ()
    FROM cfg.cai c
    ORDER BY c.activo DESC, c.cai_id DESC
    LIMIT p_limite
$$;

-- Validaciones comunes de registrar y corregir. Devuelve el CAI normalizado (mayúsculas).
CREATE FUNCTION cfg.fn_cai_validar(
    p_cai_id           integer,
    p_cai              varchar,
    p_establecimiento  varchar,
    p_punto_emision    varchar,
    p_tipo             varchar,
    p_rango_inicial    integer,
    p_rango_final      integer,
    p_numero_siguiente integer,
    p_fecha_limite     date
)
RETURNS varchar
LANGUAGE plpgsql
AS $$
DECLARE
    v_cai   varchar := upper(btrim(p_cai));
    v_cruce cfg.cai;
BEGIN
    IF v_cai IS NULL OR v_cai !~ '^[0-9A-F]{6}(-[0-9A-F]{6}){4}-[0-9A-F]{2}$' THEN
        PERFORM cfg.fn_error('51105', 'El CAI debe tener el formato XXXXXX-XXXXXX-XXXXXX-XXXXXX-XXXXXX-XX (hexadecimal).');
    END IF;
    IF coalesce(p_establecimiento, '') !~ '^[0-9]{3}$' OR coalesce(p_punto_emision, '') !~ '^[0-9]{3}$'
       OR coalesce(p_tipo, '') !~ '^[0-9]{2}$' THEN
        PERFORM cfg.fn_error('51106', 'El establecimiento y el punto de emisión llevan 3 dígitos, y el tipo 2.');
    END IF;
    IF p_rango_inicial IS NULL OR p_rango_final IS NULL OR p_rango_inicial < 1 OR p_rango_final > 99999999
       OR p_rango_final < p_rango_inicial THEN
        PERFORM cfg.fn_error('51107', 'El rango debe ir de 1 a 99999999 y el final no puede ser menor que el inicial.');
    END IF;
    IF p_numero_siguiente IS NULL OR p_numero_siguiente NOT BETWEEN p_rango_inicial AND p_rango_final THEN
        PERFORM cfg.fn_error('51108', 'El número siguiente debe estar dentro del rango.');
    END IF;
    IF p_fecha_limite IS NULL OR p_fecha_limite < cfg.fn_ahora()::date THEN
        PERFORM cfg.fn_error('51109', 'La fecha límite de emisión debe ser hoy o una fecha posterior.');
    END IF;

    SELECT * INTO v_cruce
    FROM cfg.cai c
    WHERE c.cai_id IS DISTINCT FROM p_cai_id
      AND c.establecimiento = p_establecimiento AND c.punto_emision = p_punto_emision AND c.tipo = p_tipo
      AND c.rango_inicial <= p_rango_final AND p_rango_inicial <= c.rango_final
    ORDER BY c.cai_id
    LIMIT 1;
    IF FOUND THEN
        PERFORM cfg.fn_error('51115', 'El rango se cruza con el del CAI ' || v_cruce.cai || ' ('
            || cfg.fn_numero_sar(v_cruce.establecimiento, v_cruce.punto_emision, v_cruce.tipo, v_cruce.rango_inicial)
            || ' a '
            || cfg.fn_numero_sar(v_cruce.establecimiento, v_cruce.punto_emision, v_cruce.tipo, v_cruce.rango_final) || ').');
    END IF;

    IF EXISTS (SELECT 1 FROM cfg.cai c WHERE c.cai = v_cai AND c.cai_id IS DISTINCT FROM p_cai_id) THEN
        PERFORM cfg.fn_error('51116', 'Ese CAI ya está registrado.');
    END IF;

    RETURN v_cai;
END
$$;

-- ---------------------------------------------------------------------------
-- Registrar un CAI (CFG-02 · CREAR): queda activo y el anterior inactivo.
-- El número siguiente arranca en el inicial del rango.
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_cai_crear(
    p_cai               varchar,
    p_establecimiento   varchar,
    p_punto_emision     varchar,
    p_tipo              varchar,
    p_rango_inicial     integer,
    p_rango_final       integer,
    p_fecha_limite      date,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_tipo_documento_id integer;
    v_anterior          integer;
    v_cai               varchar;
    v_id                integer;
BEGIN
    -- Orden de bloqueos: tipo de documento → CAI
    SELECT tipo_documento_id INTO v_tipo_documento_id
    FROM cfg.tipo_documento WHERE codigo = 'FACTURA' FOR UPDATE;
    PERFORM 1 FROM cfg.cai WHERE tipo_documento_id = v_tipo_documento_id FOR UPDATE;

    v_cai := cfg.fn_cai_validar(NULL, p_cai, p_establecimiento, p_punto_emision, p_tipo,
                                p_rango_inicial, p_rango_final, p_rango_inicial, p_fecha_limite);

    UPDATE cfg.cai
       SET activo = false, fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE tipo_documento_id = v_tipo_documento_id AND activo
    RETURNING cai_id INTO v_anterior;

    INSERT INTO cfg.cai (tipo_documento_id, cai, establecimiento, punto_emision, tipo, rango_inicial, rango_final,
                         numero_siguiente, fecha_limite, usuario_creacion_id)
    VALUES (v_tipo_documento_id, v_cai, p_establecimiento, p_punto_emision, p_tipo, p_rango_inicial, p_rango_final,
            p_rango_inicial, p_fecha_limite, p_usuario_accion_id)
    RETURNING cai_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CFG-02', 'CREAR', 'cfg.cai', v_id,
        jsonb_build_object('despues', cfg.fn_cai_json(v_id), 'caiAnteriorInactivado', v_anterior), p_direccion_ip);

    RETURN v_id;
END
$$;

-- ---------------------------------------------------------------------------
-- Corregir un CAI (CFG-02 · EDITAR): solo el activo y sin facturas emitidas.
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_cai_corregir(
    p_cai_id            integer,
    p_cai               varchar,
    p_establecimiento   varchar,
    p_punto_emision     varchar,
    p_tipo              varchar,
    p_rango_inicial     integer,
    p_rango_final       integer,
    p_numero_siguiente  integer,
    p_fecha_limite      date,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_c     cfg.cai;
    v_antes jsonb;
    v_cai   varchar;
BEGIN
    -- Orden de bloqueos: tipo de documento → CAI
    PERFORM 1 FROM cfg.tipo_documento
    WHERE tipo_documento_id = (SELECT tipo_documento_id FROM cfg.cai WHERE cai_id = p_cai_id) FOR UPDATE;
    SELECT * INTO v_c FROM cfg.cai WHERE cai_id = p_cai_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51117', 'El CAI no existe.', 'NO_ENCONTRADO');
    END IF;
    IF NOT v_c.activo THEN
        PERFORM cfg.fn_error('51118', 'Solo se corrige el CAI activo. Los anteriores se conservan para reimprimir.');
    END IF;
    IF v_c.facturas_emitidas > 0 THEN
        PERFORM cfg.fn_error('51119', 'El CAI ya tiene facturas emitidas y no se puede corregir. Registre un CAI nuevo.');
    END IF;

    v_cai := cfg.fn_cai_validar(p_cai_id, p_cai, p_establecimiento, p_punto_emision, p_tipo,
                                p_rango_inicial, p_rango_final, p_numero_siguiente, p_fecha_limite);
    v_antes := cfg.fn_cai_json(p_cai_id);

    UPDATE cfg.cai
       SET cai = v_cai, establecimiento = p_establecimiento, punto_emision = p_punto_emision, tipo = p_tipo,
           rango_inicial = p_rango_inicial, rango_final = p_rango_final, numero_siguiente = p_numero_siguiente,
           fecha_limite = p_fecha_limite, fecha_modificacion = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE cai_id = p_cai_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CFG-02', 'EDITAR', 'cfg.cai', p_cai_id,
        jsonb_build_object('antes', v_antes, 'despues', cfg.fn_cai_json(p_cai_id)), p_direccion_ip);
END
$$;
