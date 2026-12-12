-- Fase 9C: cierre de mes (CFG-05). Especificación §4.2 (cierre simple) y §5 (fila "Cerrar mes").
--
-- Decisiones del usuario (2026-12-12):
--   - El primer mes que se puede cerrar es el más antiguo con operaciones (documentos, cajas, salidas de caja,
--     movimientos de inventario, ajustes, compras, egresos o consumos); si no hay ninguna, el mes anterior al actual.
--     Después, siempre el siguiente al último cerrado (en orden, sin saltar meses), y solo un mes ya terminado.
--   - Los meses anteriores al primer cierre quedan cerrados: cfg.fn_periodo_verificar_abierto los rechaza (51123).
--     Así los meses cerrados siempre son seguidos y "mes cerrado" = "hasta el último mes cerrado".
--   - Solo se reabre el último mes cerrado, con motivo (CFG-05 · ANULAR). Al volver a cerrar: versión nueva y foto
--     nueva; las anteriores se conservan en cfg.cierre_mes_historial (inmutable).
--   - La foto es rep.fn_utilidad_mes_json (REP-03 consolidado y por sucursal); nunca se recalcula.
--   - La vista previa ADVIERTE, sin bloquear: cajas abiertas (abiertas hasta el fin del mes) y existencias negativas.
--   - REP-03 sigue en vivo (con un aviso en la pantalla).
--   - Limpieza de las pruebas de concurrencia (autorizada, como V047): DELETE solo con
--     cfg.limpiando_pruebas_concurrencia = 'si' en la propia transacción y solo de meses del año 2000.
--     La Fase 10 la revisa antes de producción.
--
-- Bloqueos: cerrar y reabrir toman primero pg_advisory_xact_lock(hashtext('cfg.cierre_mes_accion'), 0) (solo ellos lo
-- toman: se hacen uno tras otro) y luego el bloqueo EXCLUSIVO del mes (nivel 1), que espera a las operaciones en curso
-- de ese mes (toman el compartido en cfg.fn_periodo_verificar_abierto); las que esperaban ven el mes cerrado.
--
-- Errores 51141–51147.

-- ---------- Historial (inmutable) ----------

