-- Fase 4B (revisión del usuario, 2026-12-07):
--   A. CLI-05 · ELIMINAR: borrado real del historial clínico de un paciente. Excepción deliberada a
--      "nada se borra", decidida por el dueño y bajo responsabilidad del administrador.
--   Bitácora clínica sin contenido: desde aquí, las entradas de antecedentes, atenciones, recetas y
--      adjuntos guardan solo ids, estado y motivo (las anteriores no cambian: la bitácora es inmutable).
--   C. IMP-02 ampliada: la atención completa, con todas sus recetas y sus adjuntos vigentes.
--   D. Ver un adjunto en el navegador queda en la bitácora como VER.

-- ---------------------------------------------------------------------------
-- A. Acción ELIMINAR (autorizada por el usuario solo para esta sentencia)
-- ---------------------------------------------------------------------------
ALTER TABLE seg.pantalla_accion /* autorizado */
    DROP CONSTRAINT ck_pantalla_accion_accion,
    ADD CONSTRAINT ck_pantalla_accion_accion
        CHECK (accion IN ('VER', 'CREAR', 'EDITAR', 'ANULAR', 'IMPRIMIR', 'RECIBO', 'SIN_STOCK', 'ELIMINAR'));

-- Solo en CLI-05. El rol de sistema la tiene implícita (F2-1); a los demás se asigna en SEG-04.
INSERT INTO seg.pantalla_accion (pantalla_id, accion)
SELECT p.pantalla_id, 'ELIMINAR' FROM seg.pantalla p WHERE p.codigo = 'CLI-05';

-- ---------------------------------------------------------------------------
-- Bitácora clínica: solo ids, estado y motivo
-- ---------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION cli.fn_antecedente_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('pacienteId', a.paciente_id, 'vigente', a.vigente)
    FROM cli.antecedente a
    WHERE a.antecedente_id = p_id
$$;

CREATE OR REPLACE FUNCTION cli.fn_atencion_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('pacienteId', a.paciente_id, 'medicoId', a.medico_id, 'citaId', a.cita_id)
    FROM cli.atencion a
    WHERE a.atencion_id = p_id
$$;

CREATE OR REPLACE FUNCTION cli.fn_receta_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('numero', r.numero, 'atencionId', r.atencion_id, 'estado', r.estado,
                              'motivoAnulacion', r.motivo_anulacion)
    FROM cli.receta r
    WHERE r.receta_id = p_id
$$;

CREATE OR REPLACE FUNCTION cli.fn_adjunto_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object('pacienteId', a.paciente_id, 'atencionId', a.atencion_id, 'estado', a.estado,
                              'motivoAnulacion', a.motivo_anulacion)
    FROM cli.adjunto a
    WHERE a.adjunto_id = p_id
$$;

