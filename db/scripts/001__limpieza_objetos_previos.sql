/* autorizado */
-- 001: limpieza de objetos previos (decisión D1, docs/progreso.md).
-- Autorizado por el usuario el 2026-12-06 para este archivo.
--
-- Borra los objetos creados antes de las migraciones versionadas, con nombres
-- que no cumplen las convenciones. Inventario tomado con el MCP el 2026-12-06:
--   seg.rol (4 filas), seg.usuario (1 fila), seg.bitacora (13 filas),
--   sus secuencias de identidad e índices (se van con las tablas),
--   cfg.fn_ahora() y las cuatro funciones seg.usp_*.
-- Los esquemas seg y cfg se conservan vacíos.
-- Sin CASCADE: si algo no inventariado depende de estos objetos, el script
-- falla completo y no borra nada.

-- rol y usuario se referencian mutuamente: se borran en una sola sentencia.
/* autorizado */ DROP TABLE seg.bitacora, seg.usuario, seg.rol;

/* autorizado */ DROP FUNCTION seg.usp_bitacora_registrar(integer, character varying, character varying, character varying, bigint, text, character varying);
/* autorizado */ DROP FUNCTION seg.usp_usuario_obtenerparalogin(character varying);
/* autorizado */ DROP FUNCTION seg.usp_usuario_registraracceso(integer, character varying);
/* autorizado */ DROP FUNCTION seg.usp_usuario_registrarintentofallido(integer, integer, integer, character varying);

/* autorizado */ DROP FUNCTION cfg.fn_ahora();