CREATE TABLE cfg.cierre_mes_historial (
    cierre_mes_historial_id  integer       GENERATED ALWAYS AS IDENTITY,
    cierre_mes_id            integer       NOT NULL,
    anio                     smallint      NOT NULL,
    mes                      smallint      NOT NULL,
    accion                   varchar(10)   NOT NULL,
    version                  integer       NOT NULL,
    fecha                    timestamp(0)  NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_id               integer       NOT NULL,
    motivo                   varchar(500),
    foto                     jsonb,
    CONSTRAINT pk_cierre_mes_historial PRIMARY KEY (cierre_mes_historial_id),
    CONSTRAINT fk_cierre_mes_historial_cierre_mes_id FOREIGN KEY (cierre_mes_id) REFERENCES cfg.cierre_mes (cierre_mes_id),
    CONSTRAINT fk_cierre_mes_historial_usuario_id FOREIGN KEY (usuario_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_cierre_mes_historial_accion CHECK (accion IN ('CIERRE', 'REAPERTURA')),
    CONSTRAINT ck_cierre_mes_historial_datos CHECK (
        (accion = 'CIERRE' AND foto IS NOT NULL AND motivo IS NULL)
        OR (accion = 'REAPERTURA' AND foto IS NULL AND motivo IS NOT NULL AND btrim(motivo) <> '')),
    CONSTRAINT ck_cierre_mes_historial_version CHECK (version >= 1)
);

CREATE INDEX ix_cierre_mes_historial_mes ON cfg.cierre_mes_historial (anio DESC, mes DESC, cierre_mes_historial_id DESC);

COMMENT ON TABLE cfg.cierre_mes_historial IS
    'CFG-05: una fila por cierre (con la foto de REP-03) o reapertura (con el motivo). No se modifica ni se borra (51145).';

-- ---------- Protección ----------

-- cfg.cierre_mes: el mes y el año no cambian; no se borra. cfg.cierre_mes_historial: nada cambia ni se borra.
-- Única excepción: la limpieza de las pruebas de concurrencia (año 2000, variable de la transacción).
CREATE FUNCTION cfg.fn_cierre_mes_proteger()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF TG_OP = 'DELETE' AND current_setting('cfg.limpiando_pruebas_concurrencia', true) = 'si' AND OLD.anio = 2000 THEN
        RETURN OLD;
    END IF;
    IF TG_OP = 'UPDATE' AND TG_TABLE_NAME = 'cierre_mes'
       AND NEW.cierre_mes_id = OLD.cierre_mes_id AND NEW.anio = OLD.anio AND NEW.mes = OLD.mes THEN
        RETURN NEW;
    END IF;
    PERFORM cfg.fn_error('51145', 'Los cierres de mes y su historial no se modifican ni se borran: los meses se cierran '
        || 'y se reabren desde Cierre de mes.');
    RETURN NULL;
END
$$;

CREATE TRIGGER tg_cierre_mes_proteger BEFORE UPDATE OR DELETE ON cfg.cierre_mes
    FOR EACH ROW EXECUTE FUNCTION cfg.fn_cierre_mes_proteger();
CREATE TRIGGER tg_cierre_mes_proteger_truncate BEFORE TRUNCATE ON cfg.cierre_mes
    FOR EACH STATEMENT EXECUTE FUNCTION cfg.fn_cierre_mes_proteger();
CREATE TRIGGER tg_cierre_mes_historial_proteger BEFORE UPDATE OR DELETE ON cfg.cierre_mes_historial
    FOR EACH ROW EXECUTE FUNCTION cfg.fn_cierre_mes_proteger();
CREATE TRIGGER tg_cierre_mes_historial_proteger_truncate BEFORE TRUNCATE ON cfg.cierre_mes_historial
    FOR EACH STATEMENT EXECUTE FUNCTION cfg.fn_cierre_mes_proteger();

-- ---------- Meses ----------

-- Primer día del mes de una clave aaaamm.
CREATE FUNCTION cfg.fn_mes_de_clave(p_clave integer)
RETURNS date
LANGUAGE sql
IMMUTABLE
AS $$
    SELECT make_date(p_clave / 100, p_clave % 100, 1)
$$;

-- Primer mes que se puede cerrar cuando aún no hay cierres: el más antiguo con operaciones; si no hay, el anterior.
CREATE FUNCTION cfg.fn_mes_primera_operacion()
RETURNS date
LANGUAGE sql
STABLE
AS $$
    SELECT coalesce(
        date_trunc('month', least(
            (SELECT min(fecha) FROM fac.documento),
            (SELECT min(fecha_apertura) FROM fac.caja_sesion),
            (SELECT min(fecha) FROM fac.caja_salida),
            (SELECT min(fecha) FROM inv.movimiento),
            (SELECT min(fecha) FROM inv.ajuste),
            (SELECT min(fecha)::timestamp FROM inv.compra),
            (SELECT min(fecha)::timestamp FROM egr.egreso),
            (SELECT min(fecha)::timestamp FROM egr.consumo)))::date,
        (date_trunc('month', cfg.fn_ahora()) - interval '1 month')::date)
$$;

-- Siguiente mes por cerrar: el primero desde el inicio (el mes más antiguo con fila en cfg.cierre_mes o, sin filas,
-- fn_mes_primera_operacion) que no está CERRADO. Puede ser el mes en curso o uno futuro: cerrar exige que ya terminó.
CREATE FUNCTION cfg.fn_mes_siguiente_cierre()
RETURNS date
LANGUAGE sql
STABLE
AS $$
    WITH inicio AS (
        SELECT coalesce((SELECT cfg.fn_mes_de_clave(min(anio * 100 + mes)) FROM cfg.cierre_mes),
                        cfg.fn_mes_primera_operacion()) AS mes)
    SELECT min(m)::date
    FROM inicio, generate_series(inicio.mes, greatest(inicio.mes, date_trunc('month', cfg.fn_ahora())::date)
                                               + interval '1 month', interval '1 month') AS m
    WHERE NOT EXISTS (SELECT 1 FROM cfg.cierre_mes c
                      WHERE c.anio = extract(year FROM m) AND c.mes = extract(month FROM m) AND c.estado = 'CERRADO')
$$;

-- Último mes cerrado (primer día) o NULL: el anterior al siguiente por cerrar, si ya hay algún cierre.
CREATE FUNCTION cfg.fn_mes_ultimo_cerrado()
RETURNS date
LANGUAGE sql
STABLE
AS $$
    SELECT CASE WHEN EXISTS (SELECT 1 FROM cfg.cierre_mes)
                THEN (cfg.fn_mes_siguiente_cierre() - interval '1 month')::date END
$$;

-- ---------- Período abierto (reemplazada): también los meses anteriores al primer cierre están cerrados ----------

CREATE OR REPLACE FUNCTION cfg.fn_periodo_verificar_abierto(p_fecha date)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_clave  integer;
    v_inicio integer;
BEGIN
    IF p_fecha IS NULL THEN
        RAISE EXCEPTION 'cfg.fn_periodo_verificar_abierto: fecha nula.';
    END IF;

    v_clave := cfg.fn_periodo_clave(p_fecha);
    PERFORM pg_advisory_xact_lock_shared(hashtext('cfg.cierre_mes'), v_clave);

    SELECT min(anio * 100 + mes) INTO v_inicio FROM cfg.cierre_mes;
    IF v_clave < v_inicio OR EXISTS (
        SELECT 1 FROM cfg.cierre_mes
        WHERE anio = extract(year FROM p_fecha) AND mes = extract(month FROM p_fecha) AND estado = 'CERRADO'
    ) THEN
        PERFORM cfg.fn_error('51123', 'El mes ' || to_char(p_fecha, 'MM/YYYY')
            || ' está cerrado: no se registran, editan ni anulan operaciones con fecha en ese mes.');
    END IF;
END
$$;

COMMENT ON FUNCTION cfg.fn_periodo_verificar_abierto(date) IS
    'Primer bloqueo de toda operación fechada (fac, caja, inv, egr). 51123 si el mes está cerrado o es anterior al '
    'primer cierre (V048).';

-- ---------- Avisos de la vista previa (no bloquean) ----------

CREATE FUNCTION cfg.fn_cierre_avisos(p_mes date)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
        'cajasAbiertas', coalesce((
            SELECT jsonb_agg(jsonb_build_object('cajaSesionId', c.caja_sesion_id, 'usuario', u.nombre_completo,
                                                'sucursal', s.nombre, 'fechaApertura', c.fecha_apertura)
                             ORDER BY c.fecha_apertura, c.caja_sesion_id)
            FROM fac.caja_sesion c
            JOIN seg.usuario u ON u.usuario_id = c.usuario_id
            JOIN cfg.sucursal s ON s.sucursal_id = c.sucursal_id
            WHERE c.estado = 'ABIERTA' AND c.fecha_apertura < (p_mes + interval '1 month')), '[]'::jsonb),
        'existenciasNegativas', coalesce((
            SELECT jsonb_agg(jsonb_build_object('articuloId', a.articulo_id, 'codigo', a.codigo, 'articulo', a.nombre,
                                                'sucursal', s.nombre, 'cantidad', e.cantidad)
                             ORDER BY a.nombre, s.nombre)
            FROM inv.existencia e
            JOIN cat.articulo a ON a.articulo_id = e.articulo_id
            JOIN cfg.sucursal s ON s.sucursal_id = e.sucursal_id
            WHERE e.cantidad < 0), '[]'::jsonb))
