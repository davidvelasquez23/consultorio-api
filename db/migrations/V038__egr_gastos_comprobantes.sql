-- V038: Fase 7. EGR-01 Gastos: gasto manual, comprobantes y protecciones de egr.egreso. Especificación §4.8,
-- §4.2 (mes cerrado) y §6.
-- Decisiones del usuario (2026-12-08):
--   - proveedor y número de documento opcionales; el número exige proveedor; "proveedor + número no repiten
--     otro gasto ni una compra vigente" aplica solo cuando vienen los dos, y vale en los dos sentidos: la
--     compra también se rechaza si un gasto manual vigente ya tiene ese proveedor y número (inv.fn_compra_registrar
--     se reemplaza aquí);
--   - comprobante opcional al crear; se agrega o reemplaza después. El reemplazado se conserva (historial en
--     egr.egreso_comprobante; el archivo sigue en el almacén).
-- Reglas del gasto manual:
--   - fecha no futura; monto > 0 (2 decimales, hasta 99999999.99); categoría activa que no sea de sistema;
--   - fecha y monto se editan solo si el gasto es del mes en curso, y la fecha nueva también cae en él;
--   - la descripción y el comprobante se cambian siempre, aunque el mes esté cerrado (§4.2);
--   - categoría, proveedor y número se editan con el mes del gasto abierto; anular exige el mes del gasto abierto.
-- Orden de bloqueos (database.md §7): mes (1) → sucursal (2) → categoría y proveedor FOR SHARE → candado del par
-- proveedor + número (8, el mismo de la compra) → egreso FOR UPDATE (10).
-- Errores 51701–51719.

-- ---------- egr.egreso: auditoría de la edición y reglas del gasto manual ----------
ALTER TABLE egr.egreso
    ADD COLUMN fecha_modificacion      timestamp(0),
    ADD COLUMN usuario_modificacion_id integer,
    ADD CONSTRAINT fk_egreso_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id) REFERENCES seg.usuario (usuario_id),
    ADD CONSTRAINT ck_egreso_documento CHECK (origen <> 'MANUAL' OR numero_documento IS NULL OR proveedor_id IS NOT NULL),
    ADD CONSTRAINT ck_egreso_numero_documento CHECK (numero_documento IS NULL
        OR (btrim(numero_documento) <> '' AND numero_documento = btrim(numero_documento)));

-- Proveedor + número no se repiten entre los gastos manuales vigentes (la función lo valida antes, con el candado
-- del par; el índice cubre cualquier otro camino).
CREATE UNIQUE INDEX uq_egreso_documento ON egr.egreso (proveedor_id, upper(numero_documento))
    WHERE origen = 'MANUAL' AND estado = 'VIGENTE' AND proveedor_id IS NOT NULL AND numero_documento IS NOT NULL;

COMMENT ON TABLE egr.egreso IS
    'Egresos por sucursal: MANUAL (EGR-01), COMPRA (INV-02), CONSUMO (EGR-02) y DOCUMENTO (líneas no cobradas de '
    'una factura o recibo). Nada se borra: se anulan (51715). Solo el MANUAL vigente se edita (egr.fn_gasto_editar).';

