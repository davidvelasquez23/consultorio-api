-- Datos de prueba para ver el expediente clínico (pedido del usuario, 2026-12-07).
-- Tres pacientes inventados, con antecedentes, atenciones en fechas pasadas y recetas (una anulada).
-- Se reconocen por la dirección "(Datos de prueba)". Sin adjuntos: su archivo tendría que existir en el almacén.
-- SQL directo (no las funciones) para poder fechar las atenciones en el pasado; no escribe en la bitácora.
-- Médico: la Dra. Ana Ruth (medico_id 106), el único registrado. Usuario: administrador (1).
DO $$
DECLARE
    v_medico  integer := 106;
    v_usuario integer := 1;
    v_p       integer;
    v_a       integer;
    v_r       integer;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM cat.medico WHERE medico_id = v_medico AND activo) THEN
        RAISE EXCEPTION 'No existe el médico activo %', v_medico;
    END IF;
    IF EXISTS (SELECT 1 FROM pac.paciente WHERE direccion = '(Datos de prueba)') THEN
        RAISE EXCEPTION 'Los datos de prueba ya existen';
    END IF;

    -- ---------- 1. María Fernanda López Castillo: hipertensa ----------
    INSERT INTO pac.paciente (tipo_identificacion, numero_identificacion, nombres, apellidos, fecha_nacimiento, sexo, tipo_sangre,
                              telefono, correo, direccion, contacto_emergencia_nombre, contacto_emergencia_telefono, fecha_creacion, usuario_creacion_id)
    VALUES ('IDENTIDAD', '0801197800123', 'María Fernanda', 'López Castillo', '1978-03-14', 'F', 'O+',
            '9876-5432', 'mflopez@ejemplo.com', '(Datos de prueba)', 'Carlos López', '9988-7766', '2026-06-02 08:10', v_usuario)
    RETURNING paciente_id INTO v_p;

    INSERT INTO cli.antecedente (paciente_id, tipo, descripcion, notas, vigente, fecha_creacion, usuario_creacion_id) VALUES
        (v_p, 'ALERGIA', 'Penicilina', 'Urticaria generalizada', true, '2026-06-02 08:20', v_usuario),
        (v_p, 'CRONICA', 'Hipertensión arterial', 'Diagnosticada en 2019', true, '2026-06-02 08:20', v_usuario),
        (v_p, 'MEDICAMENTO', 'Losartán 50 mg', 'Una vez al día', true, '2026-06-02 08:21', v_usuario),
        (v_p, 'CIRUGIA', 'Colecistectomía', 'Laparoscópica, 2015', true, '2026-06-02 08:21', v_usuario);

    INSERT INTO cli.atencion (paciente_id, medico_id, fecha, motivo, presion_sistolica, presion_diastolica, frecuencia_cardiaca,
                              frecuencia_respiratoria, temperatura, peso, talla, saturacion_o2, examen, diagnostico, tratamiento,
                              fecha_creacion, usuario_creacion_id)
    VALUES (v_p, v_medico, '2026-06-02 08:30', 'Control de presión arterial', 152, 96, 82, 16, 36.6, 74.5, 160, 98,
            'Paciente consciente, orientada. Ruidos cardiacos rítmicos, sin soplos. Sin edema en miembros inferiores.',
            'I10 Hipertensión esencial (primaria), no controlada',
            'Ajuste de dosis de losartán. Dieta baja en sodio. Control en 4 semanas.', '2026-06-02 08:30', v_usuario)
    RETURNING atencion_id INTO v_a;
    INSERT INTO cli.receta (atencion_id, fecha, usuario_creacion_id) VALUES (v_a, '2026-06-02 08:45', v_usuario) RETURNING receta_id INTO v_r;
    INSERT INTO cli.receta_linea (receta_id, orden, medicamento, presentacion, indicaciones, duracion, cantidad) VALUES
        (v_r, 1, 'Losartán', '100 mg tabletas', '1 tableta cada 24 horas en la mañana', '30 días', 30),
        (v_r, 2, 'Hidroclorotiazida', '25 mg tabletas', '1 tableta cada 24 horas', '30 días', 30);

    INSERT INTO cli.atencion (paciente_id, medico_id, fecha, motivo, presion_sistolica, presion_diastolica, frecuencia_cardiaca,
                              temperatura, peso, talla, saturacion_o2, examen, diagnostico, tratamiento, fecha_creacion, usuario_creacion_id)
    VALUES (v_p, v_medico, '2026-07-07 09:15', 'Control de hipertensión', 134, 86, 76, 36.4, 73.2, 160, 99,
            'Buen estado general. Sin datos de daño a órgano blanco.',
            'I10 Hipertensión esencial, en mejoría',
            'Continuar tratamiento. Caminar 30 minutos diarios.', '2026-07-07 09:15', v_usuario)
    RETURNING atencion_id INTO v_a;
    INSERT INTO cli.receta (atencion_id, fecha, usuario_creacion_id) VALUES (v_a, '2026-07-07 09:30', v_usuario) RETURNING receta_id INTO v_r;
    INSERT INTO cli.receta_linea (receta_id, orden, medicamento, presentacion, indicaciones, duracion, cantidad) VALUES
        (v_r, 1, 'Losartán', '100 mg tabletas', '1 tableta cada 24 horas en la mañana', '60 días', 60);

    INSERT INTO cli.atencion (paciente_id, medico_id, fecha, motivo, presion_sistolica, presion_diastolica, frecuencia_cardiaca,
                              temperatura, peso, talla, saturacion_o2, glucosa_capilar, examen, diagnostico, tratamiento,
                              fecha_creacion, usuario_creacion_id)
    VALUES (v_p, v_medico, '2026-11-18 10:00', 'Dolor de cabeza y control', 128, 82, 74, 36.7, 72.0, 160, 98, 104,
            'Sin rigidez de nuca. Fondo de ojo sin alteraciones.',
            'R51 Cefalea tensional. I10 Hipertensión controlada',
            'Acetaminofén por dolor. Continuar losartán. Exámenes de rutina.', '2026-11-18 10:00', v_usuario)
    RETURNING atencion_id INTO v_a;
    -- receta hecha por error y anulada, y la correcta
    INSERT INTO cli.receta (atencion_id, fecha, estado, motivo_anulacion, fecha_anulacion, usuario_anulacion_id, usuario_creacion_id)
    VALUES (v_a, '2026-11-18 10:10', 'ANULADA', 'Se recetó ibuprofeno por error; la paciente es hipertensa', '2026-11-18 10:12', v_usuario, v_usuario)
    RETURNING receta_id INTO v_r;
    INSERT INTO cli.receta_linea (receta_id, orden, medicamento, presentacion, indicaciones, duracion, cantidad) VALUES
        (v_r, 1, 'Ibuprofeno', '400 mg tabletas', '1 tableta cada 8 horas', '3 días', 9);
    INSERT INTO cli.receta (atencion_id, fecha, usuario_creacion_id) VALUES (v_a, '2026-11-18 10:13', v_usuario) RETURNING receta_id INTO v_r;
    INSERT INTO cli.receta_linea (receta_id, orden, medicamento, presentacion, indicaciones, duracion, cantidad) VALUES
        (v_r, 1, 'Acetaminofén', '500 mg tabletas', '1 tableta cada 8 horas si hay dolor', '5 días', 15);

    -- ---------- 2. Luis Alberto Mejía Rivera: diabético ----------
    INSERT INTO pac.paciente (tipo_identificacion, numero_identificacion, nombres, apellidos, fecha_nacimiento, sexo, tipo_sangre,
                              telefono, direccion, contacto_emergencia_nombre, contacto_emergencia_telefono, fecha_creacion, usuario_creacion_id)
    VALUES ('IDENTIDAD', '0501196500456', 'Luis Alberto', 'Mejía Rivera', '1965-09-22', 'M', 'A+',
            '3344-5566', '(Datos de prueba)', 'Rosa Rivera', '3322-1100', '2026-08-11 14:00', v_usuario)
    RETURNING paciente_id INTO v_p;

    INSERT INTO cli.antecedente (paciente_id, tipo, descripcion, notas, vigente, fecha_creacion, usuario_creacion_id) VALUES
        (v_p, 'CRONICA', 'Diabetes mellitus tipo 2', 'Desde 2012', true, '2026-08-11 14:05', v_usuario),
        (v_p, 'MEDICAMENTO', 'Metformina 850 mg', 'Dos veces al día', true, '2026-08-11 14:05', v_usuario),
        (v_p, 'ALERGIA', 'Sulfas', 'Erupción cutánea', true, '2026-08-11 14:06', v_usuario),
        (v_p, 'ALERGIA', 'Mariscos', 'Ya no presenta reacción', false, '2026-08-11 14:06', v_usuario);

    INSERT INTO cli.atencion (paciente_id, medico_id, fecha, motivo, presion_sistolica, presion_diastolica, frecuencia_cardiaca,
                              temperatura, peso, talla, saturacion_o2, glucosa_capilar, examen, diagnostico, tratamiento,
                              fecha_creacion, usuario_creacion_id)
    VALUES (v_p, v_medico, '2026-08-11 14:15', 'Control de diabetes', 130, 84, 80, 36.5, 88.0, 170, 97, 186,
            'Pies sin lesiones, pulsos pedios presentes. Sensibilidad conservada.',
            'E11.9 Diabetes mellitus tipo 2 sin complicaciones, mal controlada',
            'Agregar glibenclamida. Dieta y ejercicio. Hemoglobina glicosilada en 3 meses.', '2026-08-11 14:15', v_usuario)
    RETURNING atencion_id INTO v_a;
    INSERT INTO cli.receta (atencion_id, fecha, usuario_creacion_id) VALUES (v_a, '2026-08-11 14:30', v_usuario) RETURNING receta_id INTO v_r;
    INSERT INTO cli.receta_linea (receta_id, orden, medicamento, presentacion, indicaciones, duracion, cantidad) VALUES
        (v_r, 1, 'Metformina', '850 mg tabletas', '1 tableta con el desayuno y 1 con la cena', '30 días', 60),
        (v_r, 2, 'Glibenclamida', '5 mg tabletas', '1 tableta antes del desayuno', '30 días', 30);

    INSERT INTO cli.atencion (paciente_id, medico_id, fecha, motivo, presion_sistolica, presion_diastolica, frecuencia_cardiaca,
                              frecuencia_respiratoria, temperatura, peso, talla, saturacion_o2, glucosa_capilar, examen, diagnostico,
                              tratamiento, fecha_creacion, usuario_creacion_id)
    VALUES (v_p, v_medico, '2026-10-20 15:40', 'Tos con flema y fiebre desde hace 3 días', 126, 80, 96, 22, 38.4, 87.1, 170, 95, 162,
            'Crépitos en base pulmonar derecha. Faringe hiperémica.',
            'J18.9 Neumonía, no especificada',
            'Antibiótico por 7 días, abundantes líquidos. Control en 48 horas o antes si empeora.', '2026-10-20 15:40', v_usuario)
    RETURNING atencion_id INTO v_a;
    INSERT INTO cli.receta (atencion_id, fecha, usuario_creacion_id) VALUES (v_a, '2026-10-20 15:55', v_usuario) RETURNING receta_id INTO v_r;
    INSERT INTO cli.receta_linea (receta_id, orden, medicamento, presentacion, indicaciones, duracion, cantidad) VALUES
        (v_r, 1, 'Azitromicina', '500 mg tabletas', '1 tableta cada 24 horas', '5 días', 5),
        (v_r, 2, 'Acetaminofén', '500 mg tabletas', '1 tableta cada 6 horas si hay fiebre', '5 días', 20),
        (v_r, 3, 'Ambroxol', 'Jarabe 30 mg/5 mL', '10 mL cada 8 horas', '7 días', 1);

    INSERT INTO cli.atencion (paciente_id, medico_id, fecha, motivo, presion_sistolica, presion_diastolica, frecuencia_cardiaca,
                              temperatura, peso, talla, saturacion_o2, glucosa_capilar, examen, diagnostico, tratamiento,
                              fecha_creacion, usuario_creacion_id)
    VALUES (v_p, v_medico, '2026-11-24 14:20', 'Control de diabetes y seguimiento de neumonía', 124, 78, 78, 36.6, 86.5, 170, 98, 128,
            'Campos pulmonares limpios.',
            'E11.9 Diabetes mellitus tipo 2, en mejor control. Neumonía resuelta',
            'Continuar metformina y glibenclamida.', '2026-11-24 14:20', v_usuario);

    -- ---------- 3. Sofía Valentina Hernández Paz: niña ----------
    INSERT INTO pac.paciente (nombres, apellidos, fecha_nacimiento, sexo, tipo_sangre, telefono, direccion,
                              contacto_emergencia_nombre, contacto_emergencia_telefono, fecha_creacion, usuario_creacion_id)
    VALUES ('Sofía Valentina', 'Hernández Paz', '2019-05-30', 'F', 'B+', '8765-4321', '(Datos de prueba)',
            'Andrea Paz (madre)', '8765-4321', '2026-09-05 10:30', v_usuario)
    RETURNING paciente_id INTO v_p;

    INSERT INTO cli.antecedente (paciente_id, tipo, descripcion, notas, vigente, fecha_creacion, usuario_creacion_id) VALUES
        (v_p, 'CRONICA', 'Asma bronquial leve intermitente', NULL, true, '2026-09-05 10:35', v_usuario),
        (v_p, 'MEDICAMENTO', 'Salbutamol inhalador', 'Solo en crisis', true, '2026-09-05 10:35', v_usuario);

    INSERT INTO cli.atencion (paciente_id, medico_id, fecha, motivo, frecuencia_cardiaca, frecuencia_respiratoria, temperatura,
                              peso, talla, saturacion_o2, examen, diagnostico, tratamiento, fecha_creacion, usuario_creacion_id)
    VALUES (v_p, v_medico, '2026-09-05 10:40', 'Dolor de oído derecho y fiebre', 110, 24, 38.6, 24.3, 118, 98,
            'Membrana timpánica derecha abombada e hiperémica.',
            'H66.9 Otitis media aguda derecha',
            'Antibiótico por 10 días y antipirético. Control al terminar el tratamiento.', '2026-09-05 10:40', v_usuario)
    RETURNING atencion_id INTO v_a;
    INSERT INTO cli.receta (atencion_id, fecha, usuario_creacion_id) VALUES (v_a, '2026-09-05 10:55', v_usuario) RETURNING receta_id INTO v_r;
    INSERT INTO cli.receta_linea (receta_id, orden, medicamento, presentacion, indicaciones, duracion, cantidad) VALUES
        (v_r, 1, 'Amoxicilina', 'Suspensión 250 mg/5 mL', '8 mL cada 12 horas', '10 días', 2),
        (v_r, 2, 'Acetaminofén', 'Jarabe 160 mg/5 mL', '7.5 mL cada 6 horas si hay fiebre', '3 días', 1);

    INSERT INTO cli.atencion (paciente_id, medico_id, fecha, motivo, frecuencia_cardiaca, frecuencia_respiratoria, temperatura,
                              peso, talla, saturacion_o2, examen, diagnostico, tratamiento, fecha_creacion, usuario_creacion_id)
    VALUES (v_p, v_medico, '2026-11-30 16:10', 'Tos seca y silbido en el pecho por la noche', 104, 28, 36.9, 24.8, 119, 95,
            'Sibilancias espiratorias bilaterales, sin tiraje.',
            'J45.9 Asma, crisis leve',
            'Salbutamol inhalado con espaciador y prednisolona por 3 días.', '2026-11-30 16:10', v_usuario)
    RETURNING atencion_id INTO v_a;
    INSERT INTO cli.receta (atencion_id, fecha, usuario_creacion_id) VALUES (v_a, '2026-11-30 16:25', v_usuario) RETURNING receta_id INTO v_r;
    INSERT INTO cli.receta_linea (receta_id, orden, medicamento, presentacion, indicaciones, duracion, cantidad) VALUES
        (v_r, 1, 'Salbutamol', 'Inhalador 100 mcg/dosis', '2 inhalaciones cada 6 horas con espaciador', '5 días', 1),
        (v_r, 2, 'Prednisolona', 'Jarabe 15 mg/5 mL', '8 mL una vez al día en la mañana', '3 días', 1);
END $$;