$$;

-- ---------- Estado de CFG-05 ----------

-- {hoy, ultimoCerrado, siguiente {anio, mes}, puedeCerrar, motivoNoCierra, reabrible {anio, mes, version} | null,
--  vistaPrevia (REP-03 en vivo del siguiente, si se puede cerrar), avisos}
CREATE FUNCTION cfg.fn_cierre_estado()
RETURNS jsonb
LANGUAGE plpgsql
STABLE
AS $$
DECLARE
    v_hoy       date := cfg.fn_ahora()::date;
    v_siguiente date := cfg.fn_mes_siguiente_cierre();
    v_ultimo    date := cfg.fn_mes_ultimo_cerrado();
    v_puede     boolean;
    v_reabrible jsonb;
BEGIN
    v_puede := v_siguiente < date_trunc('month', v_hoy)::date;
    SELECT jsonb_build_object('anio', c.anio, 'mes', c.mes, 'version', c.version) INTO v_reabrible
    FROM cfg.cierre_mes c
    WHERE c.estado = 'CERRADO' AND v_ultimo IS NOT NULL
      AND c.anio = extract(year FROM v_ultimo) AND c.mes = extract(month FROM v_ultimo);

    RETURN jsonb_build_object(
        'hoy', v_hoy,
        'ultimoCerrado', to_char(v_ultimo, 'YYYY-MM'),
        'siguiente', jsonb_build_object('anio', extract(year FROM v_siguiente)::integer,
                                        'mes', extract(month FROM v_siguiente)::integer),
        'puedeCerrar', v_puede,
        'motivoNoCierra', CASE WHEN NOT v_puede THEN
            'El mes ' || to_char(v_siguiente, 'MM/YYYY') || ' todavía no termina: se podrá cerrar desde el '
            || to_char(v_siguiente + interval '1 month', 'DD/MM/YYYY') || '.' END,
        'reabrible', v_reabrible,
        'vistaPrevia', CASE WHEN v_puede THEN rep.fn_utilidad_mes_json(extract(year FROM v_siguiente)::integer,
                                                                        extract(month FROM v_siguiente)::integer) END,
        'avisos', CASE WHEN v_puede THEN cfg.fn_cierre_avisos(v_siguiente) END);
