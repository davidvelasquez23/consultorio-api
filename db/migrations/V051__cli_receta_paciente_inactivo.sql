-- Fase 9D, revisión del usuario (2026-12-12): tampoco se crean recetas para un paciente inactivo (51324).
-- Ver, imprimir y anular las recetas existentes sigue permitido: el trigger es solo BEFORE INSERT.
-- cli.receta no guarda el paciente (lo toma de su atención), así que lleva su propio trigger. La comprobación pasa a una
-- función común, con el mismo bloqueo (FOR KEY SHARE) y un mensaje que ahora también nombra las recetas.

CREATE FUNCTION pac.fn_paciente_exigir_activo(p_paciente_id integer)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_activo boolean;
BEGIN
    SELECT p.activo INTO v_activo FROM pac.paciente p WHERE p.paciente_id = p_paciente_id FOR KEY SHARE;
    IF v_activo IS FALSE THEN
        PERFORM cfg.fn_error('51324', 'El paciente está inactivo: reactívelo en Pacientes para registrarle citas, '
            || 'atenciones, recetas, documentos o consumos.');
    END IF;
END
$$;

COMMENT ON FUNCTION pac.fn_paciente_exigir_activo(integer) IS
    'Fase 9D: 51324 si el paciente está inactivo. Lo toma FOR KEY SHARE: espera a un cambio de estado en curso.';

CREATE OR REPLACE FUNCTION pac.fn_paciente_verificar_activo()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF NEW.paciente_id IS NOT NULL THEN
        PERFORM pac.fn_paciente_exigir_activo(NEW.paciente_id);
    END IF;
    RETURN NEW;
END
$$;

CREATE FUNCTION cli.fn_receta_verificar_paciente_activo()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    PERFORM pac.fn_paciente_exigir_activo((SELECT a.paciente_id FROM cli.atencion a WHERE a.atencion_id = NEW.atencion_id));
    RETURN NEW;
END
$$;

COMMENT ON FUNCTION cli.fn_receta_verificar_paciente_activo() IS
    'Fase 9D: no se crea una receta de una atención cuyo paciente está inactivo (51324).';

CREATE TRIGGER tg_receta_paciente_activo BEFORE INSERT ON cli.receta
    FOR EACH ROW EXECUTE FUNCTION cli.fn_receta_verificar_paciente_activo();
