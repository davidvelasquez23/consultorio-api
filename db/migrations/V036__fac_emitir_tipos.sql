-- V036: Fase 6A. Corrige fac.fn_documento_emitir (V035): el registro de la línea recibía columnas de tipos
-- distintos en servicios (varchar) y artículos (text), y PL/pgSQL rechaza el cambio de tipo entre iteraciones
-- (42804). Ahora las dos consultas devuelven los mismos tipos explícitos. Las reglas no cambian.

-- ---------- FAC-01 · Emitir ----------
-- p_tipo: FACTURA | RECIBO.
-- p_lineas: [{"servicio_id": 1, "cantidad": 1, "descuento": 0}, {"articulo_id": 3, "cantidad": 2, "no_cobrado": true}]
-- p_pagos:  [{"forma_pago_id": 1, "monto": 250.00}]
-- p_confirmar_sin_stock: true cuando el usuario ya confirmó la falta de existencia (respuesta 409 anterior).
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