END
$$;

-- ---------- Validación del mes ----------

CREATE FUNCTION cfg.fn_cierre_mes_validar(p_anio integer, p_mes integer)
RETURNS date
LANGUAGE plpgsql
STABLE
AS $$
BEGIN
    IF p_anio IS NULL OR p_mes IS NULL OR p_mes NOT BETWEEN 1 AND 12 OR p_anio NOT BETWEEN 2000 AND 2100 THEN
        PERFORM cfg.fn_error('51147', 'Indique un mes válido (mes de 1 a 12 y año de 2000 a 2100).');
    END IF;
    RETURN make_date(p_anio, p_mes, 1);
END
$$;

-- ---------- Cerrar ----------

-- CFG-05 · EDITAR. Solo el siguiente por cerrar (51141) y si ya terminó (51142). Espera a las operaciones en curso
-- del mes; guarda la foto de REP-03 y una versión nueva (si se había reabierto). Devuelve el id del historial.
CREATE FUNCTION cfg.fn_mes_cerrar(p_anio integer, p_mes integer, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_mes       date := cfg.fn_cierre_mes_validar(p_anio, p_mes);
    v_siguiente date;
    v_c         cfg.cierre_mes;
    v_foto      jsonb;
    v_avisos    jsonb;
    v_hist      integer;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('cfg.cierre_mes_accion'), 0);

    v_siguiente := cfg.fn_mes_siguiente_cierre();
    IF v_mes <> v_siguiente THEN
        PERFORM cfg.fn_error('51141', 'Los meses se cierran en orden: el siguiente por cerrar es '
            || to_char(v_siguiente, 'MM/YYYY') || '.');
    END IF;
    IF v_mes >= date_trunc('month', cfg.fn_ahora())::date THEN
        PERFORM cfg.fn_error('51142', 'El mes ' || to_char(v_mes, 'MM/YYYY') || ' todavía no termina: se podrá cerrar desde el '
            || to_char(v_mes + interval '1 month', 'DD/MM/YYYY') || '.');
    END IF;

    -- Nivel 1, exclusivo: espera a las operaciones en curso con fecha en el mes
    PERFORM pg_advisory_xact_lock(hashtext('cfg.cierre_mes'), cfg.fn_periodo_clave(v_mes));

    v_foto := rep.fn_utilidad_mes_json(p_anio, p_mes);
    v_avisos := cfg.fn_cierre_avisos(v_mes);

    SELECT * INTO v_c FROM cfg.cierre_mes WHERE anio = p_anio AND mes = p_mes FOR UPDATE;
    IF NOT FOUND THEN
        INSERT INTO cfg.cierre_mes (anio, mes, estado, version, fecha_cierre, usuario_cierre_id)
        VALUES (p_anio, p_mes, 'CERRADO', 1, cfg.fn_ahora(), p_usuario_accion_id)
        RETURNING * INTO v_c;
    ELSE
        UPDATE cfg.cierre_mes
        SET estado = 'CERRADO', version = v_c.version + 1, fecha_cierre = cfg.fn_ahora(), usuario_cierre_id = p_usuario_accion_id
        WHERE cierre_mes_id = v_c.cierre_mes_id
        RETURNING * INTO v_c;
    END IF;

    INSERT INTO cfg.cierre_mes_historial (cierre_mes_id, anio, mes, accion, version, usuario_id, foto)
    VALUES (v_c.cierre_mes_id, p_anio, p_mes, 'CIERRE', v_c.version, p_usuario_accion_id, v_foto)
    RETURNING cierre_mes_historial_id INTO v_hist;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CFG-05', 'EDITAR', 'cfg.cierre_mes', v_c.cierre_mes_id,
        jsonb_build_object('mes', to_char(v_mes, 'YYYY-MM'), 'version', v_c.version, 'historialId', v_hist,
                           'cajasAbiertas', jsonb_array_length(v_avisos -> 'cajasAbiertas'),
                           'existenciasNegativas', jsonb_array_length(v_avisos -> 'existenciasNegativas')),
        p_direccion_ip);
    RETURN v_hist;
END
$$;

-- ---------- Reabrir ----------

