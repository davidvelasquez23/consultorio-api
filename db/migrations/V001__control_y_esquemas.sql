-- V001: tabla de control de migraciones, esquemas, extensiones, hora de Honduras
-- y helper de errores de negocio. Ver docs/database.md §1, §4, §5 y §6.
-- Sin BEGIN/COMMIT: la herramienta aplicar_migracion del MCP la envuelve en una
-- transacción y registra esta versión en public.schema_migrations al terminar.

-- ---------------------------------------------------------------------------
-- Control de migraciones (la herramienta inserta las filas, nunca la migración)
-- ---------------------------------------------------------------------------
CREATE TABLE public.schema_migrations (
    version   integer      NOT NULL,
    nombre    varchar(200) NOT NULL,
    checksum  char(64)     NOT NULL,
    fecha     timestamptz  NOT NULL DEFAULT now(),
    CONSTRAINT pk_schema_migrations PRIMARY KEY (version),
    CONSTRAINT ck_schema_migrations_checksum CHECK (checksum ~ '^[0-9a-f]{64}$')
);

COMMENT ON TABLE public.schema_migrations IS
    'Migraciones aplicadas con la herramienta aplicar_migracion del MCP. Una fila por archivo V<NNN>.';

-- ---------------------------------------------------------------------------
-- Esquemas (seg y cfg ya existen vacíos tras db/scripts/001)
-- ---------------------------------------------------------------------------
CREATE SCHEMA IF NOT EXISTS seg;
CREATE SCHEMA IF NOT EXISTS cfg;
CREATE SCHEMA IF NOT EXISTS cat;
CREATE SCHEMA IF NOT EXISTS pac;
CREATE SCHEMA IF NOT EXISTS cli;
CREATE SCHEMA IF NOT EXISTS inv;
CREATE SCHEMA IF NOT EXISTS fac;
CREATE SCHEMA IF NOT EXISTS egr;
CREATE SCHEMA IF NOT EXISTS rep;

COMMENT ON SCHEMA seg IS 'Seguridad: usuarios, roles, permisos y bitácora (errores 510xx).';
COMMENT ON SCHEMA cfg IS 'Configuración: consultorio, CAI, parámetros, cierre de mes y helpers comunes (errores 511xx).';
COMMENT ON SCHEMA cat IS 'Catálogos (errores 512xx).';
COMMENT ON SCHEMA pac IS 'Pacientes y citas (errores 513xx).';
COMMENT ON SCHEMA cli IS 'Expediente clínico (errores 514xx).';
COMMENT ON SCHEMA inv IS 'Inventario (errores 515xx).';
COMMENT ON SCHEMA fac IS 'Facturación y caja (errores 516xx).';
COMMENT ON SCHEMA egr IS 'Egresos (errores 517xx).';
COMMENT ON SCHEMA rep IS 'Funciones de reportes y dashboard, sin tablas propias (errores 518xx).';

-- ---------------------------------------------------------------------------
-- Extensiones para búsqueda sin tildes (se usan desde la Fase 4)
-- ---------------------------------------------------------------------------
CREATE EXTENSION IF NOT EXISTS unaccent WITH SCHEMA public;
CREATE EXTENSION IF NOT EXISTS pg_trgm  WITH SCHEMA public;

-- ---------------------------------------------------------------------------
-- Hora de Honduras: la única fuente de "ahora" de la base (D8)
-- ---------------------------------------------------------------------------
CREATE FUNCTION cfg.fn_ahora()
RETURNS timestamp(0)
LANGUAGE sql
STABLE
AS $$
    SELECT (now() AT TIME ZONE 'America/Tegucigalpa')::timestamp(0)
$$;

COMMENT ON FUNCTION cfg.fn_ahora() IS
    'Fecha y hora local de Honduras (America/Tegucigalpa), sin zona y sin fracciones. "Hoy" es cfg.fn_ahora()::date.';

-- ---------------------------------------------------------------------------
-- Errores de negocio: SQLSTATE propio 510xx-518xx (docs/database.md §6)
-- ---------------------------------------------------------------------------
-- p_tipo (va en HINT) decide el HTTP en la API:
--   NULL -> 422 · 'NO_ENCONTRADO' -> 404 · 'CONFIRMAR:<ACCION>' -> 409
--   'BLOQUEADO' -> 423 · 'NO_AUTORIZADO' -> 403
CREATE FUNCTION cfg.fn_error(p_codigo text, p_mensaje text, p_tipo text DEFAULT NULL)
RETURNS void
LANGUAGE plpgsql
AS $$
BEGIN
    IF p_codigo IS NULL OR p_codigo !~ '^51[0-8][0-9]{2}$' THEN
        RAISE EXCEPTION 'cfg.fn_error: código de negocio inválido (%).', p_codigo;
    END IF;

    IF p_tipo IS NOT NULL
       AND p_tipo NOT IN ('NO_ENCONTRADO', 'BLOQUEADO', 'NO_AUTORIZADO')
       AND p_tipo !~ '^CONFIRMAR:[A-Z_]+$' THEN
        RAISE EXCEPTION 'cfg.fn_error: tipo de respuesta inválido (%).', p_tipo;
    END IF;

    IF p_tipo IS NULL THEN
        RAISE EXCEPTION USING ERRCODE = p_codigo, MESSAGE = p_mensaje;
    END IF;

    RAISE EXCEPTION USING ERRCODE = p_codigo, MESSAGE = p_mensaje, HINT = p_tipo;
END
$$;

COMMENT ON FUNCTION cfg.fn_error(text, text, text) IS
    'Lanza un error de negocio con SQLSTATE 510xx-518xx; p_tipo va en HINT y define el HTTP en la API.';
