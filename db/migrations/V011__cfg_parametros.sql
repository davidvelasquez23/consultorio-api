-- V011: CFG-04 Parámetros generales (especificación §4.2) y habilitación de CFG-01 a CFG-04.
--   Valores iniciales: FACTURAR_SIN_STOCK = ADVERTIR (§6.9), MOSTRAR_LOGO_FACTURA = NO,
--   RECIBO_CALCULA_ISV = SI, CAJA_OBLIGATORIA = NO, CAI_ALERTA_DIAS = 30 y
--   CAI_ALERTA_NUMEROS = 50 (F3-3), agenda 08:00 a 17:00 con citas de 30 minutos (F3-4).
--   Cada parámetro declara su tipo y lo que admite; la base valida al guardar.
--   Los mínimos y máximos de los números los propuso el agente (revisables).
-- Errores 511xx.

CREATE TABLE cfg.parametro (
    codigo                  varchar(40)  NOT NULL,
    grupo                   varchar(40)  NOT NULL,
    nombre                  varchar(100) NOT NULL,
    descripcion             varchar(300) NOT NULL,
    tipo                    varchar(10)  NOT NULL,
    opciones                varchar(20)[],
    minimo                  integer,
    maximo                  integer,
    valor                   varchar(20)  NOT NULL,
    orden                   smallint     NOT NULL,
    fecha_modificacion      timestamp(0),
    usuario_modificacion_id integer,
    CONSTRAINT pk_parametro PRIMARY KEY (codigo),
    CONSTRAINT fk_parametro_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_parametro_tipo CHECK (tipo IN ('OPCION', 'ENTERO', 'HORA')),
    CONSTRAINT ck_parametro_definicion CHECK (
        (tipo = 'OPCION' AND cardinality(opciones) >= 2 AND minimo IS NULL AND maximo IS NULL)
        OR (tipo = 'ENTERO' AND opciones IS NULL AND minimo IS NOT NULL AND maximo >= minimo)
        OR (tipo = 'HORA' AND opciones IS NULL AND minimo IS NULL AND maximo IS NULL))
);

COMMENT ON TABLE cfg.parametro IS 'Parámetros generales (CFG-04). Se leen con cfg.fn_parametro_valor.';

INSERT INTO cfg.parametro (codigo, grupo, nombre, descripcion, tipo, opciones, minimo, maximo, valor, orden) VALUES
    ('FACTURAR_SIN_STOCK', 'Facturación', 'Facturar sin existencia',
     'ADVERTIR: pide confirmación y requiere el permiso Sin stock. BLOQUEAR: no permite vender sin existencia.',
     'OPCION', ARRAY['ADVERTIR', 'BLOQUEAR'], NULL, NULL, 'ADVERTIR', 10),
    ('MOSTRAR_LOGO_FACTURA', 'Facturación', 'Logo en la factura',
     'Imprime el logo de factura en la hoja matricial. Por defecto NO, por la impresora matricial.',
     'OPCION', ARRAY['SI', 'NO'], NULL, NULL, 'NO', 20),
    ('RECIBO_CALCULA_ISV', 'Facturación', 'ISV en recibos internos',
     'SI: el recibo calcula como la factura e imprime solo el total.',
     'OPCION', ARRAY['SI', 'NO'], NULL, NULL, 'SI', 30),
    ('CAJA_OBLIGATORIA', 'Facturación', 'Caja obligatoria',
     'SI: no se factura sin una caja abierta. NO: se permite y el cuadre advierte esos documentos.',
     'OPCION', ARRAY['SI', 'NO'], NULL, NULL, 'NO', 40),
    ('CAI_ALERTA_DIAS', 'Alertas del CAI', 'Días antes de la fecha límite',
     'Se avisa cuando faltan estos días o menos para la fecha límite de emisión del CAI.',
     'ENTERO', NULL, 1, 365, '30', 50),
    ('CAI_ALERTA_NUMEROS', 'Alertas del CAI', 'Números restantes',
     'Se avisa cuando quedan estos números o menos en el rango del CAI.',
     'ENTERO', NULL, 1, 1000000, '50', 60),
    ('AGENDA_HORA_INICIO', 'Agenda', 'Hora de inicio',
     'Primera hora en que se pueden agendar citas.',
     'HORA', NULL, NULL, NULL, '08:00', 70),
    ('AGENDA_HORA_FIN', 'Agenda', 'Hora de fin',
     'Hora en que termina la última cita del día.',
     'HORA', NULL, NULL, NULL, '17:00', 80),
    ('CITA_DURACION_MINUTOS', 'Agenda', 'Duración de la cita (minutos)',
     'Duración predeterminada de cada cita.',
     'ENTERO', NULL, 5, 240, '30', 90);

-- ---------------------------------------------------------------------------
-- Consulta
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_parametro_listar()
RETURNS SETOF cfg.parametro
LANGUAGE sql
STABLE
AS $$
    SELECT * FROM cfg.parametro ORDER BY orden
$$;

