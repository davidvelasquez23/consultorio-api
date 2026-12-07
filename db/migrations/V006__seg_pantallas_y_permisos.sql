-- V006: módulos, pantallas, acciones aplicables por pantalla y permisos por rol (SEG-04).
-- Decisiones de la Fase 2 (docs/progreso.md):
--   F2-1 el rol es_sistema tiene siempre todos los permisos (implícitos, no se guardan);
--   F2-2 los demás roles empiezan sin permisos;
--   F2-5 acciones por pantalla (docs/database.md §11).
-- SEG-01 (login) y SEG-05 (cambio de contraseña) no están en la matriz: las usa todo usuario.
-- IMP-01 a IMP-04 y FAC-02 usan el permiso de su pantalla de origen.

-- ---------------------------------------------------------------------------
-- Módulos del menú
-- ---------------------------------------------------------------------------
CREATE TABLE seg.modulo (
    modulo_id integer     GENERATED ALWAYS AS IDENTITY,
    codigo    varchar(3)  NOT NULL,
    nombre    varchar(60) NOT NULL,
    orden     integer     NOT NULL,
    CONSTRAINT pk_modulo PRIMARY KEY (modulo_id),
    CONSTRAINT uq_modulo_codigo UNIQUE (codigo),
    CONSTRAINT ck_modulo_codigo CHECK (codigo ~ '^[a-z]{3}$')
);

INSERT INTO seg.modulo (codigo, nombre, orden) VALUES
    ('dsh', 'Dashboard', 10),
    ('pac', 'Pacientes y agenda', 20),
    ('cli', 'Expediente clínico', 30),
    ('fac', 'Facturación y caja', 40),
    ('inv', 'Inventario', 50),
    ('egr', 'Egresos', 60),
    ('rep', 'Reportes', 70),
    ('mnt', 'Mantenimientos', 80),
    ('cfg', 'Configuración', 90),
    ('seg', 'Seguridad', 100);

-- ---------------------------------------------------------------------------
-- Pantallas
-- ---------------------------------------------------------------------------
-- habilitada: la pantalla ya está construida. El menú solo muestra las habilitadas;
-- cada fase habilita las suyas en su migración.
CREATE TABLE seg.pantalla (
    pantalla_id integer      GENERATED ALWAYS AS IDENTITY,
    codigo      varchar(10)  NOT NULL,
    modulo_id   integer      NOT NULL,
    nombre      varchar(80)  NOT NULL,
    ruta        varchar(60)  NOT NULL,
    orden       integer      NOT NULL,
    habilitada  boolean      NOT NULL DEFAULT false,
    CONSTRAINT pk_pantalla PRIMARY KEY (pantalla_id),
    CONSTRAINT uq_pantalla_codigo UNIQUE (codigo),
    CONSTRAINT fk_pantalla_modulo_id FOREIGN KEY (modulo_id) REFERENCES seg.modulo (modulo_id),
    CONSTRAINT ck_pantalla_codigo CHECK (codigo ~ '^[A-Z]{3}-[0-9]{2}$')
);

CREATE INDEX ix_pantalla_modulo_id ON seg.pantalla (modulo_id);

INSERT INTO seg.pantalla (codigo, modulo_id, nombre, ruta, orden, habilitada)
SELECT p.codigo, m.modulo_id, p.nombre, '/' || m.codigo || '/' || p.codigo, p.orden, p.habilitada
FROM (VALUES
    ('SEG-02', 'seg', 'Usuarios', 1, true),
    ('SEG-03', 'seg', 'Roles', 2, true),
    ('SEG-04', 'seg', 'Permisos', 3, true),
    ('SEG-06', 'seg', 'Bitácora', 4, true),
    ('CFG-01', 'cfg', 'Datos del consultorio', 1, false),
    ('CFG-02', 'cfg', 'Parámetros SAR (CAI)', 2, false),
    ('CFG-03', 'cfg', 'Tipos de documento', 3, false),
    ('CFG-04', 'cfg', 'Parámetros generales', 4, false),
    ('CFG-05', 'cfg', 'Cierre de mes', 5, false),
    ('MNT-01', 'mnt', 'Médicos', 1, false),
    ('MNT-02', 'mnt', 'Servicios', 2, false),
    ('MNT-03', 'mnt', 'Artículos', 3, false),
    ('MNT-04', 'mnt', 'Categorías de artículos', 4, false),
    ('MNT-05', 'mnt', 'Impuestos', 5, false),
    ('MNT-06', 'mnt', 'Formas de pago', 6, false),
    ('MNT-07', 'mnt', 'Categorías de gasto', 7, false),
    ('MNT-08', 'mnt', 'Proveedores', 8, false),
    ('PAC-01', 'pac', 'Pacientes', 1, false),
    ('PAC-02', 'pac', 'Agenda', 2, false),
    ('CLI-01', 'cli', 'Antecedentes', 1, false),
    ('CLI-02', 'cli', 'Atención', 2, false),
    ('CLI-03', 'cli', 'Recetas', 3, false),
    ('CLI-04', 'cli', 'Adjuntos', 4, false),
    ('CLI-05', 'cli', 'Historial', 5, false),
    ('INV-01', 'inv', 'Existencias', 1, false),
    ('INV-02', 'inv', 'Compras', 2, false),
    ('INV-03', 'inv', 'Ajustes', 3, false),
    ('INV-04', 'inv', 'Kárdex', 4, false),
    ('INV-05', 'inv', 'Alertas', 5, false),
    ('FAC-01', 'fac', 'Facturación', 1, false),
    ('FAC-03', 'fac', 'Consulta y reimpresión', 2, false),
    ('FAC-04', 'fac', 'Anulación', 3, false),
    ('FAC-05', 'fac', 'Caja', 4, false),
    ('EGR-01', 'egr', 'Gastos', 1, false),
    ('EGR-02', 'egr', 'Consumo interno', 2, false),
    ('REP-01', 'rep', 'Ingresos', 1, false),
    ('REP-02', 'rep', 'Egresos', 2, false),
    ('REP-03', 'rep', 'Utilidad (flujo de efectivo)', 3, false),
    ('REP-04', 'rep', 'Reporte para el contador', 4, false),
    ('REP-05', 'rep', 'Recibos internos', 5, false),
    ('REP-06', 'rep', 'Historial financiero', 6, false),
    ('REP-07', 'rep', 'Existencias valorizadas', 7, false),
    ('REP-08', 'rep', 'Movimientos de inventario', 8, false),
    ('REP-09', 'rep', 'Consumo interno', 9, false),
    ('REP-10', 'rep', 'Artículos más vendidos', 10, false),
    ('DSH-01', 'dsh', 'Dashboard', 1, false)
) AS p (codigo, modulo, nombre, orden, habilitada)
JOIN seg.modulo m ON m.codigo = p.modulo;