-- ---------- Comprobantes del gasto manual (historial; nada se borra) ----------
CREATE TABLE egr.egreso_comprobante (
    egreso_comprobante_id integer      GENERATED ALWAYS AS IDENTITY,
    egreso_id             integer      NOT NULL,
    nombre_archivo        varchar(255) NOT NULL,
    tipo_mime             varchar(30)  NOT NULL,
    tamano_bytes          integer      NOT NULL,
    clave                 varchar(200) NOT NULL,
    vigente               boolean      NOT NULL DEFAULT true,
    fecha_creacion        timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_creacion_id   integer      NOT NULL,
    fecha_reemplazo       timestamp(0),
    usuario_reemplazo_id  integer,
    CONSTRAINT pk_egreso_comprobante PRIMARY KEY (egreso_comprobante_id),
    CONSTRAINT uq_egreso_comprobante_clave UNIQUE (clave),
    CONSTRAINT fk_egreso_comprobante_egreso_id FOREIGN KEY (egreso_id) REFERENCES egr.egreso (egreso_id),
    CONSTRAINT fk_egreso_comprobante_usuario_creacion_id FOREIGN KEY (usuario_creacion_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT fk_egreso_comprobante_usuario_reemplazo_id FOREIGN KEY (usuario_reemplazo_id) REFERENCES seg.usuario (usuario_id),
    CONSTRAINT ck_egreso_comprobante_nombre CHECK (btrim(nombre_archivo) <> ''),
    CONSTRAINT ck_egreso_comprobante_tipo CHECK (tipo_mime IN ('application/pdf', 'image/jpeg', 'image/png')),
    CONSTRAINT ck_egreso_comprobante_tamano CHECK (tamano_bytes BETWEEN 1 AND 10485760),
    CONSTRAINT ck_egreso_comprobante_reemplazo CHECK (
        (vigente AND fecha_reemplazo IS NULL AND usuario_reemplazo_id IS NULL)
        OR (NOT vigente AND fecha_reemplazo IS NOT NULL AND usuario_reemplazo_id IS NOT NULL))
);

-- Un solo comprobante vigente por gasto.
CREATE UNIQUE INDEX uq_egreso_comprobante_vigente ON egr.egreso_comprobante (egreso_id) WHERE vigente;

COMMENT ON TABLE egr.egreso_comprobante IS
    'Comprobantes del gasto manual (EGR-01): solo metadatos y la clave del almacén (IAlmacenArchivos). Al reemplazar, '
    'el anterior queda con vigente = false y su archivo se conserva. Nada se borra (51715).';

-- ---------- "Nada se borra" en egresos y comprobantes ----------
-- egr.egreso: sin DELETE ni TRUNCATE. UPDATE permitido:
--   - VIGENTE → ANULADO con sus datos de anulación (cualquier origen: compra, documento, consumo y manual);
--   - en un MANUAL vigente, los campos editables (categoría, fecha, proveedor, número, descripción, monto) y su
--     auditoría de modificación (las reglas las aplica egr.fn_gasto_editar).
-- egr.egreso_comprobante: sin DELETE ni TRUNCATE; solo vigente → no vigente con su fecha y usuario.
CREATE FUNCTION egr.fn_egreso_proteger()
RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    v_anulacion text[] := ARRAY['estado', 'motivo_anulacion', 'fecha_anulacion', 'usuario_anulacion_id'];
    v_editables text[] := ARRAY['categoria_gasto_id', 'fecha', 'proveedor_id', 'numero_documento', 'descripcion', 'monto',
                                'fecha_modificacion', 'usuario_modificacion_id'];
    v_reemplazo text[] := ARRAY['vigente', 'fecha_reemplazo', 'usuario_reemplazo_id'];
BEGIN
    IF TG_OP = 'UPDATE' AND TG_TABLE_NAME = 'egreso' THEN
        IF OLD.estado = 'VIGENTE' AND NEW.estado = 'ANULADO'
           AND (to_jsonb(NEW) - v_anulacion) = (to_jsonb(OLD) - v_anulacion) THEN
            RETURN NEW;
        END IF;
        IF OLD.origen = 'MANUAL' AND OLD.estado = 'VIGENTE' AND NEW.estado = 'VIGENTE'
           AND (to_jsonb(NEW) - v_editables) = (to_jsonb(OLD) - v_editables) THEN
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

CREATE TRIGGER tg_egreso_proteger BEFORE UPDATE OR DELETE ON egr.egreso
    FOR EACH ROW EXECUTE FUNCTION egr.fn_egreso_proteger();
CREATE TRIGGER tg_egreso_proteger_truncate BEFORE TRUNCATE ON egr.egreso
    FOR EACH STATEMENT EXECUTE FUNCTION egr.fn_egreso_proteger();
CREATE TRIGGER tg_egreso_comprobante_proteger BEFORE UPDATE OR DELETE ON egr.egreso_comprobante
    FOR EACH ROW EXECUTE FUNCTION egr.fn_egreso_proteger();
CREATE TRIGGER tg_egreso_comprobante_proteger_truncate BEFORE TRUNCATE ON egr.egreso_comprobante
    FOR EACH STATEMENT EXECUTE FUNCTION egr.fn_egreso_proteger();

-- ---------- Ayudas ----------
-- ¿El mes de la fecha está cerrado? (Solo para mostrar; las operaciones usan cfg.fn_periodo_verificar_abierto.)
CREATE FUNCTION egr.fn_mes_cerrado(p_fecha date)
RETURNS boolean
LANGUAGE sql
STABLE
AS $$
    SELECT EXISTS (SELECT 1 FROM cfg.cierre_mes c
                   WHERE c.anio = extract(year FROM p_fecha) AND c.mes = extract(month FROM p_fecha) AND c.estado = 'CERRADO')
$$;

-- Candado del par proveedor + número: el MISMO que toma inv.fn_compra_registrar (nivel 8).
CREATE FUNCTION egr.fn_documento_par_bloquear(p_proveedor_id integer, p_numero varchar)
RETURNS void
LANGUAGE sql
AS $$
    SELECT pg_advisory_xact_lock(hashtext('inv.compra'), hashtext(p_proveedor_id || ':' || upper(p_numero)))
$$;

-- Con el candado del par ya tomado: 51708 si otro gasto manual vigente tiene el par; 51709 si una compra vigente lo
-- tiene. p_egreso_id: el gasto que se edita (no choca consigo mismo).
CREATE FUNCTION egr.fn_documento_par_verificar(p_proveedor_id integer, p_proveedor_nombre varchar, p_numero varchar,
                                               p_egreso_id integer)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    IF EXISTS (SELECT 1 FROM egr.egreso e
               WHERE e.origen = 'MANUAL' AND e.estado = 'VIGENTE' AND e.proveedor_id = p_proveedor_id
                 AND upper(e.numero_documento) = upper(p_numero) AND e.egreso_id IS DISTINCT FROM p_egreso_id) THEN
        PERFORM cfg.fn_error('51708', 'Ya hay un gasto vigente de ' || p_proveedor_nombre || ' con el documento '
            || p_numero || '.');
    END IF;
    IF EXISTS (SELECT 1 FROM inv.compra c
               WHERE c.proveedor_id = p_proveedor_id AND upper(c.numero_factura) = upper(p_numero)
                 AND c.estado = 'VIGENTE') THEN
        PERFORM cfg.fn_error('51709', 'Ya hay una compra vigente de ' || p_proveedor_nombre || ' con la factura '
            || p_numero || ': ese documento ya está registrado como compra.');
    END IF;
END
$$;

-- Foto del egreso para la bitácora (sin el archivo: solo el id del comprobante vigente).
CREATE FUNCTION egr.fn_egreso_json(p_id integer)
RETURNS jsonb
LANGUAGE sql
STABLE
AS $$
    SELECT jsonb_build_object(
               'sucursalId', e.sucursal_id, 'origen', e.origen, 'origenId', e.origen_id,
               'categoriaGastoId', e.categoria_gasto_id, 'fecha', e.fecha, 'proveedorId', e.proveedor_id,
               'numeroDocumento', e.numero_documento, 'descripcion', e.descripcion, 'monto', e.monto,
               'estado', e.estado, 'motivoAnulacion', e.motivo_anulacion,
               'comprobanteId', (SELECT c.egreso_comprobante_id FROM egr.egreso_comprobante c
                                 WHERE c.egreso_id = e.egreso_id AND c.vigente))
    FROM egr.egreso e
    WHERE e.egreso_id = p_id
$$;

-- Validación de los datos del gasto (sin bloqueos). Devuelve el número limpio (NULL si no viene).
CREATE FUNCTION egr.fn_gasto_validar(p_categoria_gasto_id integer, p_fecha date, p_monto numeric, p_proveedor_id integer,
                                     p_numero_documento varchar, p_descripcion varchar)
RETURNS varchar
LANGUAGE plpgsql
STABLE
AS $$
DECLARE
    v_numero varchar := nullif(btrim(coalesce(p_numero_documento, '')), '');
BEGIN
    IF p_categoria_gasto_id IS NULL THEN
        PERFORM cfg.fn_error('51701', 'Elija la categoría del gasto.');
    END IF;
    IF p_fecha IS NULL THEN
        PERFORM cfg.fn_error('51703', 'Indique la fecha del gasto.');
    END IF;
    IF p_fecha > cfg.fn_ahora()::date THEN
        PERFORM cfg.fn_error('51703', 'La fecha del gasto no puede ser futura.');
    END IF;
    IF p_monto IS NULL OR p_monto <= 0 OR p_monto <> round(p_monto, 2) OR p_monto > 99999999.99 THEN
        PERFORM cfg.fn_error('51704', 'El monto debe ser mayor que 0, con hasta 2 decimales y hasta 99999999.99.');
    END IF;
    IF nullif(btrim(coalesce(p_descripcion, '')), '') IS NULL OR length(btrim(p_descripcion)) > 500 THEN
        PERFORM cfg.fn_error('51705', 'Escriba la descripción del gasto (hasta 500 caracteres).');
    END IF;
    IF v_numero IS NOT NULL AND length(v_numero) > 30 THEN
        PERFORM cfg.fn_error('51706', 'El número de documento admite hasta 30 caracteres.');
    END IF;
    IF v_numero IS NOT NULL AND p_proveedor_id IS NULL THEN
        PERFORM cfg.fn_error('51706', 'Para registrar el número de documento, elija el proveedor.');
    END IF;
    RETURN v_numero;
END
$$;

-- Categoría FOR SHARE: existe, activa y no es de sistema.
CREATE FUNCTION egr.fn_gasto_categoria_verificar(p_categoria_gasto_id integer)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_c cat.categoria_gasto;
BEGIN
    SELECT * INTO v_c FROM cat.categoria_gasto g WHERE g.categoria_gasto_id = p_categoria_gasto_id FOR SHARE;
    IF NOT FOUND OR NOT v_c.activo THEN
        PERFORM cfg.fn_error('51701', 'La categoría de gasto no existe o está inactiva.');
    END IF;
    IF v_c.es_sistema THEN
        PERFORM cfg.fn_error('51702', 'La categoría "' || v_c.nombre || '" es del sistema: no se usa en gastos manuales.');
    END IF;
END
$$;

-- Proveedor FOR SHARE: existe y está activo. Devuelve su nombre.
CREATE FUNCTION egr.fn_gasto_proveedor_verificar(p_proveedor_id integer)
RETURNS varchar
LANGUAGE plpgsql
AS $$
DECLARE
    v_p cat.proveedor;
BEGIN
    SELECT * INTO v_p FROM cat.proveedor p WHERE p.proveedor_id = p_proveedor_id FOR SHARE;
    IF NOT FOUND OR NOT v_p.activo THEN
        PERFORM cfg.fn_error('51707', 'El proveedor no existe o está inactivo.');
    END IF;
    RETURN v_p.nombre;
END
$$;

-- Valida los metadatos de un comprobante (la API ya validó el contenido del archivo).
CREATE FUNCTION egr.fn_comprobante_validar(p_nombre_archivo varchar, p_tipo_mime varchar, p_tamano_bytes integer,
                                           p_clave varchar)
RETURNS void
LANGUAGE plpgsql
IMMUTABLE
AS $$
BEGIN
    IF nullif(btrim(coalesce(p_nombre_archivo, '')), '') IS NULL OR length(p_nombre_archivo) > 255
       OR p_tipo_mime IS NULL OR p_tipo_mime NOT IN ('application/pdf', 'image/jpeg', 'image/png')
       OR nullif(btrim(coalesce(p_clave, '')), '') IS NULL THEN
        PERFORM cfg.fn_error('51716', 'El comprobante debe ser un archivo PDF, JPG o PNG.');
    END IF;
    IF p_tamano_bytes IS NULL OR p_tamano_bytes < 1 OR p_tamano_bytes > 10485760 THEN
        PERFORM cfg.fn_error('51716', 'El comprobante no puede estar vacío ni pesar más de 10 MB.');
    END IF;
END
$$;

-- ---------- EGR-01 · CREAR ----------
-- El comprobante es opcional: si viene, la API ya guardó el archivo con p_clave.
CREATE FUNCTION egr.fn_gasto_registrar(
    p_sucursal_id         integer,
    p_categoria_gasto_id  integer,
    p_fecha               date,
    p_monto               numeric,
    p_proveedor_id        integer,
    p_numero_documento    varchar,
    p_descripcion         varchar,
    p_comprobante_nombre  varchar,
    p_comprobante_tipo    varchar,
    p_comprobante_tamano  integer,
    p_comprobante_clave   varchar,
    p_usuario_accion_id   integer,
    p_direccion_ip        varchar
)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_numero    varchar;
    v_proveedor varchar;
    v_id        integer;
BEGIN
    v_numero := egr.fn_gasto_validar(p_categoria_gasto_id, p_fecha, p_monto, p_proveedor_id, p_numero_documento,
                                     p_descripcion);
    IF p_comprobante_clave IS NOT NULL THEN
        PERFORM egr.fn_comprobante_validar(p_comprobante_nombre, p_comprobante_tipo, p_comprobante_tamano,
                                           p_comprobante_clave);
    END IF;

    -- 1) Mes del gasto abierto; 2) sucursal activa
    PERFORM cfg.fn_periodo_verificar_abierto(p_fecha);
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);

    -- Categoría y proveedor FOR SHARE
    PERFORM egr.fn_gasto_categoria_verificar(p_categoria_gasto_id);
    IF p_proveedor_id IS NOT NULL THEN
        v_proveedor := egr.fn_gasto_proveedor_verificar(p_proveedor_id);
    END IF;

    -- 8) Candado del par y sin otro gasto ni compra vigentes con él
    IF p_proveedor_id IS NOT NULL AND v_numero IS NOT NULL THEN
        PERFORM egr.fn_documento_par_bloquear(p_proveedor_id, v_numero);
        PERFORM egr.fn_documento_par_verificar(p_proveedor_id, v_proveedor, v_numero, NULL);
    END IF;

    INSERT INTO egr.egreso (sucursal_id, origen, origen_id, categoria_gasto_id, fecha, proveedor_id, numero_documento,
                            descripcion, monto, usuario_creacion_id)
    VALUES (p_sucursal_id, 'MANUAL', NULL, p_categoria_gasto_id, p_fecha, p_proveedor_id, v_numero, btrim(p_descripcion),
            p_monto, p_usuario_accion_id)
    RETURNING egreso_id INTO v_id;

    IF p_comprobante_clave IS NOT NULL THEN
        INSERT INTO egr.egreso_comprobante (egreso_id, nombre_archivo, tipo_mime, tamano_bytes, clave, usuario_creacion_id)
        VALUES (v_id, btrim(p_comprobante_nombre), p_comprobante_tipo, p_comprobante_tamano, p_comprobante_clave,
                p_usuario_accion_id);
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'EGR-01', 'CREAR', 'egr.egreso', v_id,
        jsonb_build_object('antes', NULL, 'despues', egr.fn_egreso_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- Lee el gasto manual de la sucursal (sin bloquear): 51710 si no existe en ella, 51711 si no es manual.
CREATE FUNCTION egr.fn_gasto_obtener(p_sucursal_id integer, p_id integer)
RETURNS egr.egreso
LANGUAGE plpgsql
STABLE
AS $$
DECLARE
    v_e egr.egreso;
BEGIN
    SELECT * INTO v_e FROM egr.egreso e WHERE e.egreso_id = p_id AND e.sucursal_id = p_sucursal_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51710', 'El gasto no existe en esta sucursal.', 'NO_ENCONTRADO');
    END IF;
    IF v_e.origen <> 'MANUAL' THEN
        PERFORM cfg.fn_error('51711', 'Solo los gastos manuales se editan o se anulan en Gastos; este egreso se maneja '
            || 'desde su origen (compra, factura o consumo).');
    END IF;
    RETURN v_e;
END
$$;

-- ---------- EGR-01 · EDITAR ----------
-- Si solo cambia la descripción, no se mira el mes (se permite en un mes cerrado). Categoría, proveedor y número
-- exigen el mes del gasto abierto. Fecha y monto, además, que el gasto sea del mes en curso y que la fecha nueva
-- también lo sea. Sin cambios: no hace nada ni registra bitácora.
CREATE FUNCTION egr.fn_gasto_editar(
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

-- ---------- EGR-01 · ANULAR ----------
CREATE FUNCTION egr.fn_gasto_anular(p_sucursal_id integer, p_id integer, p_motivo varchar, p_usuario_accion_id integer,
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

-- ---------- EGR-01 · comprobante (EDITAR) ----------
-- Agrega o reemplaza el comprobante vigente; el anterior queda en el historial. Se permite aunque el mes esté
-- cerrado (§4.2); no en un gasto anulado. Bitácora EGR-01 EDITAR con cambio = COMPROBANTE.
CREATE FUNCTION egr.fn_gasto_comprobante_guardar(p_sucursal_id integer, p_id integer, p_nombre_archivo varchar,
                                                 p_tipo_mime varchar, p_tamano_bytes integer, p_clave varchar,
                                                 p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_e        egr.egreso;
    v_estado   varchar;
    v_anterior integer;
    v_nuevo    integer;
BEGIN
    v_e := egr.fn_gasto_obtener(p_sucursal_id, p_id);
    PERFORM egr.fn_comprobante_validar(p_nombre_archivo, p_tipo_mime, p_tamano_bytes, p_clave);
    IF v_e.estado = 'ANULADO' THEN
        PERFORM cfg.fn_error('51712', 'El gasto está anulado: no se modifica.');
    END IF;

    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);
    SELECT e.estado INTO v_estado FROM egr.egreso e WHERE e.egreso_id = p_id FOR UPDATE;
    IF v_estado = 'ANULADO' THEN
        PERFORM cfg.fn_error('51712', 'El gasto está anulado: no se modifica.');
    END IF;

    UPDATE egr.egreso_comprobante
       SET vigente = false, fecha_reemplazo = cfg.fn_ahora(), usuario_reemplazo_id = p_usuario_accion_id
     WHERE egreso_id = p_id AND vigente
    RETURNING egreso_comprobante_id INTO v_anterior;

    INSERT INTO egr.egreso_comprobante (egreso_id, nombre_archivo, tipo_mime, tamano_bytes, clave, usuario_creacion_id)
    VALUES (p_id, btrim(p_nombre_archivo), p_tipo_mime, p_tamano_bytes, p_clave, p_usuario_accion_id)
    RETURNING egreso_comprobante_id INTO v_nuevo;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'EGR-01', 'EDITAR', 'egr.egreso', p_id,
        jsonb_build_object('cambio', 'COMPROBANTE', 'antes', jsonb_build_object('comprobanteId', v_anterior),
                           'despues', jsonb_build_object('comprobanteId', v_nuevo)), p_direccion_ip);
    RETURN v_nuevo;
END
$$;

-- Comprobantes de un gasto de la sucursal (vigente primero, luego los reemplazados, del más nuevo al más viejo).
CREATE FUNCTION egr.fn_gasto_comprobantes(p_sucursal_id integer, p_id integer)
RETURNS TABLE (
    egreso_comprobante_id integer,
    nombre_archivo        varchar,
    tipo_mime             varchar,
    tamano_bytes          integer,
    vigente               boolean,
    fecha_creacion        timestamp,
    usuario_nombre        varchar,
    fecha_reemplazo       timestamp,
    usuario_reemplazo     varchar
)
LANGUAGE sql
STABLE
AS $$
    SELECT c.egreso_comprobante_id, c.nombre_archivo, c.tipo_mime, c.tamano_bytes, c.vigente,
           c.fecha_creacion::timestamp, u.nombre_completo, c.fecha_reemplazo::timestamp, ur.nombre_completo
    FROM egr.egreso_comprobante c
    JOIN egr.egreso e ON e.egreso_id = c.egreso_id AND e.sucursal_id = p_sucursal_id
    JOIN seg.usuario u ON u.usuario_id = c.usuario_creacion_id
    LEFT JOIN seg.usuario ur ON ur.usuario_id = c.usuario_reemplazo_id
    WHERE c.egreso_id = p_id
    ORDER BY c.vigente DESC, c.egreso_comprobante_id DESC
$$;

-- EGR-01 · VER: abre un comprobante (vigente o reemplazado) de un gasto de la sucursal. p_accion VER | DESCARGAR,
-- registrada en la bitácora (como los adjuntos clínicos). Devuelve la clave, el nombre y el tipo; sin filas si
-- no existe en la sucursal.
CREATE FUNCTION egr.fn_gasto_comprobante_abrir(p_sucursal_id integer, p_comprobante_id integer, p_accion varchar,
                                               p_usuario_accion_id integer, p_direccion_ip varchar)
RETURNS TABLE (clave varchar, nombre_archivo varchar, tipo_mime varchar)
LANGUAGE plpgsql
AS $$
DECLARE
    v_c record;
BEGIN
    IF p_accion NOT IN ('VER', 'DESCARGAR') THEN
        RAISE EXCEPTION 'egr.fn_gasto_comprobante_abrir: acción no válida.';
    END IF;
    SELECT c.egreso_comprobante_id, c.egreso_id, c.clave, c.nombre_archivo, c.tipo_mime INTO v_c
    FROM egr.egreso_comprobante c
    JOIN egr.egreso e ON e.egreso_id = c.egreso_id AND e.sucursal_id = p_sucursal_id
    WHERE c.egreso_comprobante_id = p_comprobante_id;
    IF NOT FOUND THEN
        PERFORM cfg.fn_error('51717', 'El comprobante no existe en esta sucursal.', 'NO_ENCONTRADO');
    END IF;
    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'EGR-01', p_accion, 'egr.egreso_comprobante',
        v_c.egreso_comprobante_id, jsonb_build_object('egresoId', v_c.egreso_id), p_direccion_ip);
    RETURN QUERY SELECT v_c.clave, v_c.nombre_archivo, v_c.tipo_mime;
END
$$;

-- ---------- EGR-01 · listado de los cuatro orígenes ----------
-- Referencia legible del origen: "Compra · Fact. N", "Factura N", "Consumo N.º 15"; NULL en el manual.
CREATE FUNCTION egr.fn_egreso_origen_referencia(p_origen varchar, p_origen_id integer)
RETURNS varchar
LANGUAGE sql
STABLE
AS $$
    SELECT CASE p_origen
               WHEN 'COMPRA' THEN (SELECT 'Compra · Fact. ' || c.numero_factura FROM inv.compra c WHERE c.compra_id = p_origen_id)
               WHEN 'DOCUMENTO' THEN (SELECT fac.fn_documento_nombre(d.tipo, d.numero_documento)
                                      FROM fac.documento d WHERE d.documento_id = p_origen_id)
               WHEN 'CONSUMO' THEN 'Consumo N.º ' || p_origen_id
           END
$$;

-- De la sucursal (con p_id, uno solo si es de ella), por fecha descendente. p_origen MANUAL | COMPRA | DOCUMENTO |
-- CONSUMO | NULL; p_estado VIGENTE | ANULADO | NULL; p_texto busca en la descripción y el número de documento.
-- editable_fecha_monto: manual vigente del mes en curso con el mes abierto; mes_cerrado: el mes del egreso.
CREATE FUNCTION egr.fn_egreso_listar(p_sucursal_id integer, p_desde date, p_hasta date, p_origen varchar,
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
    SELECT e.egreso_id, e.origen, e.origen_id, egr.fn_egreso_origen_referencia(e.origen, e.origen_id),
           e.categoria_gasto_id, g.nombre, e.fecha, e.proveedor_id, p.nombre, e.numero_documento, e.descripcion,
           e.monto, e.estado, e.motivo_anulacion, e.fecha_anulacion::timestamp, ua.nombre_completo, u.nombre_completo,
           e.fecha_creacion::timestamp, e.fecha_modificacion::timestamp, um.nombre_completo,
           cv.egreso_comprobante_id, cv.nombre_archivo, cv.tipo_mime,
           (SELECT count(*) FROM egr.egreso_comprobante x WHERE x.egreso_id = e.egreso_id),
           egr.fn_mes_cerrado(e.fecha),
           (e.origen = 'MANUAL' AND e.estado = 'VIGENTE'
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

-- ---------- INV-02: la compra también choca con un gasto manual vigente (decisión 6 del usuario) ----------
-- Igual que V033, con un paso más después del candado del par: 51708 si un gasto manual vigente tiene ese
-- proveedor y número.
CREATE OR REPLACE FUNCTION inv.fn_compra_registrar(
    p_sucursal_id       integer,
    p_proveedor_id      integer,
    p_numero_factura    varchar,
    p_fecha             date,
    p_lineas            jsonb,
    p_usuario_accion_id integer,
    p_direccion_ip      varchar
)
RETURNS integer
LANGUAGE plpgsql
AS $$
DECLARE
    v_hoy         date := cfg.fn_ahora()::date;
    v_factura     varchar := nullif(btrim(p_numero_factura), '');
    v_articulos   integer[] := '{}';
    v_cantidades  integer[] := '{}';
    v_totales     numeric[] := '{}';
    v_linea       jsonb;
    v_valor       numeric;
    v_total_linea numeric;
    v_articulo_id integer;
    v_n           integer := 0;
    v_prefijo     text;
    v_proveedor   cat.proveedor;
    v_a           cat.articulo;
    v_existencia  integer;
    v_costo_nuevo numeric;
    v_costo_linea numeric;
    v_total       numeric := 0;
    v_id          integer;
    i             integer;
BEGIN
    -- Validaciones sin bloqueos
    IF p_proveedor_id IS NULL THEN
        PERFORM cfg.fn_error('51516', 'Elija el proveedor.');
    END IF;
    IF v_factura IS NULL OR length(v_factura) > 30 THEN
        PERFORM cfg.fn_error('51517', 'Escriba el número de factura del proveedor (hasta 30 caracteres).');
    END IF;
    IF p_fecha IS NULL THEN
        PERFORM cfg.fn_error('51518', 'Indique la fecha de la factura.');
    END IF;
    IF p_fecha > v_hoy THEN
        PERFORM cfg.fn_error('51518', 'La fecha de la factura no puede ser futura.');
    END IF;
    IF p_lineas IS NULL OR jsonb_typeof(p_lineas) <> 'array' OR jsonb_array_length(p_lineas) = 0 THEN
        PERFORM cfg.fn_error('51519', 'La compra debe tener al menos un artículo.');
    END IF;
    IF jsonb_array_length(p_lineas) > 500 THEN
        PERFORM cfg.fn_error('51523', 'Una compra admite hasta 500 artículos.');
    END IF;

    FOR v_linea IN SELECT value FROM jsonb_array_elements(p_lineas) LOOP
        v_n := v_n + 1;
        v_prefijo := 'Línea ' || v_n || ': ';
        IF jsonb_typeof(v_linea) <> 'object' THEN
            PERFORM cfg.fn_error('51519', v_prefijo || 'formato no válido.');
        END IF;
        BEGIN
            v_articulo_id := nullif(btrim(v_linea ->> 'articulo_id'), '')::integer;
        EXCEPTION WHEN invalid_text_representation OR numeric_value_out_of_range THEN
            v_articulo_id := NULL;
        END;
        IF v_articulo_id IS NULL THEN
            PERFORM cfg.fn_error('51508', v_prefijo || 'elija el artículo.');
        END IF;
        IF v_articulo_id = ANY (v_articulos) THEN
            PERFORM cfg.fn_error('51522', v_prefijo || 'el artículo ya está en otra línea de la compra.');
        END IF;
        BEGIN
            v_valor := nullif(btrim(v_linea ->> 'cantidad'), '')::numeric;
        EXCEPTION WHEN invalid_text_representation THEN
            v_valor := NULL;
        END;
        IF v_valor IS NULL OR v_valor <> trunc(v_valor) OR v_valor < 1 OR v_valor > 999999 THEN
            PERFORM cfg.fn_error('51520', v_prefijo || 'la cantidad debe ser un número entero de 1 a 999999.');
        END IF;
        BEGIN
            v_total_linea := nullif(btrim(v_linea ->> 'total'), '')::numeric;
        EXCEPTION WHEN invalid_text_representation THEN
            v_total_linea := NULL;
        END;
        IF v_total_linea IS NULL OR v_total_linea < 0 OR v_total_linea <> round(v_total_linea, 2)
           OR v_total_linea > 99999999.99 THEN
            PERFORM cfg.fn_error('51521', v_prefijo || 'el total de la línea debe ser un monto de 0 o más, con hasta '
                || '2 decimales y hasta 99999999.99.');
        END IF;
        v_articulos := v_articulos || v_articulo_id;
        v_cantidades := v_cantidades || v_valor::integer;
        v_totales := v_totales || v_total_linea;
        v_total := v_total + v_total_linea;
    END LOOP;

    -- 1) Mes abierto: el de la factura y el de hoy (los movimientos llevan la hora de registro)
    PERFORM cfg.fn_periodo_verificar_abierto(p_fecha);
    IF date_trunc('month', p_fecha) <> date_trunc('month', v_hoy) THEN
        PERFORM cfg.fn_periodo_verificar_abierto(v_hoy);
    END IF;

    -- 2) Sucursal activa y proveedor activo (FOR SHARE: no se desactiva mientras tanto)
    PERFORM cfg.fn_sucursal_verificar_activa(p_sucursal_id);
    SELECT * INTO v_proveedor FROM cat.proveedor p WHERE p.proveedor_id = p_proveedor_id FOR SHARE;
    IF NOT FOUND OR NOT v_proveedor.activo THEN
        PERFORM cfg.fn_error('51516', 'El proveedor no existe o está inactivo.');
    END IF;

    -- 8) Proveedor + factura: candado del par, y luego no debe haber otra compra vigente ni un gasto manual
    --    vigente con él (Fase 7)
    PERFORM pg_advisory_xact_lock(hashtext('inv.compra'), hashtext(p_proveedor_id || ':' || upper(v_factura)));
    IF EXISTS (SELECT 1 FROM inv.compra c
               WHERE c.proveedor_id = p_proveedor_id AND upper(c.numero_factura) = upper(v_factura)
                 AND c.estado = 'VIGENTE') THEN
        PERFORM cfg.fn_error('51524', 'Ya hay una compra vigente de ' || v_proveedor.nombre || ' con la factura '
            || v_factura || '.');
    END IF;
    IF EXISTS (SELECT 1 FROM egr.egreso e
               WHERE e.origen = 'MANUAL' AND e.estado = 'VIGENTE' AND e.proveedor_id = p_proveedor_id
                 AND upper(e.numero_documento) = upper(v_factura)) THEN
        PERFORM cfg.fn_error('51708', 'Ya hay un gasto vigente de ' || v_proveedor.nombre || ' con el documento '
            || v_factura || ': esa factura ya está registrada como gasto.');
    END IF;

    -- 9) Artículos FOR NO KEY UPDATE (la compra cambia su costo global; ninguna otra operación mueve su
    --    existencia en ninguna sucursal mientras tanto) y existencias de la sucursal FOR UPDATE
    PERFORM 1 FROM cat.articulo a WHERE a.articulo_id = ANY (v_articulos) ORDER BY a.articulo_id FOR NO KEY UPDATE;
    FOR i IN 1 .. cardinality(v_articulos) LOOP
        SELECT * INTO v_a FROM cat.articulo a WHERE a.articulo_id = v_articulos[i];
        IF NOT FOUND OR NOT v_a.activo THEN
            PERFORM cfg.fn_error('51508', 'Línea ' || i || ': el artículo no existe o está inactivo.');
        END IF;
        IF NOT v_a.controla_inventario THEN
            PERFORM cfg.fn_error('51509', 'Línea ' || i || ': ' || v_a.nombre || ' no controla inventario.');
        END IF;
    END LOOP;
    PERFORM inv.fn_existencias_bloquear(p_sucursal_id, v_articulos);

    INSERT INTO inv.compra (sucursal_id, proveedor_id, numero_factura, fecha, total, usuario_creacion_id)
    VALUES (p_sucursal_id, p_proveedor_id, v_factura, p_fecha, v_total, p_usuario_accion_id)
    RETURNING compra_id INTO v_id;

    FOR i IN 1 .. cardinality(v_articulos) LOOP
        SELECT * INTO v_a FROM cat.articulo a WHERE a.articulo_id = v_articulos[i];
        SELECT coalesce(sum(e.cantidad), 0) INTO v_existencia FROM inv.existencia e WHERE e.articulo_id = v_articulos[i];
        v_costo_linea := round(v_totales[i] / v_cantidades[i], 6);
        v_costo_nuevo := inv.fn_costo_promedio_calcular(v_existencia, v_a.costo_promedio, v_cantidades[i], v_totales[i]);

        INSERT INTO inv.compra_linea (compra_id, orden, articulo_id, cantidad, total, costo_unitario,
                                      costo_promedio_anterior, costo_promedio_nuevo)
        VALUES (v_id, i, v_articulos[i], v_cantidades[i], v_totales[i], v_costo_linea, v_a.costo_promedio, v_costo_nuevo);
        PERFORM inv.fn_movimiento_aplicar(p_sucursal_id, v_articulos[i], 'COMPRA', v_cantidades[i], v_costo_linea,
                                          'inv.compra', v_id, p_usuario_accion_id);
        UPDATE cat.articulo SET costo_promedio = v_costo_nuevo WHERE articulo_id = v_articulos[i];
    END LOOP;

    -- 10) Egreso "Compras de insumos" con la fecha de la factura (sin egreso si el total es 0)
    IF v_total > 0 THEN
        INSERT INTO egr.egreso (sucursal_id, origen, origen_id, categoria_gasto_id, fecha, proveedor_id, numero_documento,
                                descripcion, monto, usuario_creacion_id)
        VALUES (p_sucursal_id, 'COMPRA', v_id,
                (SELECT g.categoria_gasto_id FROM cat.categoria_gasto g WHERE g.codigo = 'COMPRAS'),
                p_fecha, p_proveedor_id, v_factura,
                'Compra · ' || v_proveedor.nombre || ' · Fact. ' || v_factura, v_total, p_usuario_accion_id);
    END IF;

    PERFORM seg.fn_bitacora_registrar(p_usuario_accion_id, 'INV-02', 'CREAR', 'inv.compra', v_id,
        jsonb_build_object('antes', NULL, 'despues', inv.fn_compra_json(v_id)), p_direccion_ip);
    RETURN v_id;
END
$$;

-- ---------- Pantalla construida en la Fase 7 ----------
UPDATE seg.pantalla SET habilitada = true WHERE codigo = 'EGR-01';