-- Valor de un parámetro (lo usan las funciones de las fases siguientes).
CREATE FUNCTION cfg.fn_parametro_valor(p_codigo varchar)
RETURNS varchar
LANGUAGE plpgsql
STABLE
AS $$
DECLARE
    v_valor varchar;
BEGIN
    SELECT valor INTO v_valor FROM cfg.parametro WHERE codigo = p_codigo;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51120', 'El parámetro ' || p_codigo || ' no existe.', 'NO_ENCONTRADO');
    END IF;
    RETURN v_valor;
END
$$;

-- ¿El valor es válido para el parámetro? Devuelve el valor normalizado o lanza 51121.
CREATE FUNCTION cfg.fn_parametro_normalizar(p_parametro cfg.parametro, p_valor varchar)
RETURNS varchar
LANGUAGE plpgsql
IMMUTABLE
AS $$
DECLARE
    v_valor varchar := upper(btrim(p_valor));
    v_numero integer;
BEGIN
    IF p_parametro.tipo = 'OPCION' THEN
        IF v_valor IS NULL OR NOT v_valor = ANY (p_parametro.opciones) THEN
            PERFORM cfg.fn_error('51121', p_parametro.nombre || ': elija ' || array_to_string(p_parametro.opciones, ' o ') || '.');
        END IF;
        RETURN v_valor;
    ELSIF p_parametro.tipo = 'ENTERO' THEN
        IF v_valor IS NULL OR v_valor !~ '^[0-9]{1,9}$' THEN
            PERFORM cfg.fn_error('51121', p_parametro.nombre || ': debe ser un número entero.');
        END IF;
        v_numero := v_valor::integer;
        IF v_numero NOT BETWEEN p_parametro.minimo AND p_parametro.maximo THEN
            PERFORM cfg.fn_error('51121', p_parametro.nombre || ': debe estar entre ' || p_parametro.minimo
                || ' y ' || p_parametro.maximo || '.');
        END IF;
        RETURN v_numero::text;
    ELSE
        IF v_valor IS NULL OR v_valor !~ '^([01][0-9]|2[0-3]):[0-5][0-9]$' THEN
            PERFORM cfg.fn_error('51121', p_parametro.nombre || ': debe ser una hora HH:MM de 00:00 a 23:59.');
        END IF;
        RETURN v_valor;
    END IF;
END
$$;

-- ---------------------------------------------------------------------------
-- Guardar (CFG-04 · EDITAR): p_parametros = [{ "codigo": ..., "valor": ... }].
-- Valida todo antes de guardar; la bitácora lleva solo lo que cambió.
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_parametros_guardar(p_parametros jsonb, p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_item    jsonb;
    v_p       cfg.parametro;
    v_valor   varchar;
    v_antes   jsonb := '{}';
    v_despues jsonb := '{}';
BEGIN
    IF p_parametros IS NULL OR jsonb_typeof(p_parametros) <> 'array' THEN
        PERFORM cfg.fn_error('51121', 'La lista de parámetros no tiene el formato esperado.');
    END IF;

    PERFORM 1 FROM cfg.parametro FOR UPDATE;

    FOR v_item IN SELECT * FROM jsonb_array_elements(p_parametros) LOOP
        SELECT * INTO v_p FROM cfg.parametro WHERE codigo = v_item->>'codigo';
        IF NOT FOUND THEN
            PERFORM cfg.fn_error('51120', 'El parámetro ' || coalesce(v_item->>'codigo', '(vacío)') || ' no existe.', 'NO_ENCONTRADO');
        END IF;
        v_valor := cfg.fn_parametro_normalizar(v_p, v_item->>'valor');
        IF v_valor <> v_p.valor THEN
            UPDATE cfg.parametro
               SET valor = v_valor, fecha_modificacion = cfg.fn_ahora(), usuario_modificacion_id = p_usuario_accion_id
             WHERE codigo = v_p.codigo;
            v_antes := v_antes || jsonb_build_object(v_p.codigo, v_p.valor);
            v_despues := v_despues || jsonb_build_object(v_p.codigo, v_valor);
        END IF;
    END LOOP;

    -- Regla entre parámetros: la agenda empieza antes de terminar
    IF (SELECT valor FROM cfg.parametro WHERE codigo = 'AGENDA_HORA_INICIO')
       >= (SELECT valor FROM cfg.parametro WHERE codigo = 'AGENDA_HORA_FIN') THEN
        PERFORM cfg.fn_error('51122', 'La hora de inicio de la agenda debe ser anterior a la hora de fin.');
    END IF;

    IF v_despues <> '{}' THEN
        PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'CFG-04', 'EDITAR', 'cfg.parametro', NULL,
            jsonb_build_object('antes', v_antes, 'despues', v_despues), p_direccion_ip);
    END IF;
END
$$;

-- ---------------------------------------------------------------------------
-- Pantallas construidas en la Fase 3A
-- ---------------------------------------------------------------------------
UPDATE seg.pantalla SET habilitada = true WHERE codigo IN ('CFG-01', 'CFG-02', 'CFG-03', 'CFG-04');