-- Contenido completo, solo para saber si una edición cambió algo (nunca va a la bitácora).
CREATE FUNCTION cli.fn_antecedente_contenido(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT to_jsonb(a) - 'fecha_modificacion' - 'usuario_modificacion_id' FROM cli.antecedente a WHERE a.antecedente_id = p_id
$$;

CREATE FUNCTION cli.fn_atencion_contenido(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT to_jsonb(a) - 'fecha_modificacion' - 'usuario_modificacion_id' FROM cli.atencion a WHERE a.atencion_id = p_id
$$;

CREATE OR REPLACE FUNCTION cli.fn_antecedente_editar(p_id integer, p_tipo varchar, p_descripcion varchar, p_notas varchar,
                                                     p_vigente boolean, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_contenido jsonb;
    v_antes     jsonb;
BEGIN
    PERFORM 1 FROM cli.antecedente WHERE antecedente_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51401', 'El antecedente no existe.', 'NO_ENCONTRADO');
    END IF;
    PERFORM cli.fn_antecedente_validar(p_tipo, p_descripcion);

    v_contenido := cli.fn_antecedente_contenido(p_id);
    v_antes := cli.fn_antecedente_json(p_id);
    UPDATE cli.antecedente
       SET tipo = upper(btrim(p_tipo)), descripcion = btrim(p_descripcion), notas = nullif(btrim(p_notas), ''),
           vigente = coalesce(p_vigente, true), fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
     WHERE antecedente_id = p_id;

    IF v_contenido <> cli.fn_antecedente_contenido(p_id) THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-01', 'EDITAR', 'cli.antecedente', p_id,
            jsonb_build_object('antes', v_antes, 'despues', cli.fn_antecedente_json(p_id)), p_direccion_ip);
    END IF;
END
$$;

CREATE OR REPLACE FUNCTION cli.fn_atencion_editar(
    p_id integer, p_motivo varchar, p_signos jsonb, p_examen varchar, p_diagnostico varchar, p_tratamiento varchar,
    p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_a         cli.atencion;
    v_contenido jsonb;
BEGIN
    SELECT * INTO v_a FROM cli.atencion WHERE atencion_id = p_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51410', 'La atención no existe.', 'NO_ENCONTRADO');
    END IF;
    IF v_a.fecha::date <> cfg.fn_ahora()::date THEN
        PERFORM cfg.fn_error('51411', 'La atención solo se edita el mismo día. Para aclarar algo, use una nota aclaratoria.');
    END IF;
    IF NOT seg.fn_usuario_es_administrador(p_usuario_accion_id)
       AND v_a.medico_id IS DISTINCT FROM (SELECT u.medico_id FROM seg.usuario u WHERE u.usuario_id = p_usuario_accion_id) THEN
        PERFORM cfg.fn_error('51412', 'Solo el médico que hizo la atención o el administrador pueden editarla.', 'NO_AUTORIZADO');
    END IF;
    PERFORM cli.fn_atencion_validar_textos(p_motivo);
    PERFORM cli.fn_signos_validar(p_signos);

    v_contenido := cli.fn_atencion_contenido(p_id);
    UPDATE cli.atencion
       SET motivo = btrim(p_motivo),
           presion_sistolica = cli.fn_signo(p_signos, 'presion_sistolica'),
           presion_diastolica = cli.fn_signo(p_signos, 'presion_diastolica'),
           frecuencia_cardiaca = cli.fn_signo(p_signos, 'frecuencia_cardiaca'),
           frecuencia_respiratoria = cli.fn_signo(p_signos, 'frecuencia_respiratoria'),
           temperatura = cli.fn_signo(p_signos, 'temperatura'),
           peso = cli.fn_signo(p_signos, 'peso'),
           talla = cli.fn_signo(p_signos, 'talla'),
           saturacion_o2 = cli.fn_signo(p_signos, 'saturacion_o2'),
           glucosa_capilar = cli.fn_signo(p_signos, 'glucosa_capilar'),
           examen = nullif(btrim(p_examen), ''),
           diagnostico = nullif(btrim(p_diagnostico), ''),
           tratamiento = nullif(btrim(p_tratamiento), ''),
           fecha_modificacion = cfg.fn_ahora(),
           usuario_modificacion_id = p_usuario_accion_id
     WHERE atencion_id = p_id;

    IF v_contenido <> cli.fn_atencion_contenido(p_id) THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-02', 'EDITAR', 'cli.atencion', p_id,
            cli.fn_atencion_json(p_id), p_direccion_ip);
    END IF;
END
$$;

-- ---------------------------------------------------------------------------
-- D. Abrir un adjunto: DESCARGAR o VER (en el navegador). Sin nombre del archivo en la bitácora.
-- ---------------------------------------------------------------------------
CREATE FUNCTION cli.fn_adjunto_abrir(p_id integer, p_accion varchar, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS TABLE (clave varchar, nombre_archivo varchar, tipo_mime varchar, tamano_bytes integer)
LANGUAGE plpgsql
AS $$
BEGIN
    IF p_accion NOT IN ('DESCARGAR', 'VER') THEN
        RAISE EXCEPTION 'Acción de adjunto no válida: %', p_accion;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM cli.adjunto a WHERE a.adjunto_id = p_id) THEN
        PERFORM cfg.fn_error('51430', 'El adjunto no existe.', 'NO_ENCONTRADO');
    END IF;
    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-04', p_accion, 'cli.adjunto', p_id,
        cli.fn_adjunto_json(p_id), p_direccion_ip);
    RETURN QUERY
    SELECT a.clave, a.nombre_archivo, a.tipo_mime, a.tamano_bytes FROM cli.adjunto a WHERE a.adjunto_id = p_id;
END
$$;

CREATE OR REPLACE FUNCTION cli.fn_adjunto_descargar(p_id integer, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS TABLE (clave varchar, nombre_archivo varchar, tipo_mime varchar, tamano_bytes integer)
LANGUAGE sql
AS $$
    SELECT * FROM cli.fn_adjunto_abrir(p_id, 'DESCARGAR', p_usuario_accion_id, p_direccion_ip)
$$;

-- ---------------------------------------------------------------------------
-- A. Las recetas se pueden borrar solo dentro de cli.fn_historial_eliminar
-- ---------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION cli.fn_receta_proteger()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    -- Borrado del historial clínico (CLI-05 · ELIMINAR): la función marca su propia transacción.
    IF TG_OP = 'DELETE' AND current_setting('cli.eliminando_historial', true) = 'si' THEN
        RETURN OLD;
    END IF;
    IF TG_OP = 'UPDATE' AND TG_TABLE_NAME = 'receta' THEN
        IF OLD.estado = 'VIGENTE' AND NEW.estado = 'ANULADA'
           AND (NEW.numero, NEW.atencion_id, NEW.fecha, NEW.usuario_creacion_id)
               IS NOT DISTINCT FROM (OLD.numero, OLD.atencion_id, OLD.fecha, OLD.usuario_creacion_id) THEN
            RETURN NEW;
        END IF;
    END IF;
    PERFORM cfg.fn_error('51427', 'La receta no se edita ni se borra; si tiene un error, anúlela y haga otra.');
    RETURN NULL;
END
$$;

-- CLI-05 · ELIMINAR: borra físicamente antecedentes, atenciones, recetas con sus líneas y adjuntos del
-- paciente, en una transacción con el paciente bloqueado. No toca los datos del paciente ni sus citas
-- (las atendidas quedan sin atención). Confirma con el nombre completo escrito (sin mayúsculas, tildes
-- ni espacios de más). Devuelve los conteos y las claves de los archivos, que la API borra del almacén
-- después de confirmar. La bitácora guarda el motivo y los conteos, no el contenido.
CREATE FUNCTION cli.fn_historial_eliminar(p_paciente_id integer, p_motivo varchar, p_nombre varchar,
                                          p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS jsonb
LANGUAGE plpgsql
AS $$
DECLARE
    v_p          pac.paciente;
    v_claves     jsonb;
    v_conteos    jsonb;
    v_lineas     integer;
    v_recetas    integer;
    v_adjuntos   integer;
    v_atenciones integer;
    v_antecedentes integer;
BEGIN
    SELECT * INTO v_p FROM pac.paciente WHERE paciente_id = p_paciente_id FOR UPDATE;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51301', 'El paciente no existe.', 'NO_ENCONTRADO');
    END IF;
    IF nullif(btrim(p_motivo), '') IS NULL OR length(btrim(p_motivo)) > 500 THEN
        PERFORM cfg.fn_error('51441', 'El motivo de la eliminación es obligatorio (hasta 500 caracteres).');
    END IF;
    IF cfg.fn_texto_clave(coalesce(p_nombre, '')) <> cfg.fn_texto_clave(v_p.nombres || ' ' || v_p.apellidos) THEN
        PERFORM cfg.fn_error('51442', 'Para confirmar, escriba el nombre completo del paciente tal como aparece en el expediente.');
    END IF;

    -- Las atenciones también: una receta o un adjunto que se esté creando sobre ellas espera o termina antes.
    PERFORM 1 FROM cli.atencion WHERE paciente_id = p_paciente_id FOR UPDATE;

    SELECT coalesce(jsonb_agg(a.clave ORDER BY a.adjunto_id), '[]'::jsonb) INTO v_claves
      FROM cli.adjunto a WHERE a.paciente_id = p_paciente_id;

    PERFORM set_config('cli.eliminando_historial', 'si', true);
    DELETE FROM cli.receta_linea l
     USING cli.receta r, cli.atencion a
     WHERE l.receta_id = r.receta_id AND r.atencion_id = a.atencion_id AND a.paciente_id = p_paciente_id;
    GET DIAGNOSTICS v_lineas = ROW_COUNT;
    DELETE FROM cli.receta r
     USING cli.atencion a
     WHERE r.atencion_id = a.atencion_id AND a.paciente_id = p_paciente_id;
    GET DIAGNOSTICS v_recetas = ROW_COUNT;
    PERFORM set_config('cli.eliminando_historial', '', true);

    DELETE FROM cli.adjunto WHERE paciente_id = p_paciente_id;
    GET DIAGNOSTICS v_adjuntos = ROW_COUNT;
    DELETE FROM cli.atencion WHERE paciente_id = p_paciente_id;
    GET DIAGNOSTICS v_atenciones = ROW_COUNT;
    DELETE FROM cli.antecedente WHERE paciente_id = p_paciente_id;
    GET DIAGNOSTICS v_antecedentes = ROW_COUNT;

    v_conteos := jsonb_build_object('antecedentes', v_antecedentes, 'atenciones', v_atenciones, 'recetas', v_recetas,
                                    'lineasReceta', v_lineas, 'adjuntos', v_adjuntos);
    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-05', 'ELIMINAR', 'pac.paciente', p_paciente_id,
        jsonb_build_object('motivo', btrim(p_motivo), 'borrados', v_conteos), p_direccion_ip);

    RETURN v_conteos || jsonb_build_object('claves', v_claves);
END
$$;

-- ---------------------------------------------------------------------------
-- C. IMP-02 Atención completa: todas las recetas (las anuladas solo con número y motivo) y los
--    adjuntos vigentes (sin el archivo). Con la firma del médico (V026). Sin montos.
-- ---------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION cli.fn_atencion_imprimir(p_id integer, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS jsonb
LANGUAGE plpgsql
AS $$
DECLARE
    v_paciente integer;
    v_medico   integer;
BEGIN
    SELECT paciente_id, medico_id INTO v_paciente, v_medico FROM cli.atencion WHERE atencion_id = p_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51410', 'La atención no existe.', 'NO_ENCONTRADO');
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CLI-02', 'IMPRIMIR', 'cli.atencion', p_id, NULL, p_direccion_ip);

    RETURN jsonb_build_object(
        'encabezado', cli.fn_encabezado_impresion(),
        'paciente', cli.fn_paciente_impresion(v_paciente),
        'alergias', cli.fn_alergias(v_paciente),
        'atencion', cli.fn_atencion_impresion(p_id),
        'medico', cli.fn_medico_impresion(v_medico, true),
        'recetas', (
            SELECT coalesce(jsonb_agg(jsonb_build_object(
                       'numero', r.numero, 'estado', r.estado, 'motivoAnulacion', r.motivo_anulacion,
                       'lineas', CASE WHEN r.estado = 'VIGENTE' THEN cli.fn_receta_lineas_json(r.receta_id) ELSE '[]'::jsonb END)
                     ORDER BY r.numero), '[]'::jsonb)
            FROM cli.receta r WHERE r.atencion_id = p_id),
        'adjuntos', (
            SELECT coalesce(jsonb_agg(jsonb_build_object('nombreArchivo', d.nombre_archivo, 'tipoMime', d.tipo_mime,
                                                         'fecha', d.fecha_creacion) ORDER BY d.adjunto_id), '[]'::jsonb)
            FROM cli.adjunto d WHERE d.atencion_id = p_id AND d.estado = 'VIGENTE'));
END
$$;