-- ---------------------------------------------------------------------------
-- Acciones aplicables por pantalla (F2-5)
-- ---------------------------------------------------------------------------
CREATE TABLE seg.pantalla_accion (
    pantalla_id integer     NOT NULL,
    accion      varchar(10) NOT NULL,
    CONSTRAINT pk_pantalla_accion PRIMARY KEY (pantalla_id, accion),
    CONSTRAINT fk_pantalla_accion_pantalla_id FOREIGN KEY (pantalla_id) REFERENCES seg.pantalla (pantalla_id),
    CONSTRAINT ck_pantalla_accion_accion CHECK (accion IN ('VER', 'CREAR', 'EDITAR', 'ANULAR', 'IMPRIMIR', 'RECIBO', 'SIN_STOCK'))
);

INSERT INTO seg.pantalla_accion (pantalla_id, accion)
SELECT p.pantalla_id, a.accion
FROM (VALUES
    ('SEG-02', 'VER,CREAR,EDITAR'),
    ('SEG-03', 'VER,CREAR,EDITAR'),
    ('SEG-04', 'VER,EDITAR'),
    ('SEG-06', 'VER'),
    ('CFG-01', 'VER,EDITAR'),
    ('CFG-02', 'VER,CREAR,EDITAR'),
    ('CFG-03', 'VER,EDITAR'),
    ('CFG-04', 'VER,EDITAR'),
    ('CFG-05', 'VER,EDITAR,ANULAR'),
    ('MNT-01', 'VER,CREAR,EDITAR'),
    ('MNT-02', 'VER,CREAR,EDITAR'),
    ('MNT-03', 'VER,CREAR,EDITAR'),
    ('MNT-04', 'VER,CREAR,EDITAR'),
    ('MNT-05', 'VER,EDITAR'),
    ('MNT-06', 'VER,CREAR,EDITAR'),
    ('MNT-07', 'VER,CREAR,EDITAR'),
    ('MNT-08', 'VER,CREAR,EDITAR'),
    ('PAC-01', 'VER,CREAR,EDITAR'),
    ('PAC-02', 'VER,CREAR,EDITAR'),
    ('CLI-01', 'VER,CREAR,EDITAR'),
    ('CLI-02', 'VER,CREAR,EDITAR,ANULAR,IMPRIMIR'),
    ('CLI-03', 'VER,CREAR,ANULAR,IMPRIMIR'),
    ('CLI-04', 'VER,CREAR,ANULAR'),
    ('CLI-05', 'VER,IMPRIMIR'),
    ('INV-01', 'VER'),
    ('INV-02', 'VER,CREAR,ANULAR'),
    ('INV-03', 'VER,CREAR,IMPRIMIR'),
    ('INV-04', 'VER,IMPRIMIR'),
    ('INV-05', 'VER'),
    ('FAC-01', 'VER,CREAR,RECIBO,SIN_STOCK'),
    ('FAC-03', 'VER,IMPRIMIR'),
    ('FAC-04', 'VER,ANULAR'),
    ('FAC-05', 'VER,CREAR,EDITAR,ANULAR,IMPRIMIR'),
    ('EGR-01', 'VER,CREAR,EDITAR,ANULAR'),
    ('EGR-02', 'VER,CREAR,ANULAR'),
    ('REP-01', 'VER,IMPRIMIR'),
    ('REP-02', 'VER,IMPRIMIR'),
    ('REP-03', 'VER,IMPRIMIR'),
    ('REP-04', 'VER,IMPRIMIR'),
    ('REP-05', 'VER,IMPRIMIR'),
    ('REP-06', 'VER,IMPRIMIR'),
    ('REP-07', 'VER,IMPRIMIR'),
    ('REP-08', 'VER,IMPRIMIR'),
    ('REP-09', 'VER,IMPRIMIR'),
    ('REP-10', 'VER,IMPRIMIR'),
    ('DSH-01', 'VER')
) AS x (codigo, acciones)
JOIN seg.pantalla p ON p.codigo = x.codigo
CROSS JOIN LATERAL unnest(string_to_array(x.acciones, ',')) AS a (accion);

