-- V016: pantallas construidas en la Fase 3B (MNT-01 a MNT-08).
UPDATE seg.pantalla
   SET habilitada = true
 WHERE codigo IN ('MNT-01', 'MNT-02', 'MNT-03', 'MNT-04', 'MNT-05', 'MNT-06', 'MNT-07', 'MNT-08');