-- CFG-05 · ANULAR. Solo el último mes cerrado (51144), con motivo (51143). Devuelve el id del historial.
CREATE FUNCTION cfg.fn_mes_reabrir(p_anio integer, p_mes integer, p_motivo varchar, p_usuario_accion_id integer,
                                   p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_mes    date := cfg.fn_cierre_mes_validar(p_anio, p_mes);
    v_motivo varchar := nullif(btrim(p_motivo), '');
    v_ultimo date;
    v_c      cfg.cierre_mes;
    v_hist   integer;
BEGIN
    IF v_motivo IS NULL OR length(v_motivo) > 500 THEN
        PERFORM cfg.fn_error('51143', 'El motivo de la reapertura es obligatorio (hasta 500 caracteres).');
    END IF;

    PERFORM pg_advisory_xact_lock(hashtext('cfg.cierre_mes_accion'), 0);

    v_ultimo := cfg.fn_mes_ultimo_cerrado();
    SELECT * INTO v_c FROM cfg.cierre_mes WHERE anio = p_anio AND mes = p_mes AND estado = 'CERRADO';
    IF v_ultimo IS NULL OR v_mes <> v_ultimo OR v_c.cierre_mes_id IS NULL THEN
        PERFORM cfg.fn_error('51144', CASE
            WHEN v_ultimo IS NULL OR NOT EXISTS (SELECT 1 FROM cfg.cierre_mes WHERE estado = 'CERRADO')
                THEN 'No hay un mes cerrado que se pueda reabrir.'
            ELSE 'Solo se reabre el último mes cerrado: ' || to_char(v_ultimo, 'MM/YYYY') || '.' END);
    END IF;

    PERFORM pg_advisory_xact_lock(hashtext('cfg.cierre_mes'), cfg.fn_periodo_clave(v_mes));

    UPDATE cfg.cierre_mes
    SET estado = 'REABIERTO', fecha_reapertura = cfg.fn_ahora(), usuario_reapertura_id = p_usuario_accion_id,
        motivo_reapertura = v_motivo
    WHERE cierre_mes_id = v_c.cierre_mes_id;

    INSERT INTO cfg.cierre_mes_historial (cierre_mes_id, anio, mes, accion, version, usuario_id, motivo)
    VALUES (v_c.cierre_mes_id, p_anio, p_mes, 'REAPERTURA', v_c.version, p_usuario_accion_id, v_motivo)
    RETURNING cierre_mes_historial_id INTO v_hist;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CFG-05', 'ANULAR', 'cfg.cierre_mes', v_c.cierre_mes_id,
        jsonb_build_object('mes', to_char(v_mes, 'YYYY-MM'), 'version', v_c.version, 'historialId', v_hist,
                           'motivo', v_motivo),
        p_direccion_ip);
    RETURN v_hist;
END
$$;

-- ---------- Historial y foto ----------

CREATE FUNCTION cfg.fn_cierre_historial_listar(p_limite integer)
RETURNS TABLE (cierre_mes_historial_id integer, anio smallint, mes smallint, accion varchar, version integer,
               fecha timestamp, usuario varchar, motivo varchar, total_filas bigint)
LANGUAGE sql
STABLE
AS $$
    SELECT h.cierre_mes_historial_id, h.anio, h.mes, h.accion, h.version, h.fecha, u.nombre_completo, h.motivo,
           count(*) OVER ()
    FROM cfg.cierre_mes_historial h
    JOIN seg.usuario u ON u.usuario_id = h.usuario_id
    ORDER BY h.anio DESC, h.mes DESC, h.cierre_mes_historial_id DESC
    LIMIT p_limite
$$;

-- La foto guardada de un cierre (nunca se recalcula). 51146 si no es un cierre.
CREATE FUNCTION cfg.fn_cierre_foto(p_historial_id integer)
RETURNS jsonb
LANGUAGE plpgsql
STABLE
AS $$
DECLARE
    v_r jsonb;
BEGIN
    SELECT jsonb_build_object('cierreMesHistorialId', h.cierre_mes_historial_id, 'anio', h.anio, 'mes', h.mes,
                              'version', h.version, 'fecha', h.fecha, 'usuario', u.nombre_completo, 'foto', h.foto)
    INTO v_r
    FROM cfg.cierre_mes_historial h
    JOIN seg.usuario u ON u.usuario_id = h.usuario_id
    WHERE h.cierre_mes_historial_id = p_historial_id AND h.accion = 'CIERRE';
    IF v_r IS NULL THEN
        PERFORM cfg.fn_error('51146', 'El cierre no existe.', 'NO_ENCONTRADO');
    END IF;
    RETURN v_r;
END
$$;

UPDATE seg.pantalla SET habilitada = true WHERE codigo = 'CFG-05';
