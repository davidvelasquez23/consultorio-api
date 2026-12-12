-- Fase 9D: desactivar y reactivar pacientes (PAC-01 · EDITAR), con motivo obligatorio y bitácora.
-- Decisiones del usuario (2026-12-12):
--   - Un paciente inactivo no aparece en las búsquedas para crear citas, facturas ni consumos; su expediente y su
--     historial se siguen consultando e imprimiendo, y sus datos se pueden corregir.
--   - La base rechaza crear una cita, una atención, un documento o un consumo de un paciente inactivo (51324).
--   - Motivo obligatorio al desactivar y al reactivar (51322).
--   - No se desactiva un paciente con citas PROGRAMADA con inicio posterior a ahora (hora de Honduras) (51323).
-- Bloqueos: cambiar el estado toma el paciente FOR UPDATE. Las operaciones que lo usan ya lo toman FOR KEY SHARE (la
-- llave foránea al insertar y la emisión, el consumo); el trigger de verificación usa ese mismo nivel, así que nadie
-- sube de nivel su bloqueo. Un cambio de estado en curso hace esperar a la operación, que luego ve el estado nuevo; una
-- operación en curso hace esperar al cambio de estado, que luego ve sus citas.

-- ---------- Estado del paciente ----------

ALTER TABLE pac.paciente
    ADD COLUMN activo            boolean      NOT NULL DEFAULT true,
    ADD COLUMN fecha_estado      timestamp(0),
    ADD COLUMN usuario_estado_id integer,
    ADD COLUMN motivo_estado     varchar(500),
    ADD CONSTRAINT fk_paciente_usuario_estado_id FOREIGN KEY (usuario_estado_id) REFERENCES seg.usuario (usuario_id),
    ADD CONSTRAINT ck_paciente_estado CHECK (
        (fecha_estado IS NULL AND usuario_estado_id IS NULL AND motivo_estado IS NULL)
        OR (fecha_estado IS NOT NULL AND usuario_estado_id IS NOT NULL AND btrim(motivo_estado) <> ''));

COMMENT ON COLUMN pac.paciente.activo IS 'Fase 9D: inactivo no se usa para citas, atenciones, documentos ni consumos.';
COMMENT ON COLUMN pac.paciente.motivo_estado IS 'Motivo del último cambio de estado (desactivar o reactivar).';

-- ---------- Búsqueda con estado ----------
-- La misma búsqueda de pac.fn_paciente_listar (V018), con el estado y un filtro: p_activo = true solo activos, false
-- solo inactivos, NULL todos. pac.fn_paciente_listar queda sin uso (cambiar su resultado exige borrarla).
CREATE FUNCTION pac.fn_paciente_buscar(p_texto varchar, p_limite integer, p_id integer, p_activo boolean)
RETURNS TABLE (
    paciente_id                  integer,
    tipo_identificacion          varchar,
    numero_identificacion        varchar,
    identificacion               varchar,
    nombres                      varchar,
    apellidos                    varchar,
    fecha_nacimiento             date,
    sexo                         char(1),
    tipo_sangre                  varchar,
    telefono                     varchar,
    correo                       varchar,
    direccion                    varchar,
    contacto_emergencia_nombre   varchar,
    contacto_emergencia_telefono varchar,
    rtn                          char(14),
    activo                       boolean,
    fecha_estado                 timestamp,
    usuario_estado               varchar,
    motivo_estado                varchar,
    total_filas                  bigint
)
LANGUAGE plpgsql
STABLE
AS $$
DECLARE
    v_clave    text := cfg.fn_texto_clave(coalesce(p_texto, ''));
    v_patrones text[];
    v_ident    text := upper(regexp_replace(coalesce(p_texto, ''), '[\s-]', '', 'g'));
    v_digitos  text := regexp_replace(coalesce(p_texto, ''), '[^0-9]', '', 'g');
BEGIN
    v_patrones := ARRAY(SELECT '%' || w || '%' FROM unnest(string_to_array(v_clave, ' ')) w WHERE w <> '');
    RETURN QUERY
    SELECT p.paciente_id, p.tipo_identificacion, p.numero_identificacion,
           pac.fn_identificacion_mostrar(p.tipo_identificacion, p.numero_identificacion),
           p.nombres, p.apellidos, p.fecha_nacimiento, p.sexo, p.tipo_sangre, p.telefono, p.correo, p.direccion,
           p.contacto_emergencia_nombre, p.contacto_emergencia_telefono, p.rtn,
           p.activo, p.fecha_estado::timestamp, u.nombre_completo, p.motivo_estado, count(*) OVER ()
    FROM pac.paciente p
    LEFT JOIN seg.usuario u ON u.usuario_id = p.usuario_estado_id
    WHERE (p_id IS NULL OR p.paciente_id = p_id)
      AND (p_activo IS NULL OR p.activo = p_activo)
      AND (cardinality(v_patrones) = 0
           OR cfg.fn_texto_clave(p.nombres || ' ' || p.apellidos) LIKE ALL (v_patrones)
           OR (v_ident <> '' AND p.numero_identificacion LIKE v_ident || '%')
           OR (length(v_digitos) >= 4 AND v_digitos = regexp_replace(v_clave, '[\s-]', '', 'g')
               AND strpos(regexp_replace(coalesce(p.telefono, ''), '[^0-9]', '', 'g'), v_digitos) > 0))
    ORDER BY cfg.fn_texto_clave(p.apellidos), cfg.fn_texto_clave(p.nombres), p.paciente_id
    LIMIT p_limite;