-- ---------------------------------------------------------------------------
-- Permisos por rol. Nada se borra: quitar un permiso pone permitido = false.
-- El rol es_sistema no tiene filas: sus permisos son implícitos (F2-1).
-- ---------------------------------------------------------------------------
CREATE TABLE seg.rol_permiso (
    rol_id                  integer      NOT NULL,
    pantalla_id             integer      NOT NULL,
    accion                  varchar(10)  NOT NULL,
    permitido               boolean      NOT NULL,
    fecha_modificacion      timestamp(0) NOT NULL DEFAULT cfg.fn_ahora(),
    usuario_modificacion_id integer,
    CONSTRAINT pk_rol_permiso PRIMARY KEY (rol_id, pantalla_id, accion),
    CONSTRAINT fk_rol_permiso_rol_id FOREIGN KEY (rol_id) REFERENCES seg.rol (rol_id),
    CONSTRAINT fk_rol_permiso_pantalla_accion FOREIGN KEY (pantalla_id, accion)
        REFERENCES seg.pantalla_accion (pantalla_id, accion),
    CONSTRAINT fk_rol_permiso_usuario_modificacion_id FOREIGN KEY (usuario_modificacion_id)
        REFERENCES seg.usuario (usuario_id)
);

-- ---------------------------------------------------------------------------
-- Bitácora: consulta paginada (SEG-06) por fecha, pantalla y acción
-- (ix_bitacora_fecha e ix_bitacora_usuario_id_fecha ya existen desde V002)
-- ---------------------------------------------------------------------------
CREATE INDEX ix_bitacora_pantalla_codigo_fecha ON seg.bitacora (pantalla_codigo, fecha);
CREATE INDEX ix_bitacora_accion_fecha ON seg.bitacora (accion, fecha);

-- ---------------------------------------------------------------------------
-- seg.fn_permisos_rol: (pantalla, acción) permitidas a un rol.
-- Para el rol es_sistema, todas las aplicables. Rol inactivo o inexistente: ninguna.
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_permisos_rol(p_rol_id integer)
RETURNS TABLE (pantalla_codigo varchar, accion varchar)
LANGUAGE sql
STABLE
AS $$
    SELECT p.codigo, pa.accion
    FROM seg.rol r
    JOIN seg.pantalla_accion pa ON true
    JOIN seg.pantalla p ON p.pantalla_id = pa.pantalla_id
    LEFT JOIN seg.rol_permiso rp
           ON rp.rol_id = r.rol_id AND rp.pantalla_id = pa.pantalla_id AND rp.accion = pa.accion
    WHERE r.rol_id = p_rol_id
      AND r.activo
      AND (r.es_sistema OR coalesce(rp.permitido, false))
$$;

-- seg.fn_permiso_tiene: una sola comprobación, sin caché (ANULAR siempre pasa por aquí).
CREATE FUNCTION seg.fn_permiso_tiene(p_rol_id integer, p_pantalla_codigo varchar, p_accion varchar)
RETURNS boolean
LANGUAGE sql
STABLE
AS $$
    SELECT EXISTS (
        SELECT 1 FROM seg.fn_permisos_rol(p_rol_id) f
        WHERE f.pantalla_codigo = p_pantalla_codigo AND f.accion = p_accion
    )
$$;

-- ---------------------------------------------------------------------------
-- seg.fn_menu: pantallas habilitadas con VER para el rol, en orden de menú.
-- ---------------------------------------------------------------------------
CREATE FUNCTION seg.fn_menu(p_rol_id integer)
RETURNS TABLE (
    modulo_codigo varchar,
    modulo_nombre varchar,
    pantalla_codigo varchar,
    pantalla_nombre varchar,
    ruta varchar,
    acciones varchar[]
)
LANGUAGE sql
STABLE
AS $$
    WITH permitidas AS (
        SELECT f.pantalla_codigo, array_agg(f.accion::varchar ORDER BY f.accion) AS acciones
        FROM seg.fn_permisos_rol(p_rol_id) f
        GROUP BY f.pantalla_codigo
    )
    SELECT m.codigo, m.nombre, p.codigo, p.nombre, p.ruta, pr.acciones
    FROM permitidas pr
    JOIN seg.pantalla p ON p.codigo = pr.pantalla_codigo
    JOIN seg.modulo m ON m.modulo_id = p.modulo_id
    WHERE p.habilitada AND 'VER' = ANY (pr.acciones)
    ORDER BY m.orden, p.orden
$$;
