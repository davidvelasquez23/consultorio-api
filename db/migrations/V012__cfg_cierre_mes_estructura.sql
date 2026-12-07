-- V012: estructura del cierre de mes y verificación de período abierto (plan, Fase 3).
--   - cfg.cierre_mes: un registro por mes que se cerró alguna vez. La pantalla CFG-05, cerrar,
--     reabrir, el historial y la foto de REP-03 llegan en la Fase 9.
--   - cfg.fn_periodo_verificar_abierto(fecha): toda operación que inserta, edita o anula algo
--     fechado la llama dentro de su transacción, como su PRIMER bloqueo (orden global:
--     cierre de mes → sesión de caja → ...). Toma un bloqueo compartido del mes; el cierre
--     (Fase 9) tomará el exclusivo, así que una operación en curso termina antes de que el mes
--     se cierre, y ninguna empieza mientras se cierra.
--   - Aplica a fac, caja, inv y egr; no a lo clínico (D7).
-- Errores 511xx.

CREATE TABLE cfg.cierre_mes (
    cierre_mes_id       integer      GENERATED ALWAYS AS IDENTITY,
    anio                smallint     NOT NULL,
    mes                 smallint     NOT NULL,
    estado              varchar(10)  NOT NULL,
    version             integer      NOT NULL DEFAULT 1,
    fecha_cierre        timestamp(0) NOT NULL,
    usuario_cierre_id   integer,
    fecha_reapertura    timestamp(0),
    usuario_reapertura_id integer,
    motivo_reapertura   varchar(500),
    CONSTRAINT pk_cierre_mes PRIMARY KEY (cierre_mes_id),
    CONSTRAINT uq_cierre_mes_anio_mes UNIQUE (anio, mes),
    CONSTRAINT fk_cierre_mes_usuario_cierre_id FOREIGN KEY (usuario_cierre_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_cierre_mes_usuario_reapertura_id FOREIGN KEY (usuario_reapertura_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_cierre_mes_mes CHECK (mes BETWEEN 1 AND 12),
    CONSTRAINT ck_cierre_mes_anio CHECK (anio BETWEEN 2000 AND 2100),
    CONSTRAINT ck_cierre_mes_estado CHECK (estado IN ('CERRADO', 'REABIERTO')),
    CONSTRAINT ck_cierre_mes_version CHECK (version >= 1)
);

COMMENT ON TABLE cfg.cierre_mes IS
    'Estado del cierre por mes (CFG-05, Fase 9). Sin fila o REABIERTO = abierto. El historial llega en la Fase 9.';

-- Clave del bloqueo de un mes: (hashtext('cfg.cierre_mes'), aaaamm).
CREATE FUNCTION cfg.fn_periodo_clave(p_fecha date)
RETURNS integer
LANGUAGE sql
IMMUTABLE
AS $$
    SELECT (extract(year FROM p_fecha)::integer * 100 + extract(month FROM p_fecha)::integer)
$$;

-- ---------------------------------------------------------------------------
-- Verificación de período abierto (bloqueo compartido del mes, hasta el fin de la transacción)
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_periodo_verificar_abierto(p_fecha date)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    IF p_fecha IS NULL THEN
        RAISE EXCEPTION 'cfg.fn_periodo_verificar_abierto: fecha nula.';
    END IF;

    PERFORM pg_advisory_xact_lock_shared(hashtext('cfg.cierre_mes'), cfg.fn_periodo_clave(p_fecha));

    IF EXISTS (
        SELECT 1 FROM cfg.cierre_mes
        WHERE anio = extract(year FROM p_fecha) AND mes = extract(month FROM p_fecha) AND estado = 'CERRADO'
    ) THEN
        PERFORM cfg.fn_error('51123', 'El mes ' || to_char(p_fecha, 'MM/YYYY')
            || ' está cerrado: no se registran, editan ni anulan operaciones con fecha en ese mes.');
    END IF;
END
$$;

COMMENT ON FUNCTION cfg.fn_periodo_verificar_abierto(date) IS
    'Primer bloqueo de toda operación fechada (fac, caja, inv, egr). 51123 si el mes está cerrado.';