END
$$;

-- ---------- Desactivar y reactivar ----------

CREATE FUNCTION pac.fn_paciente_cambiar_estado(p_id integer, p_activo boolean, p_motivo varchar,
                                               p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_p      pac.paciente;
    v_motivo varchar := btrim(coalesce(p_motivo, ''));
    v_citas  integer;
BEGIN
    IF p_activo IS NULL THEN
        RAISE EXCEPTION 'pac.fn_paciente_cambiar_estado: estado nulo.';
    END IF;
    IF v_motivo = '' OR length(v_motivo) > 500 THEN
        PERFORM cfg.fn_error('51322', 'El motivo es obligatorio (hasta 500 caracteres).');
    END IF;

    SELECT * INTO v_p FROM pac.paciente WHERE paciente_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51301', 'El paciente no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_p.activo = p_activo THEN
        PERFORM cfg.fn_error('51325', CASE WHEN p_activo THEN 'El paciente ya está activo.' ELSE 'El paciente ya está inactivo.' END);
    END IF;

    -- Con el paciente FOR UPDATE, una cita en curso (su llave foránea lo toma FOR KEY SHARE) ya terminó.
    IF NOT p_activo THEN
        SELECT count(*) INTO v_citas
        FROM pac.cita c
        WHERE c.paciente_id = p_id AND c.estado = 'PROGRAMADA' AND c.inicio > cfg.fn_ahora();
        IF v_citas > 0 THEN
            PERFORM cfg.fn_error('51323', 'El paciente tiene ' || v_citas
                || CASE WHEN v_citas = 1 THEN ' cita programada' ELSE ' citas programadas' END
                || ' a futuro: cancélelas o atiéndalas antes de desactivarlo.');
        END IF;
    END IF;

    UPDATE pac.paciente
       SET activo = p_activo, fecha_estado = cfg.fn_ahora(), usuario_estado_id = p_usuario_accion_id,
           motivo_estado = v_motivo
     WHERE paciente_id = p_id;

    -- Solo el estado y el motivo: los datos del paciente no cambian.
    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'PAC-01', CASE WHEN p_activo THEN 'ACTIVAR' ELSE 'DESACTIVAR' END,
        'pac.paciente', p_id, jsonb_build_object('activo', p_activo, 'motivo', v_motivo), p_direccion_ip);
END
$$;

COMMENT ON FUNCTION pac.fn_paciente_cambiar_estado(integer, boolean, varchar, integer, varchar) IS
    'PAC-01 · EDITAR (Fase 9D). Motivo obligatorio (51322); 51325 si ya está en ese estado; 51323 con citas programadas a futuro.';

-- ---------- Un paciente inactivo no recibe citas, atenciones, documentos ni consumos ----------
-- Trigger BEFORE INSERT: cubre toda función que inserte en esas tablas. Toma el paciente FOR KEY SHARE (el mismo nivel
-- que la llave foránea y que la emisión o el consumo ya toman): espera a un cambio de estado en curso y ve el nuevo.
CREATE FUNCTION pac.fn_paciente_verificar_activo()
RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    v_activo boolean;
BEGIN
    IF NEW.paciente_id IS NULL THEN
        RETURN NEW;
    END IF;
    SELECT p.activo INTO v_activo FROM pac.paciente p WHERE p.paciente_id = NEW.paciente_id FOR KEY SHARE;
    IF v_activo IS FALSE THEN
        PERFORM cfg.fn_error('51324', 'El paciente está inactivo: reactívelo en Pacientes para registrarle citas, '
            || 'atenciones, documentos o consumos.');
    END IF;
    RETURN NEW;
END
$$;

CREATE TRIGGER tg_cita_paciente_activo BEFORE INSERT ON pac.cita
    FOR EACH ROW EXECUTE FUNCTION pac.fn_paciente_verificar_activo();
CREATE TRIGGER tg_atencion_paciente_activo BEFORE INSERT ON cli.atencion
    FOR EACH ROW EXECUTE FUNCTION pac.fn_paciente_verificar_activo();
CREATE TRIGGER tg_documento_paciente_activo BEFORE INSERT ON fac.documento
    FOR EACH ROW EXECUTE FUNCTION pac.fn_paciente_verificar_activo();
CREATE TRIGGER tg_consumo_paciente_activo BEFORE INSERT ON egr.consumo
    FOR EACH ROW EXECUTE FUNCTION pac.fn_paciente_verificar_activo();
