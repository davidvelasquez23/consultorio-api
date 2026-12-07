-- V025: pantallas construidas en la Fase 4B (expediente clínico).
UPDATE seg.pantalla SET habilitada = true WHERE codigo IN ('CLI-01', 'CLI-02', 'CLI-03', 'CLI-04', 'CLI-05');
