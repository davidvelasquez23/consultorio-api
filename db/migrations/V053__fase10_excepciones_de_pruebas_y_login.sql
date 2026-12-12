-- Fase 10 (parte B): las excepciones de limpieza de las pruebas (V047 y V048) solo valen en la base de pruebas,
-- y el login deja de depender de una firma obsoleta.
--
-- 1. cfg.fn_es_base_de_pruebas(): la base actual termina en "_pruebas". En producción (clinica_kw1m) es falso, así
--    que ahí las cajas y los cierres de mes no se borran nunca, aunque alguien ponga la variable de la limpieza.
-- 2. fac.fn_caja_proteger y cfg.fn_cierre_mes_proteger: la misma excepción de antes, más esa condición.
-- 3. seg.fn_login_registrar_exito(usuario, sucursal, ip): con el cuerpo de la firma vieja (usuario, ip), que llamaba
--    por dentro. El comportamiento no cambia; la vieja queda sin uso.

CREATE FUNCTION cfg.fn_es_base_de_pruebas()
RETURNS boolean
LANGUAGE sql
STABLE
AS $$
    SELECT right(current_database()::text, 8) = '_pruebas'
$$;

COMMENT ON FUNCTION cfg.fn_es_base_de_pruebas() IS
    'Verdadero solo en una base cuyo nombre termina en "_pruebas". La usan las excepciones de limpieza de las pruebas '
    'de concurrencia (fac.fn_caja_proteger y cfg.fn_cierre_mes_proteger).';

CREATE OR REPLACE FUNCTION fac.fn_caja_proteger()
RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    v_cierre    text[] := ARRAY['estado', 'fecha_cierre', 'usuario_cierre_id', 'observacion_cierre'];
    v_anulacion text[] := ARRAY['estado', 'motivo_anulacion', 'fecha_anulacion', 'usuario_anulacion_id'];
    v_sucursal  integer;
BEGIN
    -- Limpieza de las pruebas de concurrencia (V047, V053): solo DELETE, solo en la base de pruebas, solo con la
    -- variable de la transacción y solo en sucursales marcadas [CONCURRENCIA].
    IF TG_OP = 'DELETE' AND cfg.fn_es_base_de_pruebas()
       AND current_setting('fac.limpiando_pruebas_concurrencia', true) = 'si' THEN
        IF TG_TABLE_NAME = 'caja_sesion' THEN
            v_sucursal := OLD.sucursal_id;
        ELSE
            SELECT c.sucursal_id INTO v_sucursal FROM fac.caja_sesion c WHERE c.caja_sesion_id = OLD.caja_sesion_id;
        END IF;
        IF EXISTS (SELECT 1 FROM cfg.sucursal s WHERE s.sucursal_id = v_sucursal AND s.nombre LIKE '[CONCURRENCIA] %') THEN
            RETURN OLD;
        END IF;
    END IF;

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

COMMENT ON FUNCTION fac.fn_caja_proteger() IS
    'FAC-05: protege caja_sesion, caja_salida y caja_cierre_detalle (51660). Única excepción (V047, V053): DELETE en '
    'la base de pruebas, con fac.limpiando_pruebas_concurrencia = ''si'' en la transacción y solo en sucursales '
    '"[CONCURRENCIA] …". En producción no hay excepción.';

CREATE OR REPLACE FUNCTION cfg.fn_cierre_mes_proteger()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    -- Limpieza de las pruebas de concurrencia (V048, V053): solo en la base de pruebas y solo el año 2000
    IF TG_OP = 'DELETE' AND cfg.fn_es_base_de_pruebas()
       AND current_setting('cfg.limpiando_pruebas_concurrencia', true) = 'si' AND OLD.anio = 2000 THEN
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

COMMENT ON FUNCTION cfg.fn_cierre_mes_proteger() IS
    'CFG-05: protege cierre_mes y cierre_mes_historial (51145). Única excepción (V048, V053): DELETE en la base de '
    'pruebas, con cfg.limpiando_pruebas_concurrencia = ''si'' en la transacción y solo del año 2000. En producción no '
    'hay excepción.';

-- Ingreso correcto en una sucursal: la bitácora del LOGIN lleva la sucursal y queda como la última usada.
CREATE OR REPLACE FUNCTION seg.fn_login_registrar_exito(p_usuario_id integer, p_sucursal_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_ahora           timestamp(0) := cfg.fn_ahora();
    v_bloqueado_hasta timestamp(0);
BEGIN
    IF NOT seg.fn_usuario_sucursal_permitida(p_usuario_id, p_sucursal_id) THEN
        PERFORM cfg.fn_error('51015', 'No tiene acceso a esa sucursal o está inactiva.');
    END IF;
    PERFORM set_config('consultorio.sucursal_id', p_sucursal_id::text, true);

    SELECT u.bloqueado_hasta
      INTO v_bloqueado_hasta
      FROM seg.usuario u
     WHERE u.usuario_id = p_usuario_id
       FOR UPDATE;

    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51003', 'El usuario no existe.', 'NO_ENCONTRADO');
    END IF;

    -- Otra petición simultánea pudo bloquear la cuenta mientras se verificaba la contraseña.
    IF v_bloqueado_hasta > v_ahora THEN
        PERFORM cfg.fn_error('51002',
            'La cuenta está bloqueada por intentos fallidos. Intente de nuevo después de las '
                || to_char(v_bloqueado_hasta, 'HH24:MI') || '.',
            'BLOQUEADO');
    END IF;

    UPDATE seg.usuario u
       SET intentos_fallidos   = 0,
           bloqueado_hasta     = NULL,
           fecha_ultimo_acceso = v_ahora,
           sucursal_ultima_id  = p_sucursal_id
     WHERE u.usuario_id = p_usuario_id;

    PERFORM seg.fn_bitacora_registrar(p_usuario_id, 'SEG-01', 'LOGIN', 'seg.usuario', p_usuario_id,
        NULL, p_direccion_ip);
END
$$;

COMMENT ON FUNCTION seg.fn_login_registrar_exito(integer, varchar) IS
    'Obsoleta desde V053 (la firma con p_sucursal_id ya no la llama). Se quita en la Fase 10, con autorización.';
