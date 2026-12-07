-- V029: Fase 4C. CAI por sucursal (la columna cfg.cai.sucursal_id se agregó en V028).
--   - Un CAI activo por (sucursal, tipo de documento); antes era uno por tipo.
--   - El establecimiento del CAI es el de su sucursal (51124).
--   - Crear, corregir y listar trabajan en la sucursal de la sesión (parámetro p_sucursal_id); el próximo
--     número de la factura (CFG-03) también es el de esa sucursal. El recibo sigue con una sola serie.
--   - Orden de bloqueos: sucursal (FOR SHARE) → tipo de documento → CAI.
--   - Las versiones sin sucursal (fn_cai_crear, fn_cai_corregir, fn_cai_listar, fn_tipo_documento_listar)
--     quedan obsoletas: se quitan en la limpieza de la Fase 10, con autorización.
--
-- Código nuevo: 51124 el establecimiento del CAI no es el de la sucursal.

DROP INDEX cfg.uq_cai_activo /* autorizado */;
CREATE UNIQUE INDEX uq_cai_activo_sucursal ON cfg.cai (sucursal_id, tipo_documento_id) WHERE activo;

CREATE FUNCTION cfg.fn_cai_establecimiento_validar(p_sucursal_id integer, p_establecimiento varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_establecimiento char(3);
BEGIN
    SELECT s.establecimiento INTO v_establecimiento FROM cfg.sucursal s WHERE s.sucursal_id = p_sucursal_id;
    IF p_establecimiento IS DISTINCT FROM v_establecimiento THEN
        PERFORM cfg.fn_error('51124', 'El establecimiento del CAI debe ser el de la sucursal (' || v_establecimiento || ').');
    END IF;
END
$$;

CREATE FUNCTION cfg.fn_cai_crear(p_sucursal_id integer, p_cai varchar, p_establecimiento varchar, p_punto_emision varchar,
                                 p_tipo varchar, p_rango_inicial integer, p_rango_final integer, p_fecha_limite date,
                                 p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_tipo_documento_id integer;
    v_anterior          integer;
    v_cai               varchar;
    v_id                integer;
BEGIN
    -- Orden de bloqueos: sucursal → tipo de documento → CAI
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);
    SELECT tipo_documento_id INTO v_tipo_documento_id
    FROM cfg.tipo_documento WHERE codigo = 'FACTURA' FOR UPDATE;
    PERFORM 1 FROM cfg.cai WHERE tipo_documento_id = v_tipo_documento_id AND sucursal_id = p_sucursal_id
    ORDER BY cai_id FOR UPDATE;

    v_cai := cfg.fn_cai_validar(NULL, p_cai, p_establecimiento, p_punto_emision, p_tipo,
                                p_rango_inicial, p_rango_final, p_rango_inicial, p_fecha_limite);
    PERFORM cfg.fn_cai_establecimiento_validar(p_sucursal_id, p_establecimiento);

    UPDATE cfg.cai
       SET activo = false, fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE tipo_documento_id = v_tipo_documento_id AND sucursal_id = p_sucursal_id AND activo
    RETURNING cai_id INTO v_anterior;

    INSERT INTO cfg.cai (sucursal_id, tipo_documento_id, cai, establecimiento, punto_emision, tipo, rango_inicial,
                         rango_final, numero_siguiente, fecha_limite, usuario_creacion_id)
    VALUES (p_sucursal_id, v_tipo_documento_id, v_cai, p_establecimiento, p_punto_emision, p_tipo, p_rango_inicial,
            p_rango_final, p_rango_inicial, p_fecha_limite, p_usuario_accion_id)
    RETURNING cai_id INTO v_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CFG-02', 'CREAR', 'cfg.cai', v_id,
        jsonb_build_object('despues', cfg.fn_cai_json(v_id), 'caiAnteriorInactivado', v_anterior), p_direccion_ip);

    RETURN v_id;
END
$$;

-- Solo el CAI activo de la sucursal de la sesión; uno de otra sucursal no existe para ella (51117).
CREATE FUNCTION cfg.fn_cai_corregir(p_sucursal_id integer, p_cai_id integer, p_cai varchar, p_establecimiento varchar,
                                    p_punto_emision varchar, p_tipo varchar, p_rango_inicial integer,
                                    p_rango_final integer, p_numero_siguiente integer, p_fecha_limite date,
                                    p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_c     cfg.cai;
    v_antes jsonb;
    v_cai   varchar;
BEGIN
    -- Orden de bloqueos: sucursal → tipo de documento → CAI
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);
    PERFORM 1 FROM cfg.tipo_documento
    WHERE tipo_documento_id = (SELECT tipo_documento_id FROM cfg.cai WHERE cai_id = p_cai_id) FOR UPDATE;
    SELECT * INTO v_c FROM cfg.cai WHERE cai_id = p_cai_id AND sucursal_id = p_sucursal_id FOR UPDATE;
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
    PERFORM cfg.fn_cai_establecimiento_validar(p_sucursal_id, p_establecimiento);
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

CREATE FUNCTION cfg.fn_cai_listar(p_sucursal_id integer, p_limite integer)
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
    fecha_creacion    timestamp,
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
    WHERE c.sucursal_id = p_sucursal_id
    ORDER BY c.activo DESC, c.cai_id DESC
    LIMIT p_limite
$$;

-- CFG-03: el próximo número de la factura es el del CAI activo de la sucursal; el del recibo, la serie única.
CREATE FUNCTION cfg.fn_tipo_documento_listar(p_sucursal_id integer)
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
                     WHERE c.tipo_documento_id = t.tipo_documento_id AND c.sucursal_id = p_sucursal_id AND c.activo
                       AND c.numero_siguiente <= c.rango_final)
                ELSE cfg.fn_numero_recibo(t.prefijo, t.numero_siguiente) END
    FROM cfg.tipo_documento t
    ORDER BY t.es_fiscal DESC, t.codigo
$$;
