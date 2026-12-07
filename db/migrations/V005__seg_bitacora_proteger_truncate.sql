-- V005: la bitácora tampoco se vacía con TRUNCATE (completa el trigger de V002).
-- En V002 se quitó porque el candado del MCP confundía BEFORE TRUNCATE con un
-- TRUNCATE; corregido en mcp/candado.mjs (2d35338).
-- Reutiliza seg.fn_bitacora_proteger(): lanza 51001.

CREATE TRIGGER tg_bitacora_proteger_truncate
    BEFORE TRUNCATE ON seg.bitacora
    FOR EACH STATEMENT EXECUTE FUNCTION seg.fn_bitacora_proteger();
