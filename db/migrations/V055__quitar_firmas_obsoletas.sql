/* autorizado */
-- Fase 10 (2.1): quita las 12 firmas obsoletas de funciones. Autorizado por el usuario el 2026-12-12.
-- No toca datos. Cada una se reemplazó por otra con el mismo nombre y más parámetros (la sucursal, desde la Fase 4C;
-- p_documentos y p_insumos, en cli.fn_historial_listar). Ni la API ni otra función las usan (V053 quitó el último uso).
-- Sin CASCADE: si algo dependiera de ellas, la migración fallaría completa.

DROP FUNCTION seg.fn_sesion_obtener(integer, integer);
DROP FUNCTION seg.fn_login_registrar_exito(integer, varchar);

DROP FUNCTION cfg.fn_cai_crear(varchar, varchar, varchar, varchar, integer, integer, date, integer, varchar);
DROP FUNCTION cfg.fn_cai_corregir(integer, varchar, varchar, varchar, varchar, integer, integer, integer, date, integer, varchar);
DROP FUNCTION cfg.fn_cai_listar(integer);
DROP FUNCTION cfg.fn_tipo_documento_listar();

DROP FUNCTION pac.fn_cita_crear(integer, integer, timestamp, integer, varchar, integer, varchar);
DROP FUNCTION pac.fn_cita_listar(date, date, integer, integer, varchar, integer, integer);

DROP FUNCTION cli.fn_atencion_crear(integer, integer, integer, varchar, jsonb, varchar, varchar, varchar, integer, varchar);
DROP FUNCTION cli.fn_adjunto_crear(integer, integer, varchar, varchar, integer, varchar, varchar, integer, varchar);
DROP FUNCTION cli.fn_historial_listar(integer, date, date, integer);
DROP FUNCTION cli.fn_historial_listar(integer, date, date, integer, boolean);
