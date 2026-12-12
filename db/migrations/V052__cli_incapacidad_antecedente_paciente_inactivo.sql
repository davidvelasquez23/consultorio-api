-- Fase 9D, revisión del usuario (2026-12-12): a un paciente inactivo tampoco se le emiten incapacidades ni se le
-- registran antecedentes nuevos (51324). Las notas aclaratorias y las constancias comunes se siguen permitiendo, igual
-- que editar un antecedente o marcarlo como no vigente: los triggers son solo BEFORE INSERT.

CREATE OR REPLACE FUNCTION pac.fn_paciente_exigir_activo(p_paciente_id integer)
RETURNS void
LANGUAGE plpgsql
AS $$
DECLARE
    v_activo boolean;
BEGIN
    SELECT p.activo INTO v_activo FROM pac.paciente p WHERE p.paciente_id = p_paciente_id FOR KEY SHARE;
    IF v_activo IS FALSE THEN
        PERFORM cfg.fn_error('51324', 'El paciente está inactivo: reactívelo en Pacientes para registrarle citas, '
            || 'atenciones, recetas, incapacidades, antecedentes, documentos o consumos.');
    END IF;
END
$$;

CREATE TRIGGER tg_antecedente_paciente_activo BEFORE INSERT ON cli.antecedente
    FOR EACH ROW EXECUTE FUNCTION pac.fn_paciente_verificar_activo();

CREATE TRIGGER tg_incapacidad_paciente_activo BEFORE INSERT ON cli.constancia
    FOR EACH ROW WHEN (NEW.tipo = 'INCAPACIDAD') EXECUTE FUNCTION pac.fn_paciente_verificar_activo();
